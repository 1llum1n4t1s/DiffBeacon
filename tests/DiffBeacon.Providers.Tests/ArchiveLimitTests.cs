using DiffBeacon.Providers;
using DiffBeacon.Tests.Shared;

namespace DiffBeacon.Providers.Tests;

public sealed class ArchiveLimitTests
{
    private static string Zip(TemporaryDirectory directory)
    {
        var path = directory.Combine("input.zip");
        new ManagedArchive().WriteArchive(path,
            [Archives.Entry("a.txt", "0123456789"), Archives.Entry("b.txt", "0123456789")], Archives.Token);
        return path;
    }

    private static string Rejection(ManagedArchiveLimits limits)
    {
        using var directory = new TemporaryDirectory();
        var path = Zip(directory);
        return Assert.Throws<InvalidDataException>(() =>
            new ManagedArchive(limits).ReadManifest(path, cancellationToken: Archives.Token)).Message;
    }

    [Fact]
    public void TooManyEntries() =>
        Assert.Equal("エントリ数の上限を超えました。", Rejection(new(MaximumEntries: 1)));

    [Fact]
    public void AnOversizedEntry() =>
        Assert.Equal("アーカイブ内容のサイズ上限超過、または不正なサイズです。", Rejection(new(MaximumEntryBytes: 9)));

    [Fact]
    public void AnOversizedExtractionPublishesNothing()
    {
        using var directory = new TemporaryDirectory();
        var path = Zip(directory);
        var archive = new ManagedArchive(new(MaximumOutputBytes: 19));

        Record.Exception(() => archive.ExtractAllSource(new ArchiveSource(path), directory.Combine("extracted"),
            cancellationToken: Archives.Token));

        Assert.Equal([path], Directory.EnumerateFileSystemEntries(directory.Root));
    }

    [Fact]
    public void AnOversizedWriteKeepsTheExistingOutput()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.Combine("existing.zip");
        File.WriteAllText(path, "keep");

        Record.Exception(() => new ManagedArchive(new(MaximumEntryBytes: 1)).WriteArchive(path,
            [Archives.Entry("a.txt", "too large")], Archives.Token));

        Assert.Equal("keep", File.ReadAllText(path));
    }

    [Fact]
    public void ACancelledReadStops()
    {
        using var directory = new TemporaryDirectory();
        var path = Zip(directory);

        Assert.Throws<OperationCanceledException>(() =>
            new ManagedArchive().ReadManifest(path, cancellationToken: new CancellationToken(canceled: true)));
    }

    [Fact]
    public void CancellingMidWriteKeepsOnlyTheExistingOutput()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.Combine("existing.zip");
        File.WriteAllText(path, "keep");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Archives.Token);
        IEnumerable<ManagedArchiveWriteEntry> Entries()
        {
            yield return Archives.Entry("a.txt", "first");
            cancellation.Cancel();
            yield return Archives.Entry("b.txt", "second");
        }

        Record.Exception(() => new ManagedArchive().WriteArchive(path, Entries(), cancellation.Token));

        Assert.Equal([(path, "keep")],
            Directory.EnumerateFileSystemEntries(directory.Root).Select(file => (file, File.ReadAllText(file))));
    }
}
