using System.ComponentModel;
using PCWatt.Core.Abstractions;
using PCWatt.Core.Models;
using PCWatt.Core.Services;

namespace PCWatt.App.ViewModels;

public sealed partial class MainViewModel
{
    private string? _categoryKey;
    public IReadOnlyList<PowerCategoryOption> PowerCategories { get; } =
        [new("whole", "整机"), new("cpu", "CPU"), new("gpu", "显卡"), new("peripherals", "外设"), new("other", "其他")];
    public string SelectedCategoryKey => IsWholePcView ? "whole" : _categoryKey ?? "cpu";
    public string SelectedCategoryLabel => !HasHardwareChannels ? "模拟演示" : PowerCategories.FirstOrDefault(c => c.Key == SelectedCategoryKey)?.Name ?? "硬件";
    public IReadOnlyList<PowerDeviceOption> DeviceOptions { get; private set; } = [];
    public bool HasDeviceChoices => DeviceOptions.Count > 1;
    private PowerChannel? FocusedChannel => (_dashboard as IChannelDashboardService)?.Channels.FirstOrDefault(c => c.Id == SelectedSource);
    public string SelectedHardwareName => FocusedChannel is { } c ? c.HardwareName == "未提供功率接口" ? "自动估算" :
        c.Kind == PowerComponentKind.WholePc ? c.Scope == "主机 + 外设" ? "主机 + 已配置外设" : "这台电脑 · 不含独立供电外设" : c.HardwareName : "等待读取";
    public string CompactDataBadge => IsSimulated ? "模拟数据" : FocusedChannel is null || !CurrentSourceReadable ? "暂无数据" : FocusedChannel.IsEstimated ? "估算" :
        FocusedChannel is { Kind: PowerComponentKind.Gpu, IsPrimary: false } ? "局部读数" : "传感器读数";
    public string LivePowerHeading => IsWholePcView ? "当前整机功率" : $"当前{SelectedCategoryLabel}功率";
    public string LivePowerBadge => PowerWatts is not null ? CompactDataBadge : "";
    public string LivePowerAverageAndPeak => PowerWatts is not null && TrendSamples.Any(s => s.HasUsablePower)
        ? $"近 10 分钟平均 {AveragePowerLabel} · 峰值 {PeakPowerLabel}" : "";
    public string CompactPowerHint => !IsSampling ? "已暂停 · 暂停时段不补算" : ErrorMessage.Length > 0 ? "读取中断 · 正在重试" :
        HasHardwareChannels && SelectedCategoryKey == "cpu" && HardwareStatus.Cpu.State != HardwareReadinessState.Ready ? HardwareStatus.Cpu.Summary :
        HasHardwareChannels && SelectedCategoryKey == "whole" && HardwareStatus.WholePc.State != HardwareReadinessState.Ready ? HardwareStatus.WholePc.Summary :
        Latest is null ? "等待首次读数" : !Fresh ? "读数已过期 · 等待更新" :
        !CurrentSourceReadable || !Latest.HasUsablePower ? "暂不可读 · 未按零计算" :
        IsSimulated ? "演示数据，非真实测量" : IsWholePcView ? FocusedChannel?.Scope == "主机 + 外设" ? "主机 + 外设估算" : FocusedChannel?.IsEstimated == true ? "主机估算 · 不含独立供电外设" : "电源输入读数 · 不含独立供电外设" :
        SelectedCategoryKey == "peripherals" ? "手动瓦数估算 · 非实测" :
        Latest.IsEstimated && FocusedChannel is { Kind: PowerComponentKind.Memory } ? "通用功率估算，非内存实时实测" :
        Latest.IsEstimated ? "估算功率，非实测" : FocusedChannel is { Kind: PowerComponentKind.Gpu, IsPrimary: false } ? "局部功率，不代表显卡总功耗" : "来自硬件传感器";
    public string CompactCoverage => $"有效记录 {(_snapshot?.Energy.CoveredDuration.TotalMinutes ?? 0):F1} 分钟";
    public string CompactCostHint => CostText == "—" ? "填写电价后自动计算" : "按已记录电量估算";
    public string ChartFooter => IsHistoryMode ? HistoryFooter : !IsSampling ? "已暂停记录" : Latest is null ? "等待第一条记录" :
        "更新于 " + TimeZoneInfo.ConvertTime(Latest.Timestamp, _zone).ToString("HH:mm:ss");
    public bool ShowCpuPermissionHelp => NeedsCpuPermission && (SelectedCategoryKey == "cpu" || SelectedCategoryKey == "whole" && Latest?.HasUsablePower != true);
    public bool ShowHardwareHelp => IsSampling && HasHardwareChannels && (SelectedCategoryKey == "cpu" &&
        HardwareStatus.Cpu.State is not (HardwareReadinessState.Ready or HardwareReadinessState.Detecting) ||
        SelectedCategoryKey == "whole" && HardwareStatus.WholePc.State is not (HardwareReadinessState.Ready or HardwareReadinessState.Detecting));
    public string HardwareHelpMessage => SelectedCategoryKey == "cpu" ? HardwareStatus.Cpu.Summary : $"{HardwareStatus.WholePc.Summary}，可用部件仍会记录。";

