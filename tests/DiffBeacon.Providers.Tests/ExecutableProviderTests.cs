using DiffBeacon.Providers;
using DiffBeacon.Tests.Shared;

namespace DiffBeacon.Providers.Tests;

public sealed class ExecutableProviderTests
{
    private const string Response = """{"protocolVersion":1,"summary":"s","leftText":"l","rightText":"r"}""";

    /// <summary>OS のシェルを相手役にする。stdin を読み切らないと送信側のパイプが壊れる。</summary>
    private static ExecutableComparisonProvider Shell(TemporaryDirectory directory, string windows, string unix)
    {
        var isWindows = OperatingSystem.IsWindows();
        var script = directory.Combine(isWindows ? "provider.cmd" : "provider.sh");
        File.WriteAllText(script, isWindows ? windows : unix);
        return isWindows
            ? new("fake", Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["text"], ["/d", "/c", script])
            : new("fake", "/bin/sh", ["text"], [script]);
    }

    private static ExecutableComparisonProvider Replying(TemporaryDirectory directory, string response)
    {
        File.WriteAllText(directory.Combine("response.json"), response);
        return Shell(directory,
            "@findstr \"^\" >nul\r\n@type \"%~dp0response.json\"\r\n",
            "cat >/dev/null\ncat \"$(dirname \"$0\")/response.json\"\n");
    }

    private static ComparisonRequest Request(TemporaryDirectory directory, string format = "text") =>
        new(directory.Combine("left"), directory.Combine("right"), format);

    [Fact]
    public async Task TheSpecifiedExecutableAnswers()
    {
        using var directory = new TemporaryDirectory();
        var provider = Replying(directory, Response);

        var result = await provider.CompareAsync(Request(directory), Archives.Token);

        Assert.Equal(new ProviderResult("s", "l", "r"), result);
    }

    [Fact]
    public async Task AnUnsupportedFormatIsRejectedBeforeLaunch()
    {
        using var directory = new TemporaryDirectory();
        // 実在しない実行ファイルなので、起動を試みれば別の例外になる。
        var provider = new ExecutableComparisonProvider("fake", directory.Combine("missing.exe"), ["text"]);

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            provider.CompareAsync(Request(directory, "binary"), Archives.Token));
    }

    [Fact]
    public async Task ANonZeroExitIsAFailure()
    {
        using var directory = new TemporaryDirectory();
        var provider = Shell(directory, "@findstr \"^\" >nul\r\n@exit /b 3\r\n", "cat >/dev/null\nexit 3\n");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.CompareAsync(Request(directory), Archives.Token));
    }

    [Fact]
    public async Task CancellingStopsARunningExecutable()
    {
        using var directory = new TemporaryDirectory();
        var provider = Shell(directory, "@ping -n 30 127.0.0.1 >nul\r\n", "sleep 30\n");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Archives.Token);
        cancellation.CancelAfter(TimeSpan.FromMilliseconds(300));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            provider.CompareAsync(Request(directory), cancellation.Token));
    }
}
