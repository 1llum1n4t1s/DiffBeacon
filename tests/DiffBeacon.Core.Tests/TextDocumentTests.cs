using DiffBeacon.Core;
using DiffBeacon.Tests.Shared;

namespace DiffBeacon.Core.Tests;

public sealed class TextDocumentSaveTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("utf-8", "610D0AC3A90A")]
    [InlineData("utf-8-bom", "EFBBBF610D0AC3A90A")]
    [InlineData("utf-16-le", "FFFE61000D000A00E9000A00")]
    [InlineData("utf-16-be", "FEFF0061000D000A00E9000A")]
    [InlineData("windows-1252", "610D0AE90A")]
    public async Task UneditedBytesRoundTrip(string name, string hex)
    {
        using var directory = new TemporaryDirectory();
        var path = directory.Combine(name + ".txt");
        await File.WriteAllBytesAsync(path, Convert.FromHexString(hex), Token);
        var document = await TextDocument.LoadAsync(path, Token);

        await document.SaveAsync(path, document.Text, Token);

        Assert.Equal(hex, Convert.ToHexString(await File.ReadAllBytesAsync(path, Token)));
    }

    [Fact]
    public async Task EditedTextKeepsBomAndCrLf()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.Combine("a.txt");
        await File.WriteAllBytesAsync(path, Convert.FromHexString("EFBBBF610D0A"), Token);
        var document = await TextDocument.LoadAsync(path, Token);

        await document.SaveAsync(path, "b\r\n", Token);

        Assert.Equal("EFBBBF620D0A", Convert.ToHexString(await File.ReadAllBytesAsync(path, Token)));
    }

    [Fact]
    public async Task ReadOnlyTargetRejected()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.Combine("a.txt");
        await File.WriteAllTextAsync(path, "old", Token);
        File.SetAttributes(path, FileAttributes.ReadOnly);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => TextDocument.Create("").SaveAsync(path, "new", Token));
    }

    [Fact]
    public async Task UnencodableCharacterKeepsOriginalFile()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.Combine("a.txt");
        await File.WriteAllBytesAsync(path, [0xE9], Token);
        var document = await TextDocument.LoadAsync(path, Token);

        await Assert.ThrowsAnyAsync<ArgumentException>(() => document.SaveAsync(path, "あ", Token));

        Assert.Equal([0xE9], await File.ReadAllBytesAsync(path, Token));
    }

    [Fact]
    public async Task CancelledBeforePublishLeavesNoTemporaryFile()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.Combine("a.txt");
        await File.WriteAllTextAsync(path, "old", Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            TextDocument.Create("").SaveAsync(path, "new", new CancellationToken(true)));

        Assert.Equal(["a.txt"], Directory.GetFiles(directory.Root).Select(Path.GetFileName));
    }

    [Fact]
    public async Task HiddenAttributeKept()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows の属性");
        using var directory = new TemporaryDirectory();
        var path = directory.Combine("a.txt");
        await File.WriteAllTextAsync(path, "old", Token);
        File.SetAttributes(path, FileAttributes.Hidden);

        await TextDocument.Create("").SaveAsync(path, "new", Token);

        Assert.NotEqual((FileAttributes)0, File.GetAttributes(path) & FileAttributes.Hidden);
    }

    [Fact]
    public async Task UnixModeKept()
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("Unix のアクセス権"); return; }
        using var directory = new TemporaryDirectory();
        var path = directory.Combine("a.sh");
        await File.WriteAllTextAsync(path, "old", Token);
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        File.SetUnixFileMode(path, mode);

        await TextDocument.Create("").SaveAsync(path, "new", Token);

        Assert.Equal(mode, File.GetUnixFileMode(path));
    }
}

public sealed class TextDocumentLoadTests
{
    [Fact]
    public async Task OverSizeLimit()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.Combine("a.txt");
        await File.WriteAllTextAsync(path, "12345", TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            TextDocument.LoadAsync(path, new TextLoadOptions { MaxFileSize = 4 }, TestContext.Current.CancellationToken));
    }
}
