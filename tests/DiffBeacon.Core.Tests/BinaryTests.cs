// 短いメモリ内の呼び出しなので、テストの取り消しトークンは渡さない。
#pragma warning disable xUnit1051
using DiffBeacon.Core;
using DiffBeacon.Tests.Shared;

namespace DiffBeacon.Core.Tests;

public sealed class BinaryDifferCompareTests
{
    [Fact]
    public void ChangedAndAppendedBytes() =>
        Assert.Equal([new BinaryDifference(1, 1, 1), new BinaryDifference(4, 0, 1)],
            BinaryDiffer.Compare([1, 2, 3, 4], [1, 9, 3, 4, 5]).Differences);

    [Fact]
    public void RangeLimitIsApproximate() =>
        Assert.True(BinaryDiffer.Compare([1, 2, 3], [9, 2, 9], maxDifferenceRanges: 1).IsApproximate);
}

public sealed class BinaryByteReplacementTransformTests
{
    [Fact]
    public void Selection() =>
        Assert.Equal([1, 9, 4], BinaryByteReplacement.Transform([1, 2, 3, 4], [], [9], 0, 1, 2, BinaryReplacementMode.Selection).Bytes.ToArray());

    [Fact]
    public void ForwardReplacesEveryMatch() =>
        Assert.Equal([1, 7, 7, 1, 7, 7],
            BinaryByteReplacement.Transform([1, 2, 1, 2], [2], [7, 7], 0, 0, 0, BinaryReplacementMode.Forward).Bytes.ToArray());
}

public sealed class BinaryEditSessionTests
{
    [Fact]
    public void CopyAllFromShorterKeepsDestinationTail()
    {
        var session = new BinaryEditSession([1, 2], [9, 9, 9, 9]);

        session.CopyAll(0, 1);

        Assert.Equal([1, 2, 9, 9], session.Capture(1).CopyBytes());
    }

    [Fact]
    public void ReadOnlySideRejectsEdit()
    {
        var session = new BinaryEditSession([1], [2]);
        session.SetReadOnly(1, true);

        Assert.Throws<InvalidOperationException>(() => session.CopyAll(0, 1));
    }

    [Fact]
    public void OverSizeLimit() =>
        Assert.Throws<InvalidDataException>(() => new BinaryEditSession(new byte[16 * 1024 * 1024 + 1], []));
}

public sealed class BinaryFileStoreSaveCopyTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WritesCapturedBytes()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.Combine("a.bin");

        await BinaryFileStore.SaveCopyAsync(path, new BinaryEditSession([0, 255, 10], []).Capture(0), Token);

        Assert.Equal([0, 255, 10], await File.ReadAllBytesAsync(path, Token));
    }

    [Fact]
    public async Task ReadOnlyTargetRejected()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.Combine("a.bin");
        await File.WriteAllBytesAsync(path, [1], Token);
        File.SetAttributes(path, FileAttributes.ReadOnly);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            BinaryFileStore.SaveCopyAsync(path, new BinaryEditSession([2], []).Capture(0), Token));
    }
}
