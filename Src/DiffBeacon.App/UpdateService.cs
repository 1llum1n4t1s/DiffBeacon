using Avalonia.Threading;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;
using VelopackUpdateDialog;

namespace DiffBeacon.App;

/// <summary>Velopack による手動の更新確認。Windows と macOS だけで動き、起動時の自動確認はしない。</summary>
internal static class UpdateService
{
    private const string UpdateBaseUrl = "https://diffbeacon.kagayoi.com";

    private static int _isChecking;

    public static bool IsSupported => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    public static async Task CheckAsync(MainWindow owner)
    {
        if (!IsSupported) return;
        if (Interlocked.CompareExchange(ref _isChecking, 1, 0) != 0) return;
        try
        {
            var currentLocator = VelopackLocator.Current;
            var process = new UnsavedChangesUpdateProcess(currentLocator.Process, owner.PrepareForUpdateAsync);
            var locator = VelopackLocator.CreateDefaultForPlatform(process, currentLocator.Log);
            // Windows のチャンネルはインストール済みパッケージの win / win-arm64 に任せる。
            var manager = new UpdateManager(new SimpleWebSource(UpdateBaseUrl),
                new UpdateOptions { ExplicitChannel = OperatingSystem.IsMacOS() ? "osx-arm64" : null }, locator);
            if (!manager.IsInstalled)
            {
                await Dialogs.MessageAsync(owner, "更新の確認", "インストーラーから入れた DiffBeacon でだけ更新を確認できます。");
                return;
            }
            await UpdateDialogWindow.ShowAsync(owner, manager, new UpdateDialogOptions { Strings = DialogStrings.Instance, AllowIgnoreVersion = false }, manualCheck: true);
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(owner, "更新の確認", $"更新を確認できませんでした。\n{ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _isChecking, 0);
        }
    }

    // 更新の適用は UI スレッド以外で走り、Exit は MainWindow の Closing を通らない。
    // updater の起動前に未保存の確認を済ませ、断られたら適用を中止する。
    private sealed class UnsavedChangesUpdateProcess(IProcessImpl process, Func<Task<bool>> prepare) : IProcessImpl
    {
        private bool _prepared;

        public string GetCurrentProcessPath() => process.GetCurrentProcessPath();

        public uint GetCurrentProcessId() => process.GetCurrentProcessId();

        public void StartProcess(string exePath, IEnumerable<string> args, string workDir, bool showWindow)
        {
            var arguments = args.ToArray();
            if (arguments.Contains("apply", StringComparer.Ordinal))
            {
                _prepared = false;
                if (Dispatcher.UIThread.CheckAccess())
                    throw new InvalidOperationException("更新の適用は UI スレッドから実行できません。");
                if (!Dispatcher.UIThread.InvokeAsync(prepare).GetAwaiter().GetResult())
                    throw new InvalidOperationException("未保存の変更が残っているため、更新の適用を中止しました。");
                process.StartProcess(exePath, arguments, workDir, showWindow);
                _prepared = true;
                return;
            }
            process.StartProcess(exePath, arguments, workDir, showWindow);
        }

        public void Exit(int exitCode)
        {
            if (!_prepared) throw new InvalidOperationException("確認前に更新のため終了することはできません。");
            process.Exit(exitCode);
        }
    }

    private sealed class DialogStrings : IUpdateDialogStrings
    {
        public static readonly DialogStrings Instance = new();
        public string Title => "DiffBeacon の更新";
        public string AvailableHeader => "新しいバージョンがあります";
        public string DownloadAndInstall => "更新して再起動";
        public string IgnoreThisVersion => "このバージョンを無視";
        public string UpToDateMessage => "DiffBeacon は最新です。";
        public string ErrorHeader => "更新を確認できませんでした";
        public string Close => "閉じる";
        public string CheckingMessage => "更新を確認しています…";
    }
}
