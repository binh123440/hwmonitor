using System.Diagnostics;
using System.Globalization;

namespace LiteTelemetryMonitor.Services;

public sealed class PresentMonFpsService : IDisposable
{
    private readonly object _sync = new();

    private Process? _process;
    private CancellationTokenSource? _cancellation;
    private Task? _stdoutReader;
    private Task? _stderrReader;

    private int _msBetweenPresentsIndex = -1;
    private int _fpsIndex = -1;
    private bool _headerParsed;
    
    // Track data reception for diagnostics
    private bool _dataReceived;
    private int _linesReceived;
    private DateTime _startTime = DateTime.MinValue;

    private float? _currentFps;
    
    // Accumulate FPS samples over 1 second
    private List<float> _fpsSamples = new();
    private DateTime _lastFpsUpdateTime = DateTime.Now;
    private const double FpsUpdateIntervalSeconds = 1.0;

    public float? CurrentFps
    {
        get
        {
            lock (_sync)
            {
                return _currentFps;
            }
        }
    }

    public string LastError { get; private set; } = string.Empty;

    public bool IsRunning => _process is { HasExited: false };

    /// <summary>
    /// Detects if PresentMon has been running for 3+ seconds but hasn't received any FPS data.
    /// This usually means the process name doesn't match or the game isn't using hooked graphics APIs.
    /// </summary>
    public bool HasDataTimeout()
    {
        if (!IsRunning || _dataReceived)
        {
            return false;
        }

        return (DateTime.Now - _startTime).TotalSeconds >= 3.0;
    }

    public (bool Success, string Message) Start(string presentMonExePath, string targetProcessName)
    {
        if (string.IsNullOrWhiteSpace(presentMonExePath))
        {
            return (false, "Please select PresentMon executable path.");
        }

        if (!File.Exists(presentMonExePath))
        {
            return (false, "PresentMon executable was not found.");
        }

        if (string.IsNullOrWhiteSpace(targetProcessName))
        {
            return (false, "Please enter target game process name (example: game.exe).");
        }

        Stop();

        ResetParser();

        _cancellation = new CancellationTokenSource();

        var startInfo = new ProcessStartInfo
        {
            FileName = presentMonExePath,
            Arguments =
                $"--session_name \"LiteTelemetry\" --process_name \"{targetProcessName}\" --output_stdout --no_console_stats --stop_existing_session",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };

        try
        {
            if (!process.Start())
            {
                _cancellation?.Dispose();
                _cancellation = null;
                return (false, "Unable to start PresentMon process.");
            }

            _process = process;
            _stdoutReader = Task.Run(() => ReadStdoutLoop(process, _cancellation.Token));
            _stderrReader = Task.Run(() => ReadStderrLoop(process, _cancellation.Token));

            return (true, "FPS monitoring started.");
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            _cancellation?.Dispose();
            _cancellation = null;
            process.Dispose();
            return (false, $"Failed to start PresentMon: {ex.Message}");
        }
    }

    public void Stop()
    {
        try
        {
            _cancellation?.Cancel();

            if (_process is not null && !_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }

            _stdoutReader?.Wait(400);
            _stderrReader?.Wait(400);
        }
        catch
        {
            // Ignore shutdown errors to keep stop behavior resilient.
        }
        finally
        {
            _process?.Dispose();
            _process = null;

            _stdoutReader = null;
            _stderrReader = null;

            _cancellation?.Dispose();
            _cancellation = null;

            lock (_sync)
            {
                _currentFps = null;
                _fpsSamples.Clear();
            }

            ResetParser();
        }
    }

    private void ResetParser()
    {
        _headerParsed = false;
        _msBetweenPresentsIndex = -1;
        _fpsIndex = -1;
        _fpsSamples.Clear();
        _lastFpsUpdateTime = DateTime.Now;
        _dataReceived = false;
        _linesReceived = 0;
        _startTime = DateTime.Now;
    }

    private async Task ReadStdoutLoop(Process process, CancellationToken token)
    {
        while (!token.IsCancellationRequested && !process.StandardOutput.EndOfStream)
        {
            var line = await process.StandardOutput.ReadLineAsync();
            if (line is null)
            {
                break;
            }

            ParseCsvLine(line);
        }
    }

    private async Task ReadStderrLoop(Process process, CancellationToken token)
    {
        while (!token.IsCancellationRequested && !process.StandardError.EndOfStream)
        {
            var line = await process.StandardError.ReadLineAsync();
            if (line is null)
            {
                break;
            }

            if (!string.IsNullOrWhiteSpace(line))
            {
                LastError = line.Trim();
            }
        }
    }

    private void ParseCsvLine(string line)
    {
        if (line.Length == 0)
        {
            return;
        }

        var lineSpan = line.AsSpan();

        _linesReceived++;

        if (!_headerParsed)
        {
            _fpsIndex = FindColumnIndex(lineSpan, "FPS", "DisplayedFPS", "AverageFPS");
            _msBetweenPresentsIndex = FindColumnIndex(lineSpan, "MsBetweenPresents");

            if (_fpsIndex >= 0 || _msBetweenPresentsIndex >= 0)
            {
                _headerParsed = true;
                LastError = string.Empty; // Clear any previous errors when header is found
            }
            else if (_linesReceived == 1)
            {
                // First line received but no recognizable columns
                LastError = "Warning: PresentMon output format not recognized. May be missing FPS/MsBetweenPresents columns.";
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

        lock (_sync)
        {
            _dataReceived = true;
            LastError = string.Empty; // Clear errors when valid FPS data is received

            // Accumulate FPS sample
            _fpsSamples.Add(fpsValue.Value);

            // Update FPS display only once per second (average over accumulated samples)
            var elapsedSeconds = (DateTime.Now - _lastFpsUpdateTime).TotalSeconds;
            if (elapsedSeconds >= FpsUpdateIntervalSeconds && _fpsSamples.Count > 0)
            {
                // Calculate average FPS over the last second
                _currentFps = _fpsSamples.Sum() / _fpsSamples.Count;
                _fpsSamples.Clear();
                _lastFpsUpdateTime = DateTime.Now;
            }
        }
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

    public void Dispose()
    {
        Stop();
    }
}
