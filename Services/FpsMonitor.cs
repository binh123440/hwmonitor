using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LiteTelemetryMonitor.Services;

/// <summary>
/// FPS monitor using PresentMon stdout CSV stream.
/// This avoids delayed file flush issues from output_file mode.
/// </summary>
public sealed class FpsMonitor : IDisposable
{
    private readonly object _sync = new();
    private readonly PresentMonBootstrapService _bootstrapService = new();

    private Process? _presentMon;
    private CancellationTokenSource? _cts;
    private Task? _stdoutReaderTask;
    private Task? _stderrReaderTask;

    private int _fpsIndex = -1;
    private int _msBetweenPresentsIndex = -1;
    private bool _headerParsed;
    private DateTime _startTime = DateTime.MinValue;
    private DateTime _lastFpsUpdateTime = DateTime.MinValue;
    private DateTime _lastFrameSampleTime = DateTime.MinValue;
    private readonly List<float> _fpsSamples = new();

    private const double FpsUpdateIntervalSeconds = 1.0;
    private const double FrameDataStaleSeconds = 2.5;

    private float? _currentFps;
    private float? _avgFps;
    private string? _trackedProcessName;

    public event Action<float, float>? OnFpsUpdated; // (current, average)

    public float? CurrentFps
    {
        get
        {
            lock (_sync)
            {
                if (_currentFps.HasValue && _lastFrameSampleTime != DateTime.MinValue)
                {
                    var elapsed = (DateTime.UtcNow - _lastFrameSampleTime).TotalSeconds;
                    if (elapsed > FrameDataStaleSeconds)
                    {
                        _currentFps = null;
                        _avgFps = null;
                    }
                }

                return _currentFps;
            }
        }
    }

    public float? AverageFps
    {
        get
        {
            lock (_sync)
            {
                return _avgFps;
            }
        }
    }

    public string LastError { get; private set; } = string.Empty;

    public bool IsRunning => _presentMon is { HasExited: false };

    public FpsMonitor()
    {
        ResetParser();
    }

    /// <summary>
    /// Start FPS monitoring by process name (without .exe extension).
    /// </summary>
    public (bool Success, string Message) StartByName(string processName)
    {
        try
        {
            var cleanName = processName.Replace(".exe", "", StringComparison.OrdinalIgnoreCase);
            var procs = Process.GetProcessesByName(cleanName);

            try
            {
                var proc = procs.FirstOrDefault();
                if (proc is null)
                {
                    return (false, $"Process not found: {processName}");
                }

                var pid = proc.Id;
                return StartByPid(pid);
            }
            finally
            {
                foreach (var process in procs)
                {
                    process.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return (false, $"Failed to start FPS monitor: {ex.Message}");
        }
    }

    /// <summary>
    /// Start FPS monitoring by process ID.
    /// Requires Administrator privileges.
    /// </summary>
    public (bool Success, string Message) StartByPid(int pid)
    {
        try
        {
            Stop();

            _cts = new CancellationTokenSource();

            var ensureResult = _bootstrapService.EnsurePresentMonAsync(null).GetAwaiter().GetResult();
            if (!ensureResult.Success)
            {
                LastError = ensureResult.Message;
                return (false, ensureResult.Message);
            }

            var presentMonPath = ensureResult.Path;
            if (string.IsNullOrWhiteSpace(presentMonPath) || !File.Exists(presentMonPath))
            {
                LastError = "PresentMon.exe not found";
                return (false, LastError);
            }

            ResetParser();

            lock (_sync)
            {
                _currentFps = null;
                _avgFps = null;
            }

            LastError = string.Empty;
            _trackedProcessName = TryGetProcessName(pid);


            _presentMon = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = presentMonPath,
                    Arguments = string.Join(" ",
                        "--session_name \"LiteTelemetry\"",
                        "--stop_existing_session",
                        $"--process_id {pid}",
                        "--output_stdout",
                        "--delay 0",
                        "--terminate_on_proc_exit",
                        "--no_console_stats",
                        "--v1_metrics"
                    ),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                }
            };

            if (!_presentMon.Start())
            {
                return (false, "Failed to start PresentMon process");
            }

            _stdoutReaderTask = Task.Run(() => ReadStdoutLoop(_presentMon, _cts.Token));
            _stderrReaderTask = Task.Run(() => ReadStderrLoop(_presentMon, _cts.Token));

            return (true, "FPS monitoring started");
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return (false, $"Error starting FPS monitor: {ex.Message}");
        }
    }

    private void ResetParser()
    {
        _headerParsed = false;
        _fpsIndex = -1;
        _msBetweenPresentsIndex = -1;
        _fpsSamples.Clear();
        _startTime = DateTime.UtcNow;
        _lastFpsUpdateTime = DateTime.UtcNow;
        _lastFrameSampleTime = DateTime.MinValue;
    }

