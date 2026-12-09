using System.Runtime.InteropServices;
using Avalonia;
using Velopack;

namespace DiffBeacon.App;

public static partial class Program
{
    private const uint AttachParentProcess = 0xFFFFFFFF;

    public static string[] Arguments { get; private set; } = [];

    [LibraryImport("kernel32.dll", EntryPoint = "AttachConsole", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(uint processId);

    [STAThread]
    public static int Main(string[] args)
    {
        // Windows の実行ファイルは GUI サブシステムなので、CLI の出力を親のコンソールへつなぐ。
        // リダイレクト・パイプ済みの標準ハンドルはそのまま使われ、親にコンソールが無ければ何もしない。
        if (OperatingSystem.IsWindows() && args.Length > 0 && args[0].StartsWith("--", StringComparison.Ordinal))
            _ = AttachConsole(AttachParentProcess);
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        if (Console.IsInputRedirected) Console.InputEncoding = new System.Text.UTF8Encoding(false, true);
        Arguments = args;
        // Velopack のインストーラーが --veloapp-* で呼ぶ。更新の適用はメニューからだけなので起動時の自動適用はしない。
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        if (args.Length is 1 or 2 && args[0] == "--register-shell")
        {
            ShellIntegration.RegisterCurrentUser(args.Length == 2 ? args[1] : Environment.ProcessPath ?? throw new InvalidOperationException("実行ファイルのパスを取得できません。"));
            return 0;
        }
        if (args.Length > 0 && args[0].StartsWith("--", StringComparison.Ordinal))
            return CommandLine.RunAsync(args).GetAwaiter().GetResult();
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<BeaconApplication>()
        .UsePlatformDetect().WithInterFont().LogToTrace();
}
