using System.Diagnostics;
using DiffBeacon.Core;
using DiffBeacon.Tests.Shared;

namespace DiffBeacon.Core.Tests;

public sealed class DirectoryComparerCompareTests : IDisposable
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private readonly TemporaryDirectory directory = new();

    public void Dispose() => directory.Dispose();

    private void Write(string side, string name, string text)
    {
        Directory.CreateDirectory(directory.Combine(side));
        File.WriteAllText(directory.Combine(side, name), text);
    }

    private Task<DirectoryComparisonResult> Compare(DirectoryComparisonOptions? options = null) =>
        DirectoryComparer.CompareAsync(directory.Combine("left"), directory.Combine("right"), options, Token);

    [Fact]
    public async Task Statuses()
    {
        Write("left", "diff.txt", "1");
        Write("right", "diff.txt", "2");
        Write("left", "left.txt", "x");
        Write("right", "right.txt", "x");
        Write("left", "same.txt", "x");
        Write("right", "same.txt", "x");

        var result = await Compare();

        Assert.Equal(
            [("diff.txt", DirectoryDifferenceKind.Modified), ("left.txt", DirectoryDifferenceKind.LeftOnly),
                ("right.txt", DirectoryDifferenceKind.RightOnly), ("same.txt", DirectoryDifferenceKind.Equal)],
            result.AllEntries.Select(entry => (entry.RelativePath, entry.Status)).OrderBy(entry => entry.RelativePath, StringComparer.Ordinal));
    }

    [Fact]
    public async Task SymbolicLinkNotFollowed()
    {
        Write("outside", "secret.txt", "x");
        Write("left", "a.txt", "x");
        Write("right", "a.txt", "x");
        var link = directory.Combine("left", "link");
        if (OperatingSystem.IsWindows())
        {
            // シンボリックリンクは権限が要るので、権限の要らないジャンクションを使う。
            using var process = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, directory.Combine("outside")])
                { CreateNoWindow = true, RedirectStandardOutput = true })!;
            await process.WaitForExitAsync(Token);
            Assert.Equal(0, process.ExitCode);
        }
        else Directory.CreateSymbolicLink(link, directory.Combine("outside"));

        var result = await Compare();

        Assert.Equal(["a.txt", "link"], result.AllEntries.Select(entry => entry.RelativePath).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task TooManyEntries()
    {
        Write("left", "a.txt", "x");
        Write("left", "b.txt", "x");
        Write("right", "a.txt", "x");

        await Assert.ThrowsAsync<InvalidDataException>(() => Compare(new DirectoryComparisonOptions { MaximumEntries = 1 }));
    }

    [Fact]
    public async Task Cancelled()
    {
        Write("left", "a.txt", "x");
        Write("right", "a.txt", "x");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DirectoryComparer.CompareAsync(
            directory.Combine("left"), directory.Combine("right"), cancellationToken: new CancellationToken(true)));
    }

    [Theory]
    [InlineData("../a.txt")]
    [InlineData("..\\a.txt")]
    [InlineData("/a.txt")]
    public async Task CopyPlanRejectsPathOutsideRoot(string selected)
    {
        Write("left", "a.txt", "x");
        Write("right", "a.txt", "y");
        var result = await Compare();

        Assert.Throws<ArgumentException>(() => DirectoryCopyPlanner.Create(result, [selected],
            DirectoryCopyDirection.LeftToRight, DirectoryCopyMode.All, Token));
    }

    [Fact]
    public async Task CopyPlanDifferencesOnly()
    {
        Write("left", "diff.txt", "1");
        Write("right", "diff.txt", "2");
        Write("left", "same.txt", "x");
        Write("right", "same.txt", "x");
        var result = await Compare();

        var plan = DirectoryCopyPlanner.Create(result, ["diff.txt", "same.txt"],
            DirectoryCopyDirection.LeftToRight, DirectoryCopyMode.DifferencesOnly, Token);

        Assert.Equal(["diff.txt"], plan.Candidates.Select(candidate => candidate.RelativePath));
    }
}