    private async Task ReadStdoutLoop(Process process, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested && !process.StandardOutput.EndOfStream)
            {
                var line = await process.StandardOutput.ReadLineAsync().ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                ParseCsvLine(line);
            }
        }
        catch
        {
            // Ignore stdout reader shutdown races.
        }
    }

    private void ParseCsvLine(string line)
    {
        if (line.Length == 0)
        {
            return;
        }

        var lineSpan = line.AsSpan();

        if (!_headerParsed)
        {
            _fpsIndex = FindColumnIndex(lineSpan, "FPS", "DisplayedFPS", "AverageFPS");
            _msBetweenPresentsIndex = FindColumnIndex(lineSpan, "MsBetweenPresents");

            if (_fpsIndex >= 0 || _msBetweenPresentsIndex >= 0)
            {
                _headerParsed = true;
                LastError = string.Empty;
            }
            else if ((DateTime.UtcNow - _startTime).TotalSeconds >= 12 && string.IsNullOrWhiteSpace(LastError))
            {
                // Keep this as a soft warning only; some targets need a few seconds before they present frames.
                LastError = "Waiting for PresentMon frame stream...";
            }

            return;
        }

        float? fpsValue = null;

        if (TryGetFloatColumn(lineSpan, _fpsIndex, out var parsedFps) && parsedFps > 0f)
        {
            fpsValue = parsedFps;
        }

        if (fpsValue is null &&
            TryGetFloatColumn(lineSpan, _msBetweenPresentsIndex, out var msBetweenPresents) &&
            msBetweenPresents > 0f)
        {
            fpsValue = 1000f / msBetweenPresents;
        }

        if (fpsValue is null)
        {
            return;
        }

        float current;
        float avg;

        lock (_sync)
        {
            _lastFrameSampleTime = DateTime.UtcNow;

            _fpsSamples.Add(fpsValue.Value);
            current = fpsValue.Value;
            avg = _avgFps ?? current;

            var elapsedSeconds = (DateTime.UtcNow - _lastFpsUpdateTime).TotalSeconds;
            if (elapsedSeconds >= FpsUpdateIntervalSeconds && _fpsSamples.Count > 0)
            {
                avg = _fpsSamples.Sum() / _fpsSamples.Count;
                _avgFps = avg;
                _fpsSamples.Clear();
                _lastFpsUpdateTime = DateTime.UtcNow;
            }

            // Keep UI stable by displaying average when available.
            _currentFps = _avgFps ?? current;
        }

        LastError = string.Empty;
        OnFpsUpdated?.Invoke(current, avg);
    }

    private async Task ReadStderrLoop(Process process, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested && !process.StandardError.EndOfStream)
            {
                var line = await process.StandardError.ReadLineAsync().ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                LastError = line.Trim();
            }
        }
        catch
        {
            // Ignore stderr reader shutdown races.
        }
    }

    public void Stop()
    {
        try
        {
            _cts?.Cancel();

            if (_presentMon != null)
            {
                try
                {
                    if (!_presentMon.HasExited)
                    {
                        _presentMon.Kill(entireProcessTree: true);
                    }
                }
                catch { }
                
                _presentMon.Dispose();
                _presentMon = null;
            }

            _stdoutReaderTask?.Wait(300);
            _stdoutReaderTask = null;
            _stderrReaderTask?.Wait(300);
            _stderrReaderTask = null;
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;

            _trackedProcessName = null;

            lock (_sync)
            {
                _currentFps = null;
                _avgFps = null;
            }

            ResetParser();
        }
    }

    public void Dispose()
    {
        Stop();
    }

    private static string? TryGetProcessName(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            if (!string.IsNullOrWhiteSpace(process.ProcessName))
            {
                return process.ProcessName + ".exe";
            }
        }
        catch
        {
            // Best-effort diagnostics only.
        }

        return null;
    }

    private static int FindColumnIndex(ReadOnlySpan<char> headerLine, params string[] columnNames)
    {
        var currentColumn = 0;
        var cellStart = 0;
        var inQuotes = false;

        for (var i = 0; i <= headerLine.Length; i++)
        {
            var isEnd = i == headerLine.Length;

            if (!isEnd)
            {
                var ch = headerLine[i];

                if (ch == '"')
                {
                    if (inQuotes && i + 1 < headerLine.Length && headerLine[i + 1] == '"')
                    {
                        i++;
                    }
                    else
                    {
                        inQuotes = !inQuotes;
                    }

                    continue;
                }

                if (ch != ',' || inQuotes)
                {
                    continue;
                }
            }

            var cell = Unquote(headerLine.Slice(cellStart, i - cellStart));

            foreach (var column in columnNames)
            {
                if (cell.Equals(column.AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    return currentColumn;
                }
            }

            currentColumn++;
            cellStart = i + 1;
        }

        return -1;
    }

    private static bool TryGetFloatColumn(ReadOnlySpan<char> line, int targetColumnIndex, out float value)
    {
        value = default;

        if (!TryGetColumn(line, targetColumnIndex, out var cell) || cell.Length == 0)
        {
            return false;
        }

        return float.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryGetColumn(ReadOnlySpan<char> line, int targetColumnIndex, out ReadOnlySpan<char> cell)
    {
        cell = default;

        if (targetColumnIndex < 0)
        {
            return false;
        }

        var currentColumn = 0;
        var cellStart = 0;
        var inQuotes = false;

        for (var i = 0; i <= line.Length; i++)
        {
            var isEnd = i == line.Length;

            if (!isEnd)
            {
                var ch = line[i];

                if (ch == '"')
                {
                    if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                    {
                        i++;
                    }
                    else
                    {
                        inQuotes = !inQuotes;
                    }

                    continue;
                }

                if (ch != ',' || inQuotes)
                {
                    continue;
                }
            }

            if (currentColumn == targetColumnIndex)
            {
                cell = Unquote(line.Slice(cellStart, i - cellStart));
                return true;
            }

            currentColumn++;
            cellStart = i + 1;
        }

        return false;
    }

    private static ReadOnlySpan<char> Unquote(ReadOnlySpan<char> value)
    {
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            return value[1..^1];
        }

        return value;
    }
}
