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
    private readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private TrayHoverCard? _hoverCard;
    private System.Drawing.Point _hoverAnchor;
    private System.Drawing.Point _lastIconPointer;
    private long _hoverStarted;
    private long _hoverSuppressedUntil;
    public bool IsAvailable => !_disposed;
    public TrayService(ISamplingController sampling, Action open, Action settings, Func<Task> toggle, Func<Task> exit,
        Action<string> reportError, Func<string?>? selectedSource = null, Func<string>? hoverText = null)
    {
        _sampling = sampling;
        _hoverText = hoverText ?? (() => "整机功耗：等待读数");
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
            HideHoverCard();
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
        _icon = new Forms.NotifyIcon { Icon = _image, Text = "整机功耗：等待读数", ContextMenuStrip = _menu, Visible = true };
        _icon.DoubleClick += (_, _) => open();
        _icon.MouseMove += (_, _) => BeginHover();
        _icon.MouseDown += (_, _) => { HideHoverCard(); _hoverSuppressedUntil = Environment.TickCount64 + 700; };
        _hoverTimer.Tick += (_, _) => CheckHover();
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
        var text = _hoverText();
        if (_hoverTimer.IsEnabled)
        {
            _hoverCard?.UpdateReadings(text);
            _hoverCard?.PositionNear(_hoverAnchor);
        }
        else if (_icon.Text != text) _icon.Text = text;
    }
    private void BeginHover()
    {
        if (_disposed || _menu.Visible || Environment.TickCount64 < _hoverSuppressedUntil) return;
        var cursor = Forms.Cursor.Position;
        _lastIconPointer = cursor;
        if (_hoverTimer.IsEnabled) return;
        _hoverAnchor = cursor;
        _hoverStarted = Environment.TickCount64;
        _icon.Text = "";
        _hoverTimer.Start();
    }
    private void CheckHover()
    {
        var cursor = Forms.Cursor.Position;
        // Moving over the icon produces MouseMove events. A different position without one means the pointer left it.
        if (_disposed || _menu.Visible || (cursor != _lastIconPointer && _hoverCard?.Bounds.Contains(cursor) != true))
        { HideHoverCard(); return; }
        if (_hoverCard is not null || Environment.TickCount64 - _hoverStarted < 350) return;
        _hoverCard = new(_hoverText());
        _hoverCard.PositionNear(_hoverAnchor);
        _hoverCard.Show();
        _hoverCard.PositionNear(_hoverAnchor);
    }
    internal void HideHoverCard()
    {
        _hoverTimer.Stop();
        _hoverCard?.Dispose();
        _hoverCard = null;
        if (!_disposed) _icon.Text = _hoverText();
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
    public void Dispose() { if (_disposed) return; _disposed = true; HideHoverCard(); _sampling.StateChanged -= OnSamplingChanged;
        _icon.Visible = false; _icon.Dispose(); _menu.Dispose(); _image.Dispose(); }
}
