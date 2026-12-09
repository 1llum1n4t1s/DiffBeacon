using System.Text.Json;
using DiffBeacon.Providers;
using DiffBeacon.Tests.Shared;

namespace DiffBeacon.Providers.Tests;

public sealed class ArchiveSourceTests
{
    private static JsonElement Case(string name) => Archives.Json("Archives", "Sources", "manifest.json")
        .GetProperty("cases").EnumerateArray().Single(item => item.GetProperty("name").GetString() == name);

    private static ArchiveSource Source(string name)
    {
        var item = Case(name);
        return new(TestFiles.Fixture("Archives", "Sources", item.GetProperty("file").GetString()!),
            [.. item.GetProperty("chain").EnumerateArray().Select(entry => entry.GetString()!)]);
    }

    private static Item[] Expected(string name) =>
        [.. Case(name).GetProperty("entries").EnumerateArray().Select(entry => new Item(
            entry.GetProperty("path").GetString()!, entry.GetProperty("directory").GetBoolean(),
            entry.GetProperty("size").GetInt64(), entry.GetProperty("sha256").GetString()!))];

    private static ArchiveSource LateBadSibling() =>
        new(TestFiles.Fixture("Archives", "Sources", "late-bad-sibling.zip"), ["inner.zip"]);

    [Theory]
    [InlineData("nested")]
    [InlineData("wrapped-inner")]
    [InlineData("depth-eight")]
    public void ANestedSourceListsTheInnerContent(string name)
    {
        var result = new ManagedArchive().ResolveManifest(Source(name), cancellationToken: Archives.Token);

        Assert.Equal(Expected(name), Archives.Items(result.Manifest));
    }

    [Fact]
    public void RepackingANestedSourceWritesTheInnerContent()
    {
        using var directory = new TemporaryDirectory();
        var destination = directory.Combine("inner.zip");

        new ManagedArchive().RepackSource(Source("nested"), destination, cancellationToken: Archives.Token);

        Assert.Equal(Expected("nested"),
            Archives.Items(new ManagedArchive().ReadManifest(destination, cancellationToken: Archives.Token)));
    }

    [Fact]
    public void ExtractingANestedSourceWritesTheInnerFiles()
    {
        using var directory = new TemporaryDirectory();
        var destination = directory.Combine("extracted");

        new ManagedArchive().ExtractAllSource(Source("nested"), destination, cancellationToken: Archives.Token);

        Assert.Equal(Expected("nested").Where(item => !item.IsDirectory), Archives.Files(destination));
    }

    [Fact]
    public void ABrokenOuterSiblingKeepsTheExistingRepackOutput()
    {
        using var directory = new TemporaryDirectory();
        var destination = directory.Combine("existing.zip");
        File.WriteAllText(destination, "keep");

        Record.Exception(() => new ManagedArchive().RepackSource(LateBadSibling(), destination,
            cancellationToken: Archives.Token));

        Assert.Equal("keep", File.ReadAllText(destination));
    }

    [Fact]
    public void ABrokenOuterSiblingPublishesNoExtraction()
    {
        using var directory = new TemporaryDirectory();

        Record.Exception(() => new ManagedArchive().ExtractAllSource(LateBadSibling(), directory.Combine("extracted"),
            cancellationToken: Archives.Token));

        Assert.Empty(Directory.EnumerateFileSystemEntries(directory.Root));
    }

    [Fact]
    public void AChangedRootHashIsRejected()
    {
        var source = new ArchiveSource(TestFiles.Fixture("Archives", "Sources", "nested.zip"), ["inner.zip"],
            new string('0', 64));

        var error = Assert.Throws<InvalidDataException>(() =>
            new ManagedArchive().ResolveManifest(source, cancellationToken: Archives.Token));

        Assert.Equal("親比較後にアーカイブ入力が変更されました。再比較してください。", error.Message);
    }

    [Fact]
    public void ANinthLevelIsRejected()
    {
        var source = new ArchiveSource(TestFiles.Fixture("Archives", "Sources", "depth-9.zip"),
            [.. Enumerable.Repeat("inner.zip", 9)]);

        var error = Assert.Throws<InvalidDataException>(() =>
            new ManagedArchive().ResolveManifest(source, cancellationToken: Archives.Token));

        Assert.Equal("格納階層とwrapperの共有深度上限を超えました。", error.Message);
    }
}
