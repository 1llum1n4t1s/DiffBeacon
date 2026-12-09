// 短いメモリ内の呼び出しなので、テストの取り消しトークンは渡さない。
#pragma warning disable xUnit1051
using DiffBeacon.Core;

namespace DiffBeacon.Core.Tests;

public sealed class StructuredComparerTableTests
{
    [Fact]
    public void QuotedNewLineStaysInCell() =>
        Assert.Equal([["a", "b\nc"], ["d", "e"]],
            StructuredComparer.ParseTable("a,\"b\nc\"\nd,e\n").Rows.Select(row => row.Cells.Select(cell => cell.Value).ToArray()));

    [Fact]
    public void UnterminatedQuote() =>
        Assert.Throws<FormatException>(() => StructuredComparer.ParseTable("a,\"b\n"));

    [Fact]
    public void ReplaceCellQuotesAndKeepsCrLf()
    {
        const string text = "a,b\r\nc,d\r\n";

        var edit = StructuredComparer.ReplaceCell(StructuredComparer.ParseTable(text), 2, 2, "x,y");

        Assert.Equal("a,b\r\nc,\"x,y\"\r\n", text.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Replacement));
    }

    [Fact]
    public void ChangedCell()
    {
        var difference = StructuredComparer.CompareDelimited("a,b\n1,2\n", "a,b\n1,3\n", ',').Differences.Single();

        Assert.Equal((2, 2, "2", "3"), (difference.Row, difference.Column, difference.LeftValue, difference.RightValue));
    }
}

public sealed class StructuredComparerJsonTests
{
    [Theory]
    [InlineData("{\"a\":1,\"b\":100}", "{\"b\":1e2,\"a\":1.0}", false)]
    [InlineData("[1,2]", "[2,1]", true)]
    public void CompareJson(string left, string right, bool different) =>
        Assert.Equal(different, StructuredComparer.CompareJson(left, right).HasDifferences);
}

public sealed class UnifiedPatchTests
{
    [Fact]
    public void Create() =>
        Assert.Equal("--- a/file\n+++ b/file\n@@ -1,3 +1,3 @@\n a\n-b\n+B\n c\n", UnifiedPatch.Create("a\nb\nc\n", "a\nB\nc\n"));

    [Theory]
    [InlineData("a\r\nb\r\n", "a\r\nB\r\n")]
    [InlineData("a\nb", "a\nB")]
    [InlineData("a\n", "a")]
    public void ApplyRestoresRightText(string left, string right) =>
        Assert.Equal(right, UnifiedPatch.Apply(left, UnifiedPatch.Create(left, right)));

    [Fact]
    public void ContextMismatchKeepsText()
    {
        var result = UnifiedPatch.TryApply("x\ny\nz\n", UnifiedPatch.Create("a\nb\nc\n", "a\nB\nc\n"));

        Assert.Equal((false, "x\ny\nz\n"), (result.Success, result.Text));
    }
}
