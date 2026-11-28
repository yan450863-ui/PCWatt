using System.IO;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using PCWatt.Infrastructure.Persistence;
using Forms = System.Windows.Forms;

namespace PCWatt.App.Services;

internal sealed class DataManagementActions(LocalDataBackupService backups, Func<Task> flush, Func<Task> restart)
{
    public async Task<string?> BackupAsync()
    {
        var dialog = new SaveFileDialog { Title = "备份 PC Watt 数据", Filter = "PC Watt 备份|*.pcwatt",
            FileName = $"PCWatt-备份-{DateTime.Now:yyyyMMdd-HHmm}.pcwatt", DefaultExt = ".pcwatt" };
        if (!SelectFile(dialog, Application.Current.MainWindow)) return null;
        await flush();
        await backups.CreateAsync(dialog.FileName);
        return "已备份到：" + dialog.FileName;
    }
    public async Task<string?> RestoreAsync()
    {
        var dialog = new OpenFileDialog { Title = "选择 PC Watt 备份", Filter = "PC Watt 备份|*.pcwatt", CheckFileExists = true };
        var owner = Application.Current.MainWindow;
        if (!SelectFile(dialog, owner)) return null;
        var (page, replace) = CreateRestoreConfirmation(Path.GetFileName(dialog.FileName));
        var response = owner is null ? Forms.TaskDialog.ShowDialog(page)
            : Forms.TaskDialog.ShowDialog(new WindowInteropHelper(owner).Handle, page, Forms.TaskDialogStartupLocation.CenterOwner);
        if (response != replace) return null;
        await backups.StageRestoreAsync(dialog.FileName);
        try { await restart(); }
        catch (Exception exception)
        { return "备份已验证。自动重启未完成，请从托盘退出后重新打开，届时恢复数据。" + exception.Message; }
        return "恢复已准备；重新打开 PC Watt 后生效。";
    }

    private static bool SelectFile(FileDialog dialog, Window? owner) =>
        (owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == true;

    internal static (Forms.TaskDialogPage Page, Forms.TaskDialogButton Replace) CreateRestoreConfirmation(string fileName)
    {
        var replace = new Forms.TaskDialogButton("替换并重启");
        var cancel = Forms.TaskDialogButton.Cancel;
        var page = new Forms.TaskDialogPage
        {
            Caption = "PCWatt 数据恢复",
            Heading = "从备份恢复数据？",
            Text = $"备份文件：{fileName}\n\n当前记录、电价和设置将被替换。PCWatt 会先备份当前数据，再重新启动。",
            Icon = Forms.TaskDialogIcon.Warning,
            AllowCancel = true,
            Buttons = { cancel, replace },
            DefaultButton = cancel
        };
        return (page, replace);
    }
}
