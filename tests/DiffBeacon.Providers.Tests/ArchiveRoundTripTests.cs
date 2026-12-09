using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DiffBeacon.Providers;
using DiffBeacon.Tests.Shared;
using Xunit.Sdk;
using Xunit.v3;

// SharpCompress の辞書上限はプロセス全体の値で、読み取りごとに狭めて戻すため直列にする。
[assembly: Parallelization(Mode = ParallelMode.None)]

namespace DiffBeacon.Providers.Tests;

internal sealed record Item(string Path, bool IsDirectory, long Size, string Sha256);

internal static class Archives
{
    public static CancellationToken Token => TestContext.Current.CancellationToken;

    public static Item FileItem(string path, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return new(path, false, bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    public static ManagedArchiveWriteEntry Entry(string path, string text) => new(path, Encoding.UTF8.GetBytes(text));

    public static Item[] Items(ManagedArchiveManifest manifest) =>
        [.. manifest.Entries.Select(entry => new Item(entry.Path, entry.IsDirectory, entry.Size, entry.Sha256))];

    /// <summary>展開先のファイルを、相対パス順の一覧にする。</summary>
    public static Item[] Files(string root) =>
        [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(file =>
            {
                var bytes = File.ReadAllBytes(file);
                return new Item(Path.GetRelativePath(root, file).Replace('\\', '/'), false, bytes.Length,
                    Convert.ToHexString(SHA256.HashData(bytes)));
            })
            .OrderBy(item => item.Path, StringComparer.Ordinal)];

    public static JsonElement Json(params string[] fixture)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(TestFiles.Fixture(fixture)));
        return document.RootElement.Clone();
    }
}

public sealed class ArchiveRoundTripTests
{
    private static readonly Item[] Written =
    [
        Archives.FileItem("a.txt", "alpha\r\n"),
        new("empty", true, 0, ""),
        Archives.FileItem("sub/日本語.txt", "内容"),
    ];

    private static string Write(TemporaryDirectory directory, string name)
    {
        var path = directory.Combine(name);
        new ManagedArchive().WriteArchive(path,
            [Archives.Entry("a.txt", "alpha\r\n"), new("empty", null), Archives.Entry("sub/日本語.txt", "内容")],
            Archives.Token);
        return path;
    }

    [Theory]
    [InlineData("out.zip")]
    [InlineData("out.7z")]
    [InlineData("out.tar")]
    [InlineData("out.tar.gz")]
    [InlineData("out.tar.bz2")]
    [InlineData("out.tar.Z")]
    public void AWrittenArchiveListsTheSameContent(string name)
    {
        using var directory = new TemporaryDirectory();
        var path = Write(directory, name);

        var manifest = new ManagedArchive().ReadManifest(path, cancellationToken: Archives.Token);

        Assert.Equal(Written, Archives.Items(manifest));
    }

    [Theory]
    [InlineData("data.txt.gz")]
    [InlineData("data.txt.bz2")]
    [InlineData("data.txt.Z")]
    public void AWrittenSingleFileCompressionListsTheSameContent(string name)
    {
        using var directory = new TemporaryDirectory();
        var path = directory.Combine(name);
        new ManagedArchive().WriteArchive(path, [Archives.Entry("data.txt", "alpha\r\n")], Archives.Token);

        var manifest = new ManagedArchive().ReadManifest(path, cancellationToken: Archives.Token);

        Assert.Equal([Archives.FileItem("data.txt", "alpha\r\n")], Archives.Items(manifest));
    }

    [Theory]
    [InlineData("7Zip.solid.7z")]
    [InlineData("Rar5.solid.rar")]
    public void ASolidFixtureListsTheOfficialContent(string name)
    {
        var expected = Archives.Json("Archives", "manifest.json").GetProperty("expectedEntries").EnumerateArray()
            .Select(entry => new Item(entry.GetProperty("path").GetString()!, false,
                entry.GetProperty("size").GetInt64(), entry.GetProperty("sha256").GetString()!))
            .OrderBy(item => item.Path, StringComparer.Ordinal);

        var manifest = new ManagedArchive().ReadManifest(TestFiles.Fixture("Archives", name),
            cancellationToken: Archives.Token);

        Assert.Equal(expected, Archives.Items(manifest).Where(item => !item.IsDirectory));
    }

    [Fact]
    public void ExtractingWritesTheStoredBytes()
    {
        using var directory = new TemporaryDirectory();
        var path = Write(directory, "out.zip");
        var destination = directory.Combine("extracted");

        new ManagedArchive().ExtractAll(path, destination, cancellationToken: Archives.Token);

        Assert.Equal(Written.Where(item => !item.IsDirectory), Archives.Files(destination));
    }

    [Fact]
    public void RepackingToAnotherFormatKeepsTheContent()
    {
        using var directory = new TemporaryDirectory();
        var source = Write(directory, "source.tar.gz");
        var destination = directory.Combine("repacked.7z");

        new ManagedArchive().Repack(source, destination, cancellationToken: Archives.Token);

        Assert.Equal(Written, Archives.Items(new ManagedArchive().ReadManifest(destination, cancellationToken: Archives.Token)));
    }

    [Fact]
    public void RepackingOntoTheSourceIsRejected()
    {
        using var directory = new TemporaryDirectory();
        var source = Write(directory, "source.zip");

        var error = Assert.Throws<IOException>(() =>
            new ManagedArchive().Repack(source, source, cancellationToken: Archives.Token));

        Assert.Equal("元アーカイブと出力先には別のパスが必要です。", error.Message);
    }
}
