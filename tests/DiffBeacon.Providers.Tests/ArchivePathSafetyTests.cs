using System.IO.Compression;
using DiffBeacon.Providers;
using DiffBeacon.Tests.Shared;

namespace DiffBeacon.Providers.Tests;

public sealed class ArchivePathSafetyTests
{
    /// <summary>製品の書き込み側は不正な名前を拒否するため、BCL で ZIP を作る。</summary>
    private static string Zip(TemporaryDirectory directory, string entryName, int externalAttributes = 0)
    {
        var path = directory.Combine("input.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var entry = zip.CreateEntry(entryName);
        entry.ExternalAttributes = externalAttributes;
        using var stream = entry.Open();
        stream.Write("payload"u8);
        return path;
    }

    [Theory]
    [InlineData("../escape.txt")]
    [InlineData("..\\escape.txt")]
    [InlineData("/escape.txt")]
    public void ExtractingAnUnsafeEntryNameIsRejected(string entryName)
    {
        using var directory = new TemporaryDirectory();
        var source = Zip(directory, entryName);

        Assert.Throws<InvalidDataException>(() =>
            new ManagedArchive().ExtractAll(source, directory.Combine("extracted"), cancellationToken: Archives.Token));
    }

    [Fact]
    public void ARejectedExtractionLeavesOnlyTheSource()
    {
        using var directory = new TemporaryDirectory();
        var source = Zip(directory, "../escape.txt");

        Record.Exception(() => new ManagedArchive().ExtractAll(source, directory.Combine("extracted"),
            cancellationToken: Archives.Token));

        Assert.Equal([source], Directory.EnumerateFileSystemEntries(directory.Root));
    }

    [Fact]
    public void AUnixSymbolicLinkEntryIsRejected()
    {
        using var directory = new TemporaryDirectory();
        var source = Zip(directory, "link", unchecked((int)(0xA1FFu << 16)));

        var error = Assert.Throws<InvalidDataException>(() =>
            new ManagedArchive().ReadManifest(source, cancellationToken: Archives.Token));

        Assert.Equal("リンク・分割エントリは読み取れません。", error.Message);
    }

    [Fact]
    public void WritingAParentRelativeNameIsRejected()
    {
        using var directory = new TemporaryDirectory();

        Assert.Throws<InvalidDataException>(() => new ManagedArchive().WriteArchive(directory.Combine("out.zip"),
            [Archives.Entry("../escape.txt", "x")], Archives.Token));
    }

    [Fact]
    public void AnOutputBehindADirectoryLinkIsRejected()
    {
        using var directory = new TemporaryDirectory();
        var target = Directory.CreateDirectory(directory.Combine("target")).FullName;
        var link = directory.Combine("link");
        try { Directory.CreateSymbolicLink(link, target); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("この環境にはシンボリックリンクを作る権限がありません: " + error.Message);
        }

        var rejected = Assert.Throws<IOException>(() => new ManagedArchive().WriteArchive(
            Path.Combine(link, "out.zip"), [Archives.Entry("a.txt", "x")], Archives.Token));

        Assert.Equal("アーカイブのパスにはリンクを使用できません。", rejected.Message);
    }
}
