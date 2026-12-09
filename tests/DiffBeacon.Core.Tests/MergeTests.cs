// 短いメモリ内の呼び出しなので、テストの取り消しトークンは渡さない。
#pragma warning disable xUnit1051
using DiffBeacon.Core;

namespace DiffBeacon.Core.Tests;

public sealed class ThreeWayMergerMergeTests
{
    [Fact]
    public void IndependentChanges() =>
        Assert.Equal("A\nb\nC\n", ThreeWayMerger.Merge("a\nb\nc\n", "A\nb\nc\n", "a\nb\nC\n").Text);

    [Fact]
    public void SameChangeOnBothSides() =>
        Assert.Equal("a\nX\n", ThreeWayMerger.Merge("a\nb\n", "a\nX\n", "a\nX\n").Text);

    [Fact]
    public void CrLfKept() =>
        Assert.Equal("A\r\nb\r\nC\r\n", ThreeWayMerger.Merge("a\r\nb\r\nc\r\n", "A\r\nb\r\nc\r\n", "a\r\nb\r\nC\r\n").Text);

    [Fact]
    public void Conflict()
    {
        var conflict = ThreeWayMerger.Merge("a\nb\nc\n", "a\nL\nc\n", "a\nR\nc\n").Conflicts.Single();

        Assert.Equal((2, 1, "b\n", "L\n", "R\n"),
            (conflict.BaseStartLine, conflict.BaseLineCount, conflict.BaseText, conflict.LeftText, conflict.RightText));
    }
}

public sealed class TextMergerCopyTests
{
    [Fact]
    public void OneBlockLeftToRight()
    {
        var diff = TextDiffer.Compare("A\nb\nC\n", "a\nb\nc\n");

        Assert.Equal("A\nb\nc\n", TextMerger.CopyLeftToRight(diff, diff.Blocks[0]));
    }

    [Fact]
    public void AllRightToLeftRemovesExtraLine() =>
        Assert.Equal("a\n", TextMerger.CopyAllRightToLeft(TextDiffer.Compare("a\nb\n", "a\n")));
}

public sealed class MergeSessionChooseTests
{
    private static MergeSession Session() => MergeSession.CreateTwoWay("a\nL\n", "a\nR\n");

    private static int ConflictId(MergeSession session) =>
        session.Sections.Single(range => range.Section.State == MergeSectionState.Conflict).Section.Id;

    [Fact]
    public void Right()
    {
        var session = Session();

        session.Choose(ConflictId(session), MergeSource.Right);

        Assert.Equal("a\nR\n", session.Text);
    }

    [Fact]
    public void ManualEditResolvesConflict()
    {
        var session = Session();

        session.UpdateText("a\nZ\n");

        Assert.Equal(("a\nZ\n", 0), (session.Text, session.UnresolvedCount));
    }
}

public sealed class ConflictFileParserTryParseTests
{
    [Fact]
    public void MineAndTheirs()
    {
        ConflictFileParser.TryParse("a\n<<<<<<< mine\nL\n=======\nR\n>>>>>>> theirs\nz\n", out var sides);

        Assert.Equal(("a\nL\nz\n", "a\nR\nz\n"), (sides.Mine, sides.Theirs));
    }
}
