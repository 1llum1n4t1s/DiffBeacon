// 短いメモリ内の呼び出しなので、テストの取り消しトークンは渡さない。
#pragma warning disable xUnit1051
using DiffBeacon.Core;

namespace DiffBeacon.Core.Tests;

public sealed class TextDifferCompareTests
{
    [Fact]
    public void ModifiedAndAddedRows()
    {
        var result = TextDiffer.Compare("a\nb\nc\n", "a\nB\nc\nd\n");

        Assert.Equal(
            [(DiffKind.Equal, "a", "a"), (DiffKind.Modified, "b", "B"), (DiffKind.Equal, "c", "c"), (DiffKind.Added, (string?)null, "d")],
            result.Rows.Select(row => (row.Kind, row.LeftText, row.RightText)));
    }

    [Fact]
    public void BlockRanges()
    {
        var result = TextDiffer.Compare("a\nb\nc\n", "a\nB\nc\nd\n");

        Assert.Equal([new DiffBlock(0, 1, 1, 1, 1, 1, 1), new DiffBlock(1, 3, 1, 3, 0, 3, 1)], result.Blocks);
    }

    [Fact]
    public void InlineSpanOfChangedCharacter()
    {
        var row = TextDiffer.Compare("value = 1;\n", "value = 2;\n").Rows.Single();

        Assert.Equal([new InlineSpan(8, 1)], row.RightSpans);
    }

    [Fact]
    public void IgnoreCase() =>
        Assert.False(TextDiffer.Compare("Abc\n", "aBC\n", new ComparisonOptions { IgnoreCase = true }).HasDifferences);

    [Fact]
    public void IgnoreWhitespaceChanges() =>
        Assert.False(TextDiffer.Compare("a  b\n", "a b\n", new ComparisonOptions { Whitespace = WhitespaceMode.IgnoreChanges }).HasDifferences);

    [Fact]
    public void IgnoreCStyleComment() =>
        Assert.False(TextDiffer.Compare("x = 1; // old\n", "x = 1; // new\n", new ComparisonOptions { CommentSyntax = CommentSyntax.CStyle }).HasDifferences);

    [Fact]
    public void SubstitutionRegex() =>
        Assert.False(TextDiffer.Compare("on 2024-01-01\n", "on 2025-02-02\n",
            new ComparisonOptions { SubstitutionRules = [new SubstitutionRule(@"\d{4}-\d{2}-\d{2}", "DATE")] }).HasDifferences);

    [Fact]
    public void LineEndingsCompared() =>
        Assert.True(TextDiffer.Compare("a\r\n", "a\n", new ComparisonOptions { CompareLineEndings = true }).HasDifferences);

    [Fact]
    public void SyncPointAlignsLines()
    {
        var result = TextDiffer.CompareWithSyncPoints("x\na\n", "a\nx\n", [new TextSyncPoint(2, 1)]);

        Assert.Equal(
            [(DiffKind.Deleted, "x", (string?)null), (DiffKind.Equal, "a", "a"), (DiffKind.Added, null, "x")],
            result.Rows.Select(row => (row.Kind, row.LeftText, row.RightText)));
    }

    [Fact]
    public void TooManySyncPoints() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => TextDiffer.CompareWithSyncPoints("a\n", "a\n",
            Enumerable.Repeat(new TextSyncPoint(1, 1), 257).ToArray()));

    [Fact]
    public void ComparisonBudgetExceeded() =>
        Assert.True(TextDiffer.Compare("a\nb\nc\nd\n", "d\nc\nb\na\n", new ComparisonOptions { MaxFallbackComparisons = 1 }).LineFallback);

    [Fact]
    public void Cancelled() =>
        Assert.ThrowsAny<OperationCanceledException>(() =>
            TextDiffer.Compare("a\n", "b\n", cancellationToken: new CancellationToken(true)));
}
