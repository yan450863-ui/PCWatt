using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using PCWatt.Core.Models;
using PCWatt.Core.Services;
using PCWatt.Infrastructure.Configuration;

namespace PCWatt.App.ViewModels;

public sealed partial class SettingsViewModel(Func<AppSettings> getSettings, Func<Func<AppSettings, AppSettings>, Task> update,
    Func<Task<IReadOnlyList<TariffVersion>>>? readTariffs = null,
    Func<DateOnly, ElectricityTariff, Task>? addTariff = null,
    Func<Task<DailyEnergySnapshot>>? yesterday = null, Func<Task>? priceChanged = null,
    Func<IReadOnlyList<PowerChannel>>? powerChannels = null, Func<Task>? requestAdministrator = null,
    bool administrator = false, Func<Task<string?>>? backupData = null, Func<Task<string?>>? restoreData = null,
    Func<Task>? recheckHardware = null, Action<string>? copyDiagnostics = null, Action? openDriverPage = null) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public bool AutoStartEnabled => getSettings().AutoStartEnabled;
    public bool RequestAdministratorOnLaunch => getSettings().RequestAdministratorOnLaunch;
    public string HardwareAccessStatus => HardwareStatus.Cpu.Detail;
    private AsyncRelayCommand? _enableCpuRead;
    public AsyncRelayCommand EnableCpuReadCommand => _enableCpuRead ??= new(async _ =>
    {
        HasHardwareError = false;
        if (!HardwareStatus.CanRequestAdministrator)
        {
            HardwareFeedback = HardwareStatus.Cpu.Detail;
            Notify();
            return;
        }
        if (administrator)
        {
            HardwareFeedback = "已在管理员模式下运行，但 CPU 接口仍拒绝访问。请检查驱动状态；重复授权无法解决。";
            Notify();
            return;
        }
        if (requestAdministrator is not null) await requestAdministrator();
        HardwareFeedback = "已请求 Windows 授权；若取消，仍继续记录可读取的硬件。";
        Notify();
    }, e => { HasHardwareError = true; HardwareFeedback = "授权未完成：" + e.Message; Notify(); });
    public bool CloseToTray => getSettings().CloseToTray;
    public bool MotionEnabled => getSettings().MotionEnabled;
    public bool StartNotificationEnabled => getSettings().StartNotificationEnabled;
    public bool YesterdayReportEnabled => getSettings().YesterdayReportEnabled;
    public int IntervalSeconds => getSettings().SamplingIntervalSeconds;
    public bool IsMinute => IntervalSeconds == 60;
    public bool IsFive => IntervalSeconds == 5;
    public bool IsTen => IntervalSeconds == 10;
    public bool IsThirty => IntervalSeconds == 30;
    public string Feedback { get; private set; } = "";
    public bool HasSettingsError { get; private set; }
    public string PriceInput { get; set; } = "";
    public DateTime? EffectiveDate { get; set; } = DateTime.Today;
    public IReadOnlyList<string> TariffHistory { get; private set; } = ["尚未配置电价，费用保持未知。"];
    public string TariffFeedback { get; private set; } = "首次可设置历史日期；后续新增版本从今天或未来生效。已有版本保留。";
    public bool HasTariffError { get; private set; }
    public bool NeedsPriceSetup { get; private set; }
    public string YesterdayDetails { get; private set; } = "点击刷新查看昨日覆盖率、估算说明与计价口径。";
    public void SetNotificationStatus(string message) { Feedback = message; HasSettingsError = false; Notify(); }
    private AsyncRelayCommand? _load;
    public AsyncRelayCommand LoadDetailsCommand => _load ??= new(async _ =>
    {
        await ReloadTariffsAsync();
        if (yesterday is not null) YesterdayDetails = UsageReportFormatter.Details(await yesterday());
        Notify();
    }, e => { YesterdayDetails = $"读取失败：{e.Message}，已有数据保留。"; Notify(); });
    private AsyncRelayCommand? _saveTariff;
    public AsyncRelayCommand SaveTariffCommand => _saveTariff ??= new(async _ =>
    {
        HasTariffError = false;
        TariffFeedback = "正在保存电价…";
        Notify();
        if (addTariff is null) throw new InvalidOperationException("电价服务未连接。");
        if (EffectiveDate is null) throw new ArgumentException("请选择电价生效日期。");
        // A comma cannot silently turn into a grouping separator and multiply the price.
        if (!decimal.TryParse(PriceInput.Trim(), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out var price)) throw new ArgumentException("请输入有效电价，使用小数点，例如 0.25；不要输入货币符号或逗号。");
        var tariff = new ElectricityTariff("CNY", price);
        await addTariff(DateOnly.FromDateTime(EffectiveDate.Value), tariff);
        TariffFeedback = "已新增电价版本 · 已有历史规则保留";
        await ReloadTariffsAsync();
        if (priceChanged is not null) await priceChanged();
        Notify();
    }, e => { HasTariffError = true; TariffFeedback = e.Message; Notify(); });

    private async Task ReloadTariffsAsync()
    {
        if (readTariffs is null) return;
        var versions = await readTariffs();
        NeedsPriceSetup = !versions.Any(v => v.Tariff.CurrencyCode == "CNY" && v.EffectiveFrom <= DateOnly.FromDateTime(DateTime.Today));
        TariffHistory = versions.Count == 0 ? ["尚未配置电价，费用保持未知。"] : versions.OrderByDescending(v => v.EffectiveFrom)
            .Select(v => v.Tariff.CurrencyCode == "CNY"
                ? $"{v.EffectiveFrom:yyyy-MM-dd} 起    {v.Tariff.PricePerKilowattHour:0.######} 元/度"
                : $"{v.EffectiveFrom:yyyy-MM-dd} 起    旧计价记录已保留，未换算为人民币").ToArray();
    }
    private ICommand? _change;
    public ICommand ChangeCommand => _change ??= new AsyncRelayCommand(async parameter =>
    {
        Func<AppSettings, AppSettings> change = parameter?.ToString() switch
        {
            "autostart" => current => current with { AutoStartEnabled = !current.AutoStartEnabled },
            "administrator" => current => current with { RequestAdministratorOnLaunch = !current.RequestAdministratorOnLaunch },
            "tray" => current => current with { CloseToTray = !current.CloseToTray },
            "motion" => current => current with { MotionEnabled = !current.MotionEnabled },
            "startup-notice" => current => current with { StartNotificationEnabled = !current.StartNotificationEnabled },
            "yesterday-notice" => current => current with { YesterdayReportEnabled = !current.YesterdayReportEnabled },
            "60" => current => current with { SamplingIntervalSeconds = 60 },
            "5" => current => current with { SamplingIntervalSeconds = 5 },
            "10" => current => current with { SamplingIntervalSeconds = 10 },
            "30" => current => current with { SamplingIntervalSeconds = 30 },
            _ => throw new ArgumentException("无法识别的设置项。")
        };
        HasSettingsError = false;
        Feedback = "正在保存…";
        Notify();
        await update(change);
        Feedback = "设置已保存";
        Notify();
    }, exception => { HasSettingsError = true; Feedback = $"保存失败：{exception.Message}"; Notify(); });

    public void Notify() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
