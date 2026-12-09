using System.Diagnostics;
using System.Text;
using System.Text.Json;
using DiffBeacon.Tests.Shared;

namespace DiffBeacon.LaunchTests;

/// <summary>発行した実アプリ（環境変数 DIFFBEACON_APP）を別プロセスで動かす起動検査。</summary>
public sealed class LaunchTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private readonly TemporaryDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task VersionPrintsProductName() =>
        Assert.Contains("DiffBeacon", await RunAsync(0, "--version"));

    [Fact]
    public async Task CompareReportsDifference()
    {
        var output = await RunAsync(1, "--compare", Input("left.txt", "a\nb\n"), Input("right.txt", "a\nc\n"));
        Assert.True(Json(output).GetProperty("different").GetBoolean());
    }

    [Fact]
    public async Task FolderReportsDifference()
    {
        Input("left/item.txt", "left\n");
        Input("right/item.txt", "right side\n");
        Assert.Contains("item.txt", await RunAsync(1, "--folder", _temp.Combine("left"), _temp.Combine("right")));
    }

    [Fact]
    public async Task BinaryReportsFirstDifference()
    {
        var output = await RunAsync(1, "--binary", Input("left.bin", "0123"), Input("right.bin", "01x3"));
        Assert.Equal(2, Json(output).GetProperty("firstDifference").GetInt64());
    }

    [Fact]
    public async Task ArchiveListShowsEntries() =>
        Assert.Contains("leaf.txt", await RunAsync(0, "--archive-list", TestFiles.Fixture("Archives", "Sources", "leaf.zip")));

    [Fact]
    public async Task MergeWritesBothChanges()
    {
        var merged = _temp.Combine("merged.txt");
        await RunAsync(0, "--merge", Input("base.txt", "a\nb\nc\nd\ne\n"), Input("left.txt", "A\nb\nc\nd\ne\n"),
            Input("right.txt", "a\nb\nc\nd\nE\n"), merged);
        Assert.Equal("A\nb\nc\nd\nE\n", File.ReadAllText(merged));
    }

    [Fact]
    public async Task PatchRoundTripRestoresRightFile()
    {
        var left = Input("left.txt", "a\nb\nc\n");
        var right = Input("right.txt", "a\nB\nc\nd\n");
        var patch = _temp.Combine("change.patch");
        var applied = _temp.Combine("applied.txt");
        await RunAsync(0, "--patch-create", left, right, patch);
        await RunAsync(0, "--patch-apply", left, patch, applied);
        Assert.Equal(File.ReadAllBytes(right), File.ReadAllBytes(applied));
    }

    [Fact]
    public async Task ReportWritesHtml()
    {
        var report = _temp.Combine("report.html");
        await RunAsync(0, "--report", Input("left.txt", "a\n"), Input("right.txt", "b\n"), report);
        Assert.Contains("<html", File.ReadAllText(report), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ArchiveSourceRepackWritesArchive()
    {
        var repacked = _temp.Combine("repacked.zip");
        await RunAsync(0, "--archive-source-repack", Descriptor(), repacked);
        Assert.Contains("leaf.txt", await RunAsync(0, "--archive-list", repacked));
    }

    [Fact]
    public async Task ArchiveSourceExtractWritesFiles()
    {
        var extracted = _temp.Combine("extracted");
        await RunAsync(0, "--archive-source-extract", Descriptor(), extracted);
        Assert.Equal(35, new FileInfo(Path.Combine(extracted, "leaf.txt")).Length);
    }

    [Fact]
    public async Task WindowStartsWithTwoFiles()
    {
        var start = StartInfo([Input("left.txt", "a\n"), Input("right.txt", "b\n")]);
        Assert.SkipUnless(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "画面起動の検査は Windows と macOS だけです。");
        var token = TestContext.Current.CancellationToken;
        using var process = Process.Start(start)!;
        try
        {
            // 出力を読み捨てないとパイプが詰まる。
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            if (OperatingSystem.IsWindows())
            {
                var waiting = Stopwatch.StartNew();
                while (process.MainWindowHandle == IntPtr.Zero)
                {
                    Assert.False(process.HasExited, "メインウィンドウを表示する前に終了しました。");
                    Assert.True(waiting.Elapsed < Timeout, "メインウィンドウが表示されません。");
                    await Task.Delay(200, token);
                    process.Refresh();
                }
            }
            // 表示後の入力読込みで落ちないことも確かめる。
            await Task.Delay(TimeSpan.FromSeconds(5), token);
            Assert.False(process.HasExited, "起動直後に終了しました。");
        }
        finally
        {
            await KillAsync(process);
        }
    }

    private string Input(string relative, string content)
    {
        var path = _temp.Combine(relative.Split('/'));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string Descriptor() => Input("source.json", JsonSerializer.Serialize(new Dictionary<string, string>
    {
        ["rootPath"] = TestFiles.Fixture("Archives", "Sources", "leaf.zip"),
    }));

    private static JsonElement Json(string output)
    {
        using var document = JsonDocument.Parse(output);
        return document.RootElement.Clone();
    }

    private ProcessStartInfo StartInfo(string[] arguments)
    {
        var app = Environment.GetEnvironmentVariable("DIFFBEACON_APP");
        if (string.IsNullOrEmpty(app))
        {
            // CI で指定が抜けたまま全件 Skip で成功しないようにする。
            Assert.False(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true", "CI では DIFFBEACON_APP が必要です。");
            Assert.Skip("環境変数 DIFFBEACON_APP に検査する実行ファイルを指定してください。");
        }
        return new ProcessStartInfo(Path.GetFullPath(app), arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = _temp.Root,
        };
    }

    private async Task<string> RunAsync(int expectedExitCode, params string[] arguments)
    {
        var start = StartInfo(arguments);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(Timeout);
        using var process = Process.Start(start)!;
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            Assert.True(process.ExitCode == expectedExitCode,
                $"{arguments[0]}: 終了コード {process.ExitCode}（期待 {expectedExitCode}）\n{await error}\n{await output}");
            return await output;
        }
        finally
        {
            await KillAsync(process);
        }
    }

    private static async Task KillAsync(Process process)
    {
        if (process.HasExited) return;
        process.Kill(entireProcessTree: true);
        // テストの中止後でも終了を待つため、中止用とは別の token を使う。
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await process.WaitForExitAsync(limit.Token);
    }
}
