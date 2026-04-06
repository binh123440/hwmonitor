using System.Drawing.Drawing2D;
using System.Diagnostics;
using LiteTelemetryMonitor.Models;
using LiteTelemetryMonitor.Services;

namespace LiteTelemetryMonitor;

public sealed class MainForm : Form
{
    private static readonly Color BackgroundTopColor = Color.FromArgb(244, 248, 253);
    private static readonly Color BackgroundBottomColor = Color.FromArgb(233, 241, 251);
    private static readonly Color CardBackgroundColor = Color.FromArgb(252, 253, 255);
    private static readonly Color CardBorderColor = Color.FromArgb(216, 226, 238);
    private static readonly Color AccentColor = Color.FromArgb(14, 118, 206);
    private static readonly Color AccentSoftColor = Color.FromArgb(228, 242, 255);
    private static readonly Color HeaderTextColor = Color.FromArgb(27, 37, 53);
    private static readonly Color MutedTextColor = Color.FromArgb(96, 110, 128);

    private const int CardCornerRadius = 14;

    private readonly HardwareMonitorService _hardwareService = new();
    private readonly FpsMonitor _fpsMonitor = new();
    private readonly MiniOverlayForm _overlayForm = new();
    private readonly UserPreferencesService _userPreferencesService = new();
    private readonly ToolTip _toolTip = new();

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer _fadeInTimer = new() { Interval = 15 };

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
    private string? _customCpuOverlayName;
    private string? _customGpuOverlayName;
    private string _latestCpuName = "CPU";
    private string _latestGpuName = "GPU";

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
        MinimumSize = new Size(760, 480);
        Font = CreateUiFont("Segoe UI", 10F, FontStyle.Regular);
        BackColor = BackgroundTopColor;
        Opacity = 0;

        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint,
            true);

        BuildUi();
        LoadOverlayNamePreferences();
        ApplyOverlayCustomHardwareNames();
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

        _fadeInTimer.Tick += (_, _) => HandleFadeInTick();
        Shown += (_, _) => StartFadeIn();

        FormClosing += (_, _) => Cleanup();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        using var brush = new LinearGradientBrush(
            ClientRectangle,
            BackgroundTopColor,
            BackgroundBottomColor,
            LinearGradientMode.Vertical);

        e.Graphics.FillRectangle(brush, ClientRectangle);
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(20, 18, 20, 20),
            BackColor = Color.Transparent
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
            Margin = new Padding(0, 0, 0, 14),
            BackColor = Color.Transparent
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var titleStack = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            AutoSize = true,
            BackColor = Color.Transparent
        };
        titleStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        titleStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var titleLabel = new Label
        {
            AutoSize = true,
            Text = "Lite Telemetry Command Center",
            Font = CreateUiFont("Bahnschrift SemiBold", 18F, FontStyle.Bold),
            ForeColor = HeaderTextColor,
            Margin = new Padding(0)
        };

        var subtitleLabel = new Label
        {
            AutoSize = true,
            Text = "Realtime CPU, GPU va FPS dashboard voi auto game detection",
            Font = CreateUiFont("Segoe UI", 9.75F, FontStyle.Regular),
            ForeColor = MutedTextColor,
            Margin = new Padding(0, 4, 0, 0)
        };

        _toggleDisplayModeButton = new Button
        {
            Text = "Mode: Names",
            AutoSize = true,
            Margin = new Padding(8, 0, 0, 0),
            Anchor = AnchorStyles.Right
        };
        _toggleDisplayModeButton.Click += (_, _) => ToggleDisplayMode();
        ApplyButtonStyle(_toggleDisplayModeButton, accent: false);

        _toggleOverlayButton = new Button
        {
            Text = "Show Overlay",
            AutoSize = true,
            Margin = new Padding(8, 0, 0, 0),
            Anchor = AnchorStyles.Right
        };
        _toggleOverlayButton.Click += (_, _) => ToggleOverlay();
        ApplyButtonStyle(_toggleOverlayButton, accent: true);

        var rightButtons = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 6, 0, 0)
        };

        rightButtons.Controls.Add(_toggleDisplayModeButton);
        rightButtons.Controls.Add(_toggleOverlayButton);

        titleStack.Controls.Add(titleLabel, 0, 0);
        titleStack.Controls.Add(subtitleLabel, 0, 1);

        header.Controls.Add(titleStack, 0, 0);
        header.Controls.Add(rightButtons, 1, 0);

        root.Controls.Add(header, 0, 0);

        var fpsPanel = BuildFpsPanel();
        root.Controls.Add(fpsPanel, 0, 1);

        var metricsPanel = BuildMetricsPanel();
        root.Controls.Add(metricsPanel, 0, 2);
    }

    private Control BuildFpsPanel()
    {
        var panel = CreateCardPanel(
            "FPS Tracking",
            "PresentMon duoc tai tu dong, game process se detect va start FPS tu dong",
            DockStyle.Top,
            autoSize: true,
            margin: new Padding(0, 0, 0, 14),
            out var cardBody);

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 4,
            AutoSize = true,
            BackColor = CardBackgroundColor
        };

        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var pathLabel = new Label { Text = "PresentMon path:", AutoSize = true, Anchor = AnchorStyles.Left };
        ApplyMetaLabelStyle(pathLabel);

        _presentMonPathBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Text = "Auto download va bootstrap luc app startup",
            ReadOnly = true
        };
        ApplyTextInputStyle(_presentMonPathBox);

        _toggleFpsButton = new Button
        {
            Text = "AUTO MODE",
            AutoSize = true,
            Enabled = true,
            TabStop = false
        };
        ApplyBadgeButtonStyle(_toggleFpsButton);

        var processLabel = new Label
        {
            Text = "Game process:",
            AutoSize = true,
            Anchor = AnchorStyles.Left
        };
        ApplyMetaLabelStyle(processLabel);

        _processNameComboBox = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDown,
            AutoCompleteMode = AutoCompleteMode.SuggestAppend,
            AutoCompleteSource = AutoCompleteSource.ListItems
        };
        ApplyComboBoxStyle(_processNameComboBox);

        var refreshAppsButton = new Button
        {
            Text = "Refresh apps",
            AutoSize = true
        };
        refreshAppsButton.Click += (_, _) => RefreshRunningProcesses();
        ApplyButtonStyle(refreshAppsButton, accent: false);

        var trackedGpuLabel = new Label
        {
            Text = "Tracked GPU:",
            AutoSize = true,
            Anchor = AnchorStyles.Left
        };
        ApplyMetaLabelStyle(trackedGpuLabel);

        _gpuSelectorComboBox = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _gpuSelectorComboBox.SelectedIndexChanged += (_, _) => ApplySelectedGpuFromCombo();
        ApplyComboBoxStyle(_gpuSelectorComboBox);

        var refreshGpuButton = new Button
        {
            Text = "Refresh GPUs",
            AutoSize = true
        };
        refreshGpuButton.Click += (_, _) => RefreshGpuChoices();
        ApplyButtonStyle(refreshGpuButton, accent: false);

        _fpsStatusLabel = new Label
        {
            Text = "FPS: disabled",
            AutoSize = true,
            ForeColor = Color.FromArgb(39, 90, 145),
            BackColor = AccentSoftColor,
            Font = CreateUiFont("Segoe UI Semibold", 9.25F, FontStyle.Bold),
            Margin = new Padding(0, 6, 0, 0)
        };
        _fpsStatusLabel.Padding = new Padding(10, 6, 10, 6);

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

        cardBody.Controls.Add(grid, 0, 0);

        RefreshRunningProcesses();
        RefreshGpuChoices();

        return panel;
    }

    private Control BuildMetricsPanel()
    {
        var panel = CreateCardPanel(
            "Realtime Telemetry",
            "Live readings duoc cap nhat moi giay va dong bo voi mini overlay",
            DockStyle.Fill,
            autoSize: false,
            margin: new Padding(0),
            out var cardBody);

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = CardBackgroundColor
        };
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _trackedGpuInfoLabel = new Label
        {
            Text = "Tracked GPU: N/A",
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8),
            ForeColor = MutedTextColor,
            Font = CreateUiFont("Segoe UI Semibold", 9F, FontStyle.Bold)
        };
        _trackedGpuInfoLabel.Padding = new Padding(8, 6, 8, 6);
        _trackedGpuInfoLabel.BackColor = Color.FromArgb(242, 246, 251);

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            AutoSize = true,
            BackColor = CardBackgroundColor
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

        EnableOverlayNameCustomization();

        content.Controls.Add(_trackedGpuInfoLabel, 0, 0);
        content.Controls.Add(grid, 0, 1);
        cardBody.Controls.Add(content, 0, 0);
        return panel;
    }

    private void AddMetricRow(TableLayoutPanel panel, int rowIndex, string metricTitle, string key)
    {
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var title = new Label
        {
            Text = metricTitle,
            AutoSize = true,
            Margin = new Padding(0, 8, 0, 8),
            ForeColor = Color.FromArgb(72, 86, 103),
            Font = CreateUiFont("Bahnschrift", 10F, FontStyle.Regular)
        };

        var value = new Label
        {
            Text = "--",
            AutoSize = true,
            Margin = new Padding(0, 8, 0, 8),
            ForeColor = GetMetricValueColor(key),
            Font = CreateUiFont("Bahnschrift SemiBold", 12F, FontStyle.Bold)
        };

        panel.Controls.Add(title, 0, rowIndex);
        panel.Controls.Add(value, 1, rowIndex);

        _titleLabels[key] = title;
        _valueLabels[key] = value;
    }

    private void EnableOverlayNameCustomization()
    {
        MakeComponentNameEditable("cpuUsage", isCpuComponent: true);
        MakeComponentNameEditable("gpuUsage", isCpuComponent: false);
    }

    private void MakeComponentNameEditable(string metricKey, bool isCpuComponent)
    {
        if (!_titleLabels.TryGetValue(metricKey, out var label))
        {
            return;
        }

        label.Cursor = Cursors.Hand;
        label.Font = CreateUiFont("Bahnschrift SemiBold", 10F, FontStyle.Bold);
        label.ForeColor = AccentColor;

        _toolTip.SetToolTip(
            label,
            isCpuComponent
                ? "Click to customize CPU name shown on overlay"
                : "Click to customize GPU name shown on overlay");

        label.Click += (_, _) => EditOverlayComponentName(isCpuComponent);
    }

    private void EditOverlayComponentName(bool isCpuComponent)
    {
        var componentName = isCpuComponent ? "CPU" : "GPU";
        var currentCustomName = isCpuComponent ? _customCpuOverlayName : _customGpuOverlayName;
        var autoDetectedName = isCpuComponent ? _latestCpuName : _latestGpuName;
        var initialValue = string.IsNullOrWhiteSpace(currentCustomName)
            ? autoDetectedName
            : currentCustomName;

        if (!TryPromptForOverlayName(componentName, initialValue, out var customName))
        {
            return;
        }

        if (isCpuComponent)
        {
            _customCpuOverlayName = customName;
        }
        else
        {
            _customGpuOverlayName = customName;
        }

        SaveOverlayNamePreferences();
        ApplyOverlayCustomHardwareNames();
        UpdateTrackedGpuPresentation(_latestGpuName);
    }

    private bool TryPromptForOverlayName(string componentName, string? initialValue, out string? customName)
    {
        customName = null;

        using var dialog = new Form
        {
            Text = $"Overlay Name - {componentName}",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowIcon = false,
            ShowInTaskbar = false,
            ClientSize = new Size(440, 170),
            Font = CreateUiFont("Segoe UI", 9.5F, FontStyle.Regular)
        };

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

        var descriptionLabel = new Label
        {
            AutoSize = true,
            Text = $"Set custom {componentName} name for overlay. Leave empty to reset automatic name.",
            ForeColor = Color.FromArgb(72, 86, 103)
        };

        var nameBox = new TextBox
        {
            Dock = DockStyle.Top,
            Text = initialValue ?? string.Empty,
            Margin = new Padding(0, 8, 0, 0)
        };

        var buttonBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Margin = new Padding(0, 12, 0, 0)
        };

        var saveButton = new Button
        {
            Text = "Save",
            AutoSize = true,
            DialogResult = DialogResult.OK,
            Margin = new Padding(8, 0, 0, 0)
        };
        ApplyButtonStyle(saveButton, accent: true);

        var cancelButton = new Button
        {
            Text = "Cancel",
            AutoSize = true,
            DialogResult = DialogResult.Cancel
        };
        ApplyButtonStyle(cancelButton, accent: false);

        buttonBar.Controls.Add(saveButton);
        buttonBar.Controls.Add(cancelButton);

        root.Controls.Add(descriptionLabel, 0, 0);
        root.Controls.Add(nameBox, 0, 1);
        root.Controls.Add(buttonBar, 0, 2);

        dialog.Controls.Add(root);
        dialog.AcceptButton = saveButton;
        dialog.CancelButton = cancelButton;

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return false;
        }

        var enteredName = nameBox.Text.Trim();
        customName = string.IsNullOrWhiteSpace(enteredName) ? null : enteredName;
        return true;
    }

    private void ApplyOverlayCustomHardwareNames()
    {
        _overlayForm.SetCustomHardwareNames(_customCpuOverlayName, _customGpuOverlayName);
    }

    private void LoadOverlayNamePreferences()
    {
        var preferences = _userPreferencesService.LoadOverlayNamePreferences();
        _customCpuOverlayName = preferences.CpuOverlayName;
        _customGpuOverlayName = preferences.GpuOverlayName;
    }

    private void SaveOverlayNamePreferences()
    {
        var preferences = new OverlayNamePreferences
        {
            CpuOverlayName = _customCpuOverlayName,
            GpuOverlayName = _customGpuOverlayName
        };

        _userPreferencesService.SaveOverlayNamePreferences(preferences);
    }

    private static string ResolveComponentDisplayName(string? customName, string? autoDetectedName, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(customName))
        {
            return customName;
        }

        if (!string.IsNullOrWhiteSpace(autoDetectedName))
        {
            return autoDetectedName;
        }

        return fallback;
    }

    private static Font CreateUiFont(string family, float size, FontStyle style)
    {
        try
        {
            return new Font(family, size, style, GraphicsUnit.Point);
        }
        catch
        {
            return new Font("Segoe UI", size, style, GraphicsUnit.Point);
        }
    }

    private static Color GetMetricValueColor(string key)
        => key switch
        {
            "cpuUsage" => Color.FromArgb(192, 94, 33),
            "gpuUsage" => Color.FromArgb(26, 102, 189),
            "cpuTemp" or "gpuTemp" => Color.FromArgb(197, 73, 66),
            "cpuPower" or "gpuPower" => Color.FromArgb(40, 141, 96),
            "fps" => Color.FromArgb(142, 87, 31),
            _ => Color.FromArgb(34, 43, 58)
        };

    private static void ApplyMetaLabelStyle(Label label)
    {
        label.Font = CreateUiFont("Segoe UI Semibold", 9F, FontStyle.Bold);
        label.ForeColor = Color.FromArgb(79, 92, 110);
    }

    private void ApplyButtonStyle(Button button, bool accent)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = accent ? AccentColor : Color.FromArgb(198, 212, 230);
        button.FlatAppearance.MouseOverBackColor = accent
            ? Color.FromArgb(11, 104, 183)
            : Color.FromArgb(240, 246, 254);
        button.FlatAppearance.MouseDownBackColor = accent
            ? Color.FromArgb(9, 93, 167)
            : Color.FromArgb(230, 239, 250);

        button.UseVisualStyleBackColor = false;
        button.BackColor = accent ? AccentColor : Color.FromArgb(247, 251, 255);
        button.ForeColor = accent ? Color.White : Color.FromArgb(45, 62, 83);
        button.Font = CreateUiFont("Segoe UI Semibold", 9F, FontStyle.Bold);
        button.Padding = new Padding(10, 5, 10, 5);
        button.Cursor = Cursors.Hand;
    }

    private void ApplyBadgeButtonStyle(Button button)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.UseVisualStyleBackColor = false;
        button.BackColor = AccentSoftColor;
        button.ForeColor = AccentColor;
        button.Font = CreateUiFont("Segoe UI Semibold", 9F, FontStyle.Bold);
        button.Padding = new Padding(12, 6, 12, 6);
        button.Margin = new Padding(0);
        button.Cursor = Cursors.Default;
    }

    private static void ApplyTextInputStyle(TextBox textBox)
    {
        textBox.BorderStyle = BorderStyle.FixedSingle;
        textBox.BackColor = Color.White;
        textBox.ForeColor = Color.FromArgb(38, 49, 66);
        textBox.Font = CreateUiFont("Segoe UI", 9.5F, FontStyle.Regular);
    }

    private static void ApplyComboBoxStyle(ComboBox comboBox)
    {
        comboBox.FlatStyle = FlatStyle.Flat;
        comboBox.BackColor = Color.White;
        comboBox.ForeColor = Color.FromArgb(38, 49, 66);
        comboBox.Font = CreateUiFont("Segoe UI", 9.5F, FontStyle.Regular);
    }

    private Panel CreateCardPanel(
        string title,
        string subtitle,
        DockStyle dock,
        bool autoSize,
        Padding margin,
        out TableLayoutPanel body)
    {
        var card = new Panel
        {
            Dock = dock,
            AutoSize = autoSize,
            Margin = margin,
            Padding = new Padding(16),
            BackColor = CardBackgroundColor
        };

        card.Paint += PaintCard;
        card.Resize += (_, _) => ApplyRoundedRegion(card, CardCornerRadius);
        ApplyRoundedRegion(card, CardCornerRadius);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = CardBackgroundColor,
            AutoSize = autoSize
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(autoSize
            ? new RowStyle(SizeType.AutoSize)
            : new RowStyle(SizeType.Percent, 100F));

        var titleLabel = new Label
        {
            Text = title,
            AutoSize = true,
            ForeColor = HeaderTextColor,
            Font = CreateUiFont("Bahnschrift SemiBold", 12.5F, FontStyle.Bold),
            Margin = new Padding(0)
        };

        var subtitleLabel = new Label
        {
            Text = subtitle,
            AutoSize = true,
            ForeColor = MutedTextColor,
            Font = CreateUiFont("Segoe UI", 9F, FontStyle.Regular),
            Margin = new Padding(0, 4, 0, 0)
        };

        body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 1,
            BackColor = CardBackgroundColor,
            Margin = new Padding(0, 12, 0, 0),
            AutoSize = autoSize
        };
        body.RowStyles.Add(autoSize
            ? new RowStyle(SizeType.AutoSize)
            : new RowStyle(SizeType.Percent, 100F));

        layout.Controls.Add(titleLabel, 0, 0);
        layout.Controls.Add(subtitleLabel, 0, 1);
        layout.Controls.Add(body, 0, 2);

        card.Controls.Add(layout);
        return card;
    }

    private void PaintCard(object? sender, PaintEventArgs e)
    {
        if (sender is not Panel panel)
        {
            return;
        }

        if (panel.Width < 3 || panel.Height < 3)
        {
            return;
        }

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        var rect = new Rectangle(0, 0, panel.Width - 1, panel.Height - 1);
        using var path = CreateRoundedPath(rect, CardCornerRadius);
        using var borderPen = new Pen(CardBorderColor, 1f);

        e.Graphics.DrawPath(borderPen, path);
    }

    private static GraphicsPath CreateRoundedPath(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var diameter = radius * 2;
        var arc = new Rectangle(bounds.X, bounds.Y, diameter, diameter);

        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = bounds.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = bounds.X;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();

        return path;
    }

    private static void ApplyRoundedRegion(Control control, int radius)
    {
        if (control.Width < 2 || control.Height < 2)
        {
            return;
        }

        using var path = CreateRoundedPath(new Rectangle(0, 0, control.Width, control.Height), radius);
        var oldRegion = control.Region;
        control.Region = new Region(path);
        oldRegion?.Dispose();
    }

    private void StartFadeIn()
    {
        Opacity = 0;
        _fadeInTimer.Start();
    }

    private void HandleFadeInTick()
    {
        if (Opacity >= 1)
        {
            _fadeInTimer.Stop();
            Opacity = 1;
            return;
        }

        Opacity = Math.Min(1, Opacity + 0.08);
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

        var bgColor = color.ToArgb() switch
        {
            var argb when argb == Color.DarkGreen.ToArgb() => Color.FromArgb(226, 246, 233),
            var argb when argb == Color.DarkOrange.ToArgb() => Color.FromArgb(255, 243, 224),
            var argb when argb == Color.DarkRed.ToArgb() => Color.FromArgb(255, 231, 231),
            _ => AccentSoftColor
        };

        if (_fpsStatusLabel.BackColor != bgColor)
        {
            _fpsStatusLabel.BackColor = bgColor;
        }
    }

    private void RefreshUi()
    {
        var snapshot = _hardwareService.ReadSnapshot();
        var fps = _fpsMonitor.CurrentFps;
        var fpsMonitorRunning = _fpsMonitor.IsRunning;
        var fpsLastError = _fpsMonitor.LastError;

        if (!string.IsNullOrWhiteSpace(snapshot.CpuName))
        {
            _latestCpuName = snapshot.CpuName;
        }

        if (!string.IsNullOrWhiteSpace(snapshot.GpuName))
        {
            _latestGpuName = snapshot.GpuName;
        }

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

        if (!string.IsNullOrWhiteSpace(gpuName))
        {
            _latestGpuName = gpuName;
        }

        if (string.IsNullOrWhiteSpace(gpuName) &&
            _gpuSelectorComboBox?.SelectedItem is GpuChoiceItem item)
        {
            gpuName = item.Name;
            if (!string.IsNullOrWhiteSpace(gpuName))
            {
                _latestGpuName = gpuName;
            }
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

        var cpuDisplayName = ResolveComponentDisplayName(_customCpuOverlayName, _latestCpuName, "CPU");
        var gpuDisplayName = ResolveComponentDisplayName(_customGpuOverlayName, _latestGpuName, "GPU");

        SetTitle("cpuUsage", $"{ShortenName(cpuDisplayName, 18)} usage");
        SetTitle("cpuTemp", $"{ShortenName(cpuDisplayName, 18)} temp");
        SetTitle("cpuPower", $"{ShortenName(cpuDisplayName, 18)} power");

        SetTitle("gpuUsage", $"{ShortenName(gpuDisplayName, 18)} usage");
        SetTitle("gpuTemp", $"{ShortenName(gpuDisplayName, 18)} temp");
        SetTitle("gpuPower", $"{ShortenName(gpuDisplayName, 18)} power");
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
        _fadeInTimer.Stop();
        _fadeInTimer.Dispose();
        _toolTip.Dispose();
        _fpsMonitor.Dispose();
        _overlayForm.Dispose();
    }
}
