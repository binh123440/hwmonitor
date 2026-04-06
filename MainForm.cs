using System.Diagnostics;
using LiteTelemetryMonitor.Models;
using LiteTelemetryMonitor.Services;

namespace LiteTelemetryMonitor;

public sealed class MainForm : Form
{
    private readonly HardwareMonitorService _hardwareService = new();
    private readonly FpsMonitor _fpsMonitor = new();
    private readonly MiniOverlayForm _overlayForm = new();

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };

    private readonly Dictionary<string, Label> _valueLabels = new();
    private readonly Dictionary<string, Label> _titleLabels = new();

    private TextBox? _presentMonPathBox;
    private ComboBox? _processNameComboBox;
    private ComboBox? _gpuSelectorComboBox;
    private Label? _fpsStatusLabel;
    private Label? _trackedGpuInfoLabel;
    private Button? _toggleFpsButton;
    private Button? _toggleOverlayButton;
    private Button? _toggleDisplayModeButton;
    private bool _isUpdatingGpuSelection;
    private int _currentTrackedPid;
    private string? _currentTrackedProcess;
    private int _pendingTrackedPid;
    private string? _pendingTrackedProcess;
    private int _pendingTrackedProcessHits;

    private static readonly HashSet<string> IgnoredForegroundProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "LiteTelemetryMonitor.exe",
        "PresentMon.exe",
        "explorer.exe",
        "dwm.exe",
        "taskmgr.exe",
        "ApplicationFrameHost.exe",
        "SearchHost.exe",
        "StartMenuExperienceHost.exe",
        "ShellExperienceHost.exe",
        "sihost.exe",
        "ctfmon.exe"
    };

    private OverlayDisplayMode _overlayDisplayMode = OverlayDisplayMode.HardwareNames;

    public MainForm()
    {
        Text = "Lite Telemetry Monitor";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(680, 420);
        Font = new Font("Segoe UI", 10F, FontStyle.Regular, GraphicsUnit.Point);

        BuildUi();
        UpdateTrackedGpuPresentation(null);
        _overlayForm.VisibleChanged += (_, _) => UpdateOverlayButtonText();
        _overlayForm.SetDisplayMode(_overlayDisplayMode);
        UpdateDisplayModeButtonText();
        ShowOverlay();

        _fpsMonitor.OnFpsUpdated += (current, avg) =>
        {
            // FPS data will be used in RefreshUi
        };

        _timer.Tick += (_, _) => RefreshUi();
        _timer.Start();

        FormClosing += (_, _) => Cleanup();
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(12)
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        Controls.Add(root);

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 10)
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var titleLabel = new Label
        {
            AutoSize = true,
            Text = "CPU/GPU Monitor (Lightweight)",
            Font = new Font("Segoe UI Semibold", 13F, FontStyle.Bold, GraphicsUnit.Point),
            Margin = new Padding(0)
        };

        _toggleDisplayModeButton = new Button
        {
            Text = "Mode: Names",
            AutoSize = true,
            Margin = new Padding(10, 0, 0, 0),
            Anchor = AnchorStyles.Right
        };
        _toggleDisplayModeButton.Click += (_, _) => ToggleDisplayMode();

        _toggleOverlayButton = new Button
        {
            Text = "Show Overlay",
            AutoSize = true,
            Margin = new Padding(10, 0, 0, 0),
            Anchor = AnchorStyles.Right
        };
        _toggleOverlayButton.Click += (_, _) => ToggleOverlay();

        var rightButtons = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Anchor = AnchorStyles.Right
        };

        rightButtons.Controls.Add(_toggleDisplayModeButton);
        rightButtons.Controls.Add(_toggleOverlayButton);

        header.Controls.Add(titleLabel, 0, 0);
        header.Controls.Add(rightButtons, 1, 0);

        root.Controls.Add(header, 0, 0);

        var fpsPanel = BuildFpsPanel();
        root.Controls.Add(fpsPanel, 0, 1);

        var metricsPanel = BuildMetricsPanel();
        root.Controls.Add(metricsPanel, 0, 2);
    }

    private Control BuildFpsPanel()
    {
        var panel = new GroupBox
        {
            Text = "FPS monitor (optional - PresentMon)",
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(10),
            Margin = new Padding(0, 0, 0, 12)
        };

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 4,
            AutoSize = true
        };

        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var pathLabel = new Label { Text = "PresentMon path (auto):", AutoSize = true, Anchor = AnchorStyles.Left };
        _presentMonPathBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Text = "Auto-detected",
            ReadOnly = true
        };

        _toggleFpsButton = new Button
        {
            Text = "Auto (running)",
            AutoSize = true,
            Enabled = false
        };

        var processLabel = new Label
        {
            Text = "Game process:",
            AutoSize = true,
            Anchor = AnchorStyles.Left
        };

        _processNameComboBox = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDown,
            AutoCompleteMode = AutoCompleteMode.SuggestAppend,
            AutoCompleteSource = AutoCompleteSource.ListItems
        };

        var refreshAppsButton = new Button
        {
            Text = "Refresh apps",
            AutoSize = true
        };
        refreshAppsButton.Click += (_, _) => RefreshRunningProcesses();

        var trackedGpuLabel = new Label
        {
            Text = "Tracked GPU:",
            AutoSize = true,
            Anchor = AnchorStyles.Left
        };

        _gpuSelectorComboBox = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _gpuSelectorComboBox.SelectedIndexChanged += (_, _) => ApplySelectedGpuFromCombo();

        var refreshGpuButton = new Button
        {
            Text = "Refresh GPUs",
            AutoSize = true
        };
        refreshGpuButton.Click += (_, _) => RefreshGpuChoices();

        _fpsStatusLabel = new Label
        {
            Text = "FPS: disabled",
            AutoSize = true,
            ForeColor = Color.DimGray,
            Margin = new Padding(0, 6, 0, 0)
        };

        grid.Controls.Add(pathLabel, 0, 0);
        grid.Controls.Add(_presentMonPathBox, 1, 0);
        grid.Controls.Add(_toggleFpsButton, 3, 0);

        grid.Controls.Add(processLabel, 0, 1);
        grid.Controls.Add(_processNameComboBox, 1, 1);
        grid.SetColumnSpan(_processNameComboBox, 2);
        grid.Controls.Add(refreshAppsButton, 3, 1);

        grid.Controls.Add(trackedGpuLabel, 0, 2);
        grid.Controls.Add(_gpuSelectorComboBox, 1, 2);
        grid.SetColumnSpan(_gpuSelectorComboBox, 2);
        grid.Controls.Add(refreshGpuButton, 3, 2);

        grid.Controls.Add(_fpsStatusLabel, 0, 3);
        grid.SetColumnSpan(_fpsStatusLabel, 4);

        panel.Controls.Add(grid);

        RefreshRunningProcesses();
        RefreshGpuChoices();

        return panel;
    }

    private Control BuildMetricsPanel()
    {
        var panel = new GroupBox
        {
            Text = "Realtime telemetry",
            Dock = DockStyle.Fill,
            Padding = new Padding(10)
        };

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _trackedGpuInfoLabel = new Label
        {
            Text = "Tracked GPU: N/A",
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8),
            ForeColor = Color.DimGray
        };

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            AutoSize = true
        };

        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45F));

        AddMetricRow(grid, 0, "CPU usage", "cpuUsage");
        AddMetricRow(grid, 1, "CPU temperature", "cpuTemp");
        AddMetricRow(grid, 2, "CPU package power", "cpuPower");

        AddMetricRow(grid, 3, "GPU usage", "gpuUsage");
        AddMetricRow(grid, 4, "GPU temperature", "gpuTemp");
        AddMetricRow(grid, 5, "GPU power", "gpuPower");

        AddMetricRow(grid, 6, "FPS", "fps");
        AddMetricRow(grid, 7, "Last update", "updatedAt");

        content.Controls.Add(_trackedGpuInfoLabel, 0, 0);
        content.Controls.Add(grid, 0, 1);
        panel.Controls.Add(content);
        return panel;
    }

    private void AddMetricRow(TableLayoutPanel panel, int rowIndex, string metricTitle, string key)
    {
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var title = new Label
        {
            Text = metricTitle,
            AutoSize = true,
            Margin = new Padding(0, 6, 0, 6)
        };

        var value = new Label
        {
            Text = "--",
            AutoSize = true,
            Margin = new Padding(0, 6, 0, 6),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold, GraphicsUnit.Point)
        };

        panel.Controls.Add(title, 0, rowIndex);
        panel.Controls.Add(value, 1, rowIndex);

        _titleLabels[key] = title;
        _valueLabels[key] = value;
    }



    private void ToggleOverlay()
    {
        if (_overlayForm.Visible)
        {
            _overlayForm.Hide();
        }
        else
        {
            ShowOverlay();
        }

        UpdateOverlayButtonText();
    }

    private void ShowOverlay()
    {
        if (!_overlayForm.Visible)
        {
            _overlayForm.Show();
        }

        _overlayForm.BringToFront();
        UpdateOverlayButtonText();
    }

    private void UpdateOverlayButtonText()
    {
        if (_toggleOverlayButton is null)
        {
            return;
        }

        _toggleOverlayButton.Text = _overlayForm.Visible ? "Hide Overlay" : "Show Overlay";
    }

    private void ToggleDisplayMode()
    {
        _overlayDisplayMode = _overlayDisplayMode == OverlayDisplayMode.HardwareNames
            ? OverlayDisplayMode.Compact
            : OverlayDisplayMode.HardwareNames;

        _overlayForm.SetDisplayMode(_overlayDisplayMode);
        UpdateDisplayModeButtonText();
    }

    private void UpdateDisplayModeButtonText()
    {
        if (_toggleDisplayModeButton is null)
        {
            return;
        }

        _toggleDisplayModeButton.Text = _overlayDisplayMode == OverlayDisplayMode.HardwareNames
            ? "Mode: Names"
            : "Mode: Compact";
    }



    private void RefreshRunningProcesses()
    {
        if (_processNameComboBox is null)
        {
            return;
        }

        var currentText = _processNameComboBox.Text.Trim();

        var nameSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var processes = Process.GetProcesses();

        foreach (var process in processes)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(process.ProcessName))
                {
                    continue;
                }

                nameSet.Add(process.ProcessName + ".exe");
            }
            catch
            {
                // Ignore transient process access failures while enumerating.
            }
            finally
            {
                process.Dispose();
            }
        }

        var names = new string[nameSet.Count];
        nameSet.CopyTo(names);
        Array.Sort(names, StringComparer.OrdinalIgnoreCase);

        var items = new object[names.Length];
        for (var i = 0; i < names.Length; i++)
        {
            items[i] = names[i];
        }

        _processNameComboBox.BeginUpdate();
        _processNameComboBox.Items.Clear();
        _processNameComboBox.Items.AddRange(items);
        _processNameComboBox.EndUpdate();

        if (!string.IsNullOrWhiteSpace(currentText))
        {
            _processNameComboBox.Text = currentText;
        }
        else if (names.Length > 0)
        {
            _processNameComboBox.Text = names[0];
        }
        else
        {
            _processNameComboBox.Text = "game.exe";
        }
    }

    private void RefreshGpuChoices()
    {
        if (_gpuSelectorComboBox is null)
        {
            return;
        }

        var previousSelectedId = (_gpuSelectorComboBox.SelectedItem as GpuChoiceItem)?.Id
                                 ?? _hardwareService.SelectedGpuIdentifier;

        var adapters = _hardwareService.GetGpuAdapters();

        _isUpdatingGpuSelection = true;

        try
        {
            _gpuSelectorComboBox.BeginUpdate();
            _gpuSelectorComboBox.Items.Clear();

            for (var i = 0; i < adapters.Count; i++)
            {
                var adapter = adapters[i];
                _gpuSelectorComboBox.Items.Add(new GpuChoiceItem(adapter.Id, adapter.Name, adapter.DisplayName));
            }

            _gpuSelectorComboBox.EndUpdate();

            if (_gpuSelectorComboBox.Items.Count == 0)
            {
                _hardwareService.SetSelectedGpu(null);
                return;
            }

            var selectedIndex = 0;

            if (!string.IsNullOrWhiteSpace(previousSelectedId))
            {
                for (var i = 0; i < _gpuSelectorComboBox.Items.Count; i++)
                {
                    if (_gpuSelectorComboBox.Items[i] is GpuChoiceItem item &&
                        string.Equals(item.Id, previousSelectedId, StringComparison.Ordinal))
                    {
                        selectedIndex = i;
                        break;
                    }
                }
            }

            _gpuSelectorComboBox.SelectedIndex = selectedIndex;
        }
        finally
        {
            _isUpdatingGpuSelection = false;
        }

        ApplySelectedGpuFromCombo();
    }

    private void ApplySelectedGpuFromCombo()
    {
        if (_isUpdatingGpuSelection || _gpuSelectorComboBox is null)
        {
            return;
        }

        if (_gpuSelectorComboBox.SelectedItem is GpuChoiceItem item)
        {
            _hardwareService.SetSelectedGpu(item.Id);
            UpdateTrackedGpuPresentation(item.Name);
        }
    }

    private sealed class GpuChoiceItem
    {
        public GpuChoiceItem(string id, string name, string displayName)
        {
            Id = id;
            Name = name;
            DisplayName = displayName;
        }

        public string Id { get; }

        public string Name { get; }

        public string DisplayName { get; }

        public override string ToString()
        {
            return DisplayName;
        }
    }

    private void SetFpsStatus(string text, Color color)
    {
        if (_fpsStatusLabel is null)
        {
            return;
        }

        if (!string.Equals(_fpsStatusLabel.Text, text, StringComparison.Ordinal))
        {
            _fpsStatusLabel.Text = text;
        }

        if (_fpsStatusLabel.ForeColor != color)
        {
            _fpsStatusLabel.ForeColor = color;
        }
    }

    private void RefreshUi()
    {
        var snapshot = _hardwareService.ReadSnapshot();
        var fps = _fpsMonitor.CurrentFps;
        var fpsMonitorRunning = _fpsMonitor.IsRunning;
        var fpsLastError = _fpsMonitor.LastError;

        SetValue("cpuUsage", FormatPercent(snapshot.CpuUtilizationPercent));
        SetValue("cpuTemp", FormatTemperature(snapshot.CpuTemperatureC));
        SetValue("cpuPower", FormatPower(snapshot.CpuPackagePowerW));

        SetValue("gpuUsage", FormatPercent(snapshot.GpuUtilizationPercent));
        SetValue("gpuTemp", FormatTemperature(snapshot.GpuTemperatureC));
        SetValue("gpuPower", FormatPower(snapshot.GpuPowerW));

        SetValue("fps", FormatFps(fps));
        SetValue("updatedAt", snapshot.Timestamp.ToString("HH:mm:ss"));

        if (_overlayForm.Visible)
        {
            _overlayForm.UpdateTelemetry(snapshot, fps);
        }

        if (fpsMonitorRunning && !string.IsNullOrWhiteSpace(fpsLastError))
        {
            SetFpsStatus($"FPS: {fpsLastError}", Color.DarkOrange);
        }
        else if (fpsMonitorRunning && fps.HasValue)
        {
            SetFpsStatus("FPS: running", Color.DarkGreen);
        }
        else if (fpsMonitorRunning)
        {
            var tracked = string.IsNullOrWhiteSpace(_currentTrackedProcess) ? "target" : _currentTrackedProcess;
            SetFpsStatus($"FPS: waiting for frame data ({tracked})", Color.DimGray);
        }
        else if (!fpsMonitorRunning)
        {
            SetFpsStatus("FPS: waiting for game...", Color.DimGray);
        }

        UpdateTrackedGpuPresentation(snapshot.GpuName);
        AutoDetectForegroundGame();
    }

    private void AutoDetectForegroundGame()
    {
        if (_processNameComboBox is null)
        {
            return;
        }

        try
        {
            var foreground = ForegroundWindowDetector.GetForegroundProcessInfo();
            if (foreground is null || string.IsNullOrWhiteSpace(foreground.ProcessName))
            {
                return;
            }

            var processName = foreground.ProcessName;
            var processId = foreground.ProcessId;

            if (!IsIgnoredForegroundProcess(processName) &&
                !string.Equals(_processNameComboBox.Text, processName, StringComparison.OrdinalIgnoreCase))
            {
                _processNameComboBox.Text = processName;
            }

            if (IsIgnoredForegroundProcess(processName))
            {
                return;
            }

            if (processId == _currentTrackedPid &&
                string.Equals(processName, _currentTrackedProcess, StringComparison.OrdinalIgnoreCase))
            {
                if (!_fpsMonitor.IsRunning)
                {
                    StartFpsMonitoring(processName, processId);
                }

                _pendingTrackedPid = 0;
                _pendingTrackedProcess = null;
                _pendingTrackedProcessHits = 0;
                return;
            }

            // Require the same candidate process to be foreground for two consecutive checks
            // before switching tracking target to avoid rapid flips from transient windows.
            if (processId != _pendingTrackedPid ||
                !string.Equals(processName, _pendingTrackedProcess, StringComparison.OrdinalIgnoreCase))
            {
                _pendingTrackedPid = processId;
                _pendingTrackedProcess = processName;
                _pendingTrackedProcessHits = 1;
                return;
            }

            _pendingTrackedProcessHits++;
            if (_pendingTrackedProcessHits >= 2)
            {
                _pendingTrackedPid = 0;
                _pendingTrackedProcess = null;
                _pendingTrackedProcessHits = 0;
                StartFpsMonitoring(processName, processId);
            }
        }
        catch (Exception ex)
        {
            // Log or silently handle errors from foreground detection.
            System.Diagnostics.Debug.WriteLine($"AutoDetectForegroundGame error: {ex.Message}");
        }
    }

    private void StartFpsMonitoring(string processName, int processId)
    {
        // Stop previous monitoring if running
        if (_fpsMonitor.IsRunning)
        {
            _fpsMonitor.Stop();
        }

        var result = _fpsMonitor.StartByPid(processId);
        if (!result.Success)
        {
            _currentTrackedPid = 0;
            _currentTrackedProcess = null;
            SetFpsStatus($"FPS: {result.Message}", Color.DarkRed);
            return;
        }

        _currentTrackedPid = processId;
        _currentTrackedProcess = processName;
    }

    private static bool IsIgnoredForegroundProcess(string processName)
    {
        return IgnoredForegroundProcesses.Contains(processName);
    }

    private void UpdateTrackedGpuPresentation(string? snapshotGpuName)
    {
        var gpuName = snapshotGpuName;

        if (string.IsNullOrWhiteSpace(gpuName) &&
            _gpuSelectorComboBox?.SelectedItem is GpuChoiceItem item)
        {
            gpuName = item.Name;
        }

        gpuName = string.IsNullOrWhiteSpace(gpuName) ? "N/A" : gpuName;

        if (_trackedGpuInfoLabel is not null)
        {
            var infoText = $"Tracked GPU: {gpuName}";
            if (!string.Equals(_trackedGpuInfoLabel.Text, infoText, StringComparison.Ordinal))
            {
                _trackedGpuInfoLabel.Text = infoText;
            }
        }

        SetTitle("gpuUsage", $"{ShortenName(gpuName, 18)} usage");
        SetTitle("gpuTemp", $"{ShortenName(gpuName, 18)} temp");
        SetTitle("gpuPower", $"{ShortenName(gpuName, 18)} power");
    }

    private void SetTitle(string key, string text)
    {
        if (_titleLabels.TryGetValue(key, out var title) &&
            !string.Equals(title.Text, text, StringComparison.Ordinal))
        {
            title.Text = text;
        }
    }

    private static string ShortenName(string value, int maxLength)
    {
        if (value.Length <= maxLength)
        {
            return value;
        }

        return value[..Math.Max(1, maxLength - 3)] + "...";
    }

    private void SetValue(string key, string value)
    {
        if (_valueLabels.TryGetValue(key, out var label))
        {
            if (!string.Equals(label.Text, value, StringComparison.Ordinal))
            {
                label.Text = value;
            }
        }
    }

    private static string FormatPercent(float? value)
        => value is null ? "N/A" : $"{value.Value:0.0}%";

    private static string FormatTemperature(float? value)
        => value is null ? "N/A" : $"{value.Value:0.0} C";

    private static string FormatPower(float? value)
        => value is null ? "N/A" : $"{value.Value:0.0} W";

    private static string FormatFps(float? value)
        => value is null ? "N/A" : $"{value.Value:0.0} FPS";

    private void Cleanup()
    {
        _timer.Stop();
        _timer.Dispose();
        _fpsMonitor.Dispose();
        _overlayForm.Dispose();
    }
}
