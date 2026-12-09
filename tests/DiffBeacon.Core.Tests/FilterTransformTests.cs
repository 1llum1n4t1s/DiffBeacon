// 短いメモリ内の呼び出しなので、テストの取り消しトークンは渡さない。
#pragma warning disable xUnit1051
using DiffBeacon.Core;

namespace DiffBeacon.Core.Tests;

public sealed class FileFilterTests
{
    [Theory]
    [InlineData("def: include\nf: \\.log$\n", "sub/a.log", false, 1, false)]
    [InlineData("def: include\nf: \\.log$\nf!: keep\\.log$\n", "keep.log", false, 1, true)]
    [InlineData("def: include\nd: obj$\n", "src/obj", true, 0, false)]
    [InlineData("def: include\nfe: Size > 100\n", "big.bin", false, 200, false)]
    public void Matches(string filter, string path, bool isDirectory, long size, bool included) =>
        Assert.Equal(included, FileFilter.Parse(filter).Matches(path, isDirectory, size, DateTime.UnixEpoch));
}

public sealed class LineTransformTests
{
    private const string FirstThree = "Substr(Line, 0, 3)";

    private static ComparisonOptions Options(TablePaneMask panes) =>
        new() { LineTransformRules = [new LineTransformRule(FirstThree, panes)] };

    [Fact]
    public void ComparesTransformedKeys() =>
        Assert.False(TextDiffer.Compare("abc1\n", "abc2\n", Options(TablePaneMask.All)).HasDifferences);

    [Fact]
    public void KeepsOriginalText() =>
        Assert.Equal("abc1", TextDiffer.Compare("abc1\n", "abc2\n", Options(TablePaneMask.All)).Rows.Single().LeftText);

    [Fact]
    public void AppliesOnlyToSelectedPane() =>
        Assert.True(TextDiffer.Compare("abc1\n", "abc2\n", Options(TablePaneMask.Right)).HasDifferences);

    [Fact]
    public void WorkBudgetExceeded() =>
        Assert.Throws<InvalidOperationException>(() => LineTransformPlan
            .Compile([new LineTransformRule(FirstThree, TablePaneMask.All)], new LineTransformBudget(maximumWork: 20))
            .Transform(["ABCDEFGHIJKLMNOPQRSTUVWXYZ"], TablePaneMask.Left, false));
}
