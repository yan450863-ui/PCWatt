using PCWatt.Core.Abstractions;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace PCWatt.App.Services;

public sealed class TrayService : IDisposable, IUserNotificationSink
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ContextMenuStrip _menu = new();
    private readonly System.Drawing.Icon _image;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private bool _disposed;
    private readonly ISamplingController _sampling;
    private readonly Func<string> _hoverText;
    private long _lastHoverAt;
    public bool IsAvailable => !_disposed;
    public TrayService(ISamplingController sampling, Action open, Action settings, Func<Task> toggle, Func<Task> exit,
        Action<string> reportError, Func<string?>? selectedSource = null, Func<string>? hoverText = null)
    {
        _sampling = sampling;
        _hoverText = hoverText ?? (() => "PC Watt · 等待硬件读数");
        _image = BrandIcon.TrayIcon();
        var recent = new Forms.ToolStripLabel("最近功耗：暂无有效记录");
        var pause = new Forms.ToolStripMenuItem("暂停记录");
        var toggling = false;
        pause.Click += async (_, _) =>
        {
            if (toggling) return;
            toggling = true; pause.Enabled = false;
            try { await toggle(); }
            catch (Exception e) { reportError(e.Message); }
            finally { toggling = false; if (!_disposed) pause.Enabled = true; }
        };
        _menu.Items.Add(recent);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add("打开 PCWatt", null, (_, _) => open());
        _menu.Items.Add(pause);
        _menu.Items.Add("设置", null, (_, _) => settings());
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add("退出", null, async (_, _) => { try { await exit(); } catch (Exception e) { reportError(e.Message); } });
        _menu.Opening += (_, _) =>
        {
            var coordinator = sampling as PCWatt.Core.Services.SamplingCoordinator;
            var selected = selectedSource?.Invoke();
            var sample = selected is null ? sampling.LatestSample : coordinator?.LatestSamples.FirstOrDefault(s => s.Source == selected);
            var channel = coordinator?.Channels.FirstOrDefault(c => c.Id == sample?.Source);
            var label = channel?.Kind == PCWatt.Core.Models.PowerComponentKind.WholePc ? "整机" : channel?.Name ?? "组件";
            var quality = sample?.QualityFlags.HasFlag(PCWatt.Core.Models.PowerQualityFlags.Simulated) == true ? " · 模拟数据" :
                sample?.IsEstimated == true ? " · 估算" : "";
            recent.Text = sampling.IsPaused ? "记录已暂停" : sample?.HasUsablePower == true
                ? $"最近{label}：{sample.Watts:F1} W{quality} · {sample.Timestamp.ToLocalTime():HH:mm}"
                : "最近功耗：暂无有效记录";
            pause.Text = sampling.IsPaused ? "继续记录" : "暂停记录";
        };
        _icon = new Forms.NotifyIcon { Icon = _image, Text = "PC Watt · 硬件组件功率记录", ContextMenuStrip = _menu, Visible = true };
        _icon.DoubleClick += (_, _) => open();
        _icon.MouseMove += (_, _) =>
        {
            var now = Environment.TickCount64;
            if (now - _lastHoverAt < 250) return;
            UpdateHoverText();
        };
        sampling.StateChanged += OnSamplingChanged;
        UpdateHoverText();
    }
    private void OnSamplingChanged(object? sender, EventArgs e)
    {
        if (_disposed || _dispatcher.HasShutdownStarted) return;
        _ = _dispatcher.InvokeAsync(UpdateHoverText);
    }
    private void UpdateHoverText()
    {
        if (_disposed) return;
        _lastHoverAt = Environment.TickCount64;
        var text = _hoverText();
        if (_icon.Text != text) _icon.Text = text;
    }
    public async Task<bool> TryShowAsync(UserNotification notification, CancellationToken cancellationToken = default)
    {
        return await _dispatcher.InvokeAsync(() =>
        {
            if (_disposed || cancellationToken.IsCancellationRequested) return false;
            _icon.ShowBalloonTip(6000, notification.Title, notification.Message, Forms.ToolTipIcon.Info);
            return true;
        });
    }
    public void Dispose() { if (_disposed) return; _disposed = true; _sampling.StateChanged -= OnSamplingChanged;
        _icon.Visible = false; _icon.Dispose(); _menu.Dispose(); _image.Dispose(); }
}
