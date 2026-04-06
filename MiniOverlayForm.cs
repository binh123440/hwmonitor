using LiteTelemetryMonitor.Models;

namespace LiteTelemetryMonitor;

public sealed class MiniOverlayForm : Form
{
    private static readonly Color OverlayTransparencyColor = Color.Fuchsia;

    private readonly Dictionary<string, Label> _valueLabels = new();
    private readonly Dictionary<string, Label> _titleLabels = new();

    private OverlayDisplayMode _displayMode = OverlayDisplayMode.HardwareNames;
    private string _cpuDisplayName = "CPU";
    private string _gpuDisplayName = "GPU";
    private string? _customCpuDisplayName;
    private string? _customGpuDisplayName;

    private Point _dragOffset;
    private bool _dragging;

    public MiniOverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        ShowInTaskbar = false;

        // Pixels with TransparencyKey color become fully transparent.
        BackColor = OverlayTransparencyColor;
        TransparencyKey = OverlayTransparencyColor;
        ForeColor = Color.WhiteSmoke;
        Opacity = 1;
        Padding = new Padding(6);
        Size = new Size(420, 224);

        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        Text = "Mini Overlay";

        BuildUi();

        Load += (_, _) => PlaceNearTopRight();
        FormClosing += OnFormClosing;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int WsExToolWindow = 0x00000080;
            var createParams = base.CreateParams;
            createParams.ExStyle |= WsExToolWindow;
            return createParams;
        }
    }

    public void UpdateTelemetry(TelemetrySnapshot snapshot, float? fps)
    {
        var titleChanged = false;

        if (!string.IsNullOrWhiteSpace(snapshot.CpuName) &&
            !string.Equals(_cpuDisplayName, snapshot.CpuName, StringComparison.Ordinal))
        {
            _cpuDisplayName = snapshot.CpuName;
            titleChanged = true;
        }

        if (!string.IsNullOrWhiteSpace(snapshot.GpuName) &&
            !string.Equals(_gpuDisplayName, snapshot.GpuName, StringComparison.Ordinal))
        {
            _gpuDisplayName = snapshot.GpuName;
            titleChanged = true;
        }

        if (titleChanged)
        {
            UpdateTitleTexts();
        }

        SetValue("cpuUsage", FormatPercent(snapshot.CpuUtilizationPercent));
        SetValue("gpuUsage", FormatPercent(snapshot.GpuUtilizationPercent));
        SetValue("cpuTemp", FormatTemperature(snapshot.CpuTemperatureC));
        SetValue("gpuTemp", FormatTemperature(snapshot.GpuTemperatureC));
        SetValue("cpuPower", FormatPower(snapshot.CpuPackagePowerW));
        SetValue("gpuPower", FormatPower(snapshot.GpuPowerW));
        SetValue("fps", FormatFps(fps));
    }

    public void SetDisplayMode(OverlayDisplayMode displayMode)
    {
        if (_displayMode == displayMode)
        {
            return;
        }

        _displayMode = displayMode;
        UpdateTitleTexts();
    }

    public void SetCustomHardwareNames(string? cpuDisplayName, string? gpuDisplayName)
    {
        var normalizedCpu = NormalizeName(cpuDisplayName);
        var normalizedGpu = NormalizeName(gpuDisplayName);

        if (string.Equals(_customCpuDisplayName, normalizedCpu, StringComparison.Ordinal) &&
            string.Equals(_customGpuDisplayName, normalizedGpu, StringComparison.Ordinal))
        {
            return;
        }

        _customCpuDisplayName = normalizedCpu;
        _customGpuDisplayName = normalizedGpu;
        UpdateTitleTexts();
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 1,
            BackColor = Color.Transparent
        };

        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var metrics = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 7,
            BackColor = Color.Transparent
        };

        metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72F));
        metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28F));

        AddMetricRow(metrics, 0, "CPU", "cpuUsage");
        AddMetricRow(metrics, 1, "GPU", "gpuUsage");
        AddMetricRow(metrics, 2, "CPU temp", "cpuTemp");
        AddMetricRow(metrics, 3, "GPU temp", "gpuTemp");
        AddMetricRow(metrics, 4, "CPU W", "cpuPower");
        AddMetricRow(metrics, 5, "GPU W", "gpuPower");
        AddMetricRow(metrics, 6, "FPS", "fps");

        root.Controls.Add(metrics, 0, 0);

        Controls.Add(root);

        UpdateTitleTexts();
        RegisterDragHandlers(this);
    }

    private void AddMetricRow(TableLayoutPanel panel, int rowIndex, string metricTitle, string key)
    {
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var titleLabel = new Label
        {
            Text = metricTitle,
            AutoSize = true,
            Margin = new Padding(0, 2, 0, 2),
            ForeColor = GetTitleColor(key),
            BackColor = Color.Transparent
        };

        var valueLabel = new Label
        {
            Text = "N/A",
            AutoSize = true,
            Margin = new Padding(0, 2, 0, 2),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point),
            ForeColor = GetValueColor(key),
            BackColor = Color.Transparent
        };

        panel.Controls.Add(titleLabel, 0, rowIndex);
        panel.Controls.Add(valueLabel, 1, rowIndex);

        _titleLabels[key] = titleLabel;
        _valueLabels[key] = valueLabel;
    }

    private void UpdateTitleTexts()
    {
        SetTitleText("cpuUsage", GetHardwareTitle(_customCpuDisplayName, _cpuDisplayName, "CPU"));
        SetTitleText("gpuUsage", GetHardwareTitle(_customGpuDisplayName, _gpuDisplayName, "GPU"));

        SetTitleText("cpuTemp", "CPU temp");
        SetTitleText("gpuTemp", "GPU temp");

        SetTitleText("cpuPower", "CPU W");
        SetTitleText("gpuPower", "GPU W");
        SetTitleText("fps", "FPS");
    }

    private string GetHardwareTitle(string? customDisplayName, string detectedDisplayName, string fallbackTitle)
    {
        if (!string.IsNullOrWhiteSpace(customDisplayName))
        {
            return customDisplayName;
        }

        if (_displayMode != OverlayDisplayMode.HardwareNames)
        {
            return fallbackTitle;
        }

        return string.IsNullOrWhiteSpace(detectedDisplayName) ? fallbackTitle : detectedDisplayName;
    }

    private static string? NormalizeName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }

    private void SetTitleText(string key, string value)
    {
        if (_titleLabels.TryGetValue(key, out var label) &&
            !string.Equals(label.Text, value, StringComparison.Ordinal))
        {
            label.Text = value;
        }
    }

    private static string ShortenName(string name, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length <= maxLength)
        {
            return string.IsNullOrWhiteSpace(name) ? "N/A" : name;
        }

        return name[..Math.Max(1, maxLength - 3)] + "...";
    }

    private static Color GetTitleColor(string key)
        => key switch
        {
            "cpuUsage" => Color.FromArgb(255, 214, 161),
            "gpuUsage" => Color.FromArgb(176, 220, 255),
            "cpuTemp" or "gpuTemp" => Color.FromArgb(255, 191, 191),
            "cpuPower" or "gpuPower" => Color.FromArgb(190, 240, 199),
            "fps" => Color.FromArgb(255, 238, 184),
            _ => Color.Gainsboro
        };

    private static Color GetValueColor(string key)
        => key switch
        {
            "cpuUsage" => Color.FromArgb(255, 182, 73),
            "gpuUsage" => Color.FromArgb(107, 191, 255),
            "cpuTemp" or "gpuTemp" => Color.FromArgb(255, 138, 128),
            "cpuPower" or "gpuPower" => Color.FromArgb(124, 223, 150),
            "fps" => Color.FromArgb(255, 229, 102),
            _ => Color.White
        };

    private void RegisterDragHandlers(Control control)
    {
        control.MouseDown += DragMouseDown;
        control.MouseMove += DragMouseMove;
        control.MouseUp += DragMouseUp;

        foreach (Control child in control.Controls)
        {
            RegisterDragHandlers(child);
        }
    }

    private void DragMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        _dragging = true;
        _dragOffset = new Point(Cursor.Position.X - Left, Cursor.Position.Y - Top);
    }

    private void DragMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        Location = new Point(
            Cursor.Position.X - _dragOffset.X,
            Cursor.Position.Y - _dragOffset.Y);
    }

    private void DragMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            _dragging = false;
        }
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
    }

    private void PlaceNearTopRight()
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        Location = new Point(area.Right - Width - 24, area.Top + 24);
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
}
