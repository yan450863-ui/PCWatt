using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using PCWatt.Core.Models;

namespace PCWatt.App.Controls;

public sealed partial class PowerTrend
{
    private DateTimeOffset? _keyboardBucketStart;
    private EnergyBucket? KeyboardBucket => _keyboardBucketStart is { } start
        ? History?.Buckets.FirstOrDefault(bucket => bucket.Energy.Start == start) : null;

    private static void HistoryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var chart = (PowerTrend)d;
        if (e.OldValue is not EnergyHistory previous || e.NewValue is not EnergyHistory current ||
            previous.Period != current.Period || previous.Source != current.Source ||
            previous.Summary.Start != current.Summary.Start)
        {
            chart._hoverX = null;
            chart._keyboardBucketStart = null;
        }
        else if (chart.KeyboardBucket is null) chart._keyboardBucketStart = null;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && (Keyboard.Modifiers == ModifierKeys.None) && SelectHistoryPoint(e.Key))
            e.Handled = true;
    }

    internal bool SelectHistoryPoint(Key key)
    {
        if (!IsHistoryMode || History?.Buckets is not { Count: > 0 } buckets) return false;
        if (key is not (Key.Left or Key.Right or Key.Home or Key.End or Key.Escape)) return false;
        if (key == Key.Escape && _keyboardBucketStart is null && _hoverX is null) return false;

        var last = buckets.Count - 1;
        var current = -1;
        for (var i = 0; i < buckets.Count; i++)
        {
            if (buckets[i].Energy.Start != _keyboardBucketStart) continue;
            current = i;
            break;
        }
        var next = key switch
        {
            Key.Left => current < 0 ? last : Math.Max(0, current - 1),
            Key.Right => Math.Min(last, current + 1),
            Key.Home => 0,
            Key.End => last,
            _ => -1
        };

        var previousReading = KeyboardReading;
        _hoverX = null;
        _keyboardBucketStart = next >= 0 ? buckets[next].Energy.Start : null;
        InvalidateVisual();

        var reading = KeyboardReading;
        if (reading.Length > 0 && reading != previousReading && UIElementAutomationPeer.FromElement(this) is { } peer)
            peer.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, reading, "PCWattHistory");
        return true;
    }

    private string KeyboardReading => KeyboardBucket is { } bucket && History is { } history
        ? HistoryTooltip(bucket, TimeZone, HistoryAxis(history.Buckets).Scale == 1000d).Replace('\n', '，') : "";

    protected override AutomationPeer OnCreateAutomationPeer() => new TrendAutomationPeer(this);

    private sealed class TrendAutomationPeer(PowerTrend chart) : FrameworkElementAutomationPeer(chart), IValueProvider
    {
        protected override string GetClassNameCore() => nameof(PowerTrend);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;
        protected override string GetHelpTextCore() => chart.IsHistoryMode ? "左右键查看各时段，Home 和 End 移到两端，Esc 收起读数。" : "";
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Value && chart.IsHistoryMode ? this : base.GetPattern(pattern);
        public bool IsReadOnly => true;
        public string Value => chart.KeyboardReading;
        public void SetValue(string value) => throw new InvalidOperationException("趋势图读数为只读。");
    }
}
