namespace PCWatt.App.ViewModels;

public sealed partial class SettingsViewModel
{
    public string DataFeedback { get; private set; } = "备份包含记录、电价和设置，仅保存到你选择的位置。";
    public bool IsDataBusy { get; private set; }
    public bool HasDataError { get; private set; }
    public void SetDataFeedback(string message)
    {
        DataFeedback = message;
        Notify();
    }
    private AsyncRelayCommand? _backupDataCommand, _restoreDataCommand;
    public AsyncRelayCommand BackupDataCommand => _backupDataCommand ??= new(_ => RunDataAsync(backupData));
    public AsyncRelayCommand RestoreDataCommand => _restoreDataCommand ??= new(_ => RunDataAsync(restoreData));
    private async Task RunDataAsync(Func<Task<string?>>? action)
    {
        if (IsDataBusy || action is null) return;
        IsDataBusy = true;
        HasDataError = false;
        SetDataFeedback("正在处理，请稍候…");
        try { DataFeedback = await action() ?? "已取消，原有记录保留。"; }
        catch (Exception exception) { HasDataError = true; DataFeedback = "未完成：" + exception.Message + " 原有记录保留。"; }
        finally { IsDataBusy = false; Notify(); }
    }
}