    private AsyncRelayCommand? _selectCategory;
    public AsyncRelayCommand SelectCategoryCommand => _selectCategory ??= new(async value =>
    {
        var key = value?.ToString();
        if (key == "memory") key = "other"; // Older saved choices now belong to the main unit's other parts.
        if (_dashboard is not IChannelDashboardService channels || !PowerCategories.Any(c => c.Key == key)) return;
        if (key == "whole") { await ChangePowerViewAsync(true); return; }
        _wholePcView = false; _categoryKey = key; _viewGeneration++;
        _snapshot = null; HistoryData = null; TrendSamples = []; ChartSeries = [];
        UpdateSimpleSelection(channels);
        NotifyAll();
        if (_saveViewMode is not null) await _saveViewMode(false);
        if (_saveChannels is not null) await _saveChannels(_hardwareSource, _visibleSources?.Order(StringComparer.Ordinal).ToArray());
        await RefreshAsync(false, CancellationToken.None);
    }, e => ReportError(e.Message));

    private AsyncRelayCommand? _selectDevice;
    public AsyncRelayCommand SelectDeviceCommand => _selectDevice ??= new(async value =>
    {
        if (_dashboard is not IChannelDashboardService channels || value is not string id || !DeviceOptions.Any(c => c.Id == id)) return;
        channels.SelectedSourceId = id; _hardwareSource = id; _viewGeneration++;
        _snapshot = null; HistoryData = null; TrendSamples = []; ChartSeries = [];
        await SaveAndRefreshChannelsAsync();
    }, e => ReportError(e.Message));

    private void UpdateSimpleSelection(IChannelDashboardService channels)
    {
        if (IsWholePcView) DeviceOptions = [];
        else
        {
            var selected = channels.Channels.FirstOrDefault(c => c.Id == channels.SelectedSourceId);
            _categoryKey ??= selected is null ? "cpu" : CategoryKey(selected.Kind) ?? "cpu";
            var devices = CategoryDevices(channels.Channels, _categoryKey).ToArray();
            if (!devices.Any(c => c.Id == channels.SelectedSourceId))
                channels.SelectedSourceId = (devices.FirstOrDefault(c => c.HardwareName == selected?.HardwareName) ?? devices.FirstOrDefault())?.Id ?? "view:missing:" + _categoryKey;
            _hardwareSource = devices.FirstOrDefault(c => c.Id == channels.SelectedSourceId)?.Id;
            var options = devices.Select((c, index) => (c.Id,
                Name: c.Kind == PowerComponentKind.Gpu ? AutomaticWholePcProfile.IsKnownIntegratedGpu(c.HardwareName) ? "集成显卡" : devices.Count(d => !AutomaticWholePcProfile.IsKnownIntegratedGpu(d.HardwareName)) > 1 ? $"显卡 {index + 1}" : "独立显卡" :
                PowerCategories.First(p => p.Key == _categoryKey).Name + " " + (index + 1), Description: c.HardwareName)).ToArray();
            if (!options.SequenceEqual(DeviceOptions.Select(c => (c.Id, c.Name, c.Description))))
                DeviceOptions = options.Select(option => new PowerDeviceOption(option.Id, option.Name, option.Description)).ToArray();
            foreach (var option in DeviceOptions)
                option.SetSelected(option.Id == channels.SelectedSourceId);
        }
        foreach (var category in PowerCategories) category.SetSelected(category.Key == SelectedCategoryKey);
    }

    private static IEnumerable<PowerChannel> CategoryDevices(IReadOnlyList<PowerChannel> channels, string key)
    {
        if (key == "other") return channels.Where(c => c.Id == OtherPowerView.SourceId);
        if (key == "peripherals") return channels.Where(c => c.Id == PeripheralPowerComposer.ViewSourceId);
        var candidates = channels.Where(c => !c.IsSimulated && c.Availability != PowerAvailability.Disconnected && CategoryKey(c.Kind) == key);
        if (key is "cpu" or "memory") return candidates.OrderByDescending(c => c.IsPrimary).Take(1);
        if (key == "gpu") return candidates.GroupBy(c => c.Id.StartsWith("lhm:", StringComparison.Ordinal) ? c.Id.Split(':', 3)[1] : c.HardwareName)
            .Select(g => g.OrderByDescending(c => c.IsPrimary).ThenByDescending(c => c.Name.Contains("核心", StringComparison.Ordinal)).First())
            .OrderBy(c => AutomaticWholePcProfile.IsKnownIntegratedGpu(c.HardwareName));
        return candidates;
    }

    private static string? CategoryKey(PowerComponentKind kind) => kind switch
    {
        PowerComponentKind.WholePc => "whole", PowerComponentKind.Cpu => "cpu", PowerComponentKind.Gpu => "gpu",
        PowerComponentKind.Peripheral => "peripherals", PowerComponentKind.Memory or PowerComponentKind.Storage or PowerComponentKind.Other or PowerComponentKind.Fan or PowerComponentKind.Motherboard => "other", _ => null
    };
}

public sealed class PowerCategoryOption(string key, string name) : INotifyPropertyChanged
{
    public string Key => key;
    public string Name => name;
    public bool IsSelected { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;
    public void SetSelected(bool selected)
    {
        if (IsSelected == selected) return;
        IsSelected = selected; PropertyChanged?.Invoke(this, new(nameof(IsSelected)));
    }
}

public sealed class PowerDeviceOption(string id, string name, string description) : INotifyPropertyChanged
{
    public string Id => id;
    public string Name => name;
    public string Description => description;
    public bool IsSelected { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;

    public void SetSelected(bool selected)
    {
        if (IsSelected == selected) return;
        IsSelected = selected;
        PropertyChanged?.Invoke(this, new(nameof(IsSelected)));
    }
}
