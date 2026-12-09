using Avalonia;

namespace DiffBeacon.App;

public static class Program
{
    public static string[] Arguments { get; private set; } = [];

    [STAThread]
    public static int Main(string[] args)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        if (Console.IsInputRedirected) Console.InputEncoding = new System.Text.UTF8Encoding(false, true);
        Arguments = args;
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
