using System.Reflection;

namespace DiffBeacon.Tests.Shared;

internal static class TestFiles
{
    private static readonly string TestsDirectory = typeof(TestFiles).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "DiffBeaconTestsDirectory").Value!;

    /// <summary>tests/Fixtures 配下の絶対パスを返す。</summary>
    public static string Fixture(params string[] parts) =>
        Path.GetFullPath(Path.Combine([TestsDirectory, "Fixtures", .. parts]));
}

/// <summary>テストごとの一時フォルダー。Dispose で中身ごと削除する。</summary>
internal sealed class TemporaryDirectory : IDisposable
{
    public TemporaryDirectory()
    {
        var path = Directory.CreateTempSubdirectory("diffbeacon-test-").FullName;
        // macOS の /var はリンクで、製品のリンク拒否に当たるため実体のパスを使う。
        if (OperatingSystem.IsMacOS() && path.StartsWith("/var/", StringComparison.Ordinal)) path = "/private" + path;
        Root = path;
    }

    public string Root { get; }

    public string Combine(params string[] parts) => Path.Combine([Root, .. parts]);

    public void Dispose()
    {
        // Windows は ReadOnly のファイルを削除できない。リンク先は変更しない。
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in new DirectoryInfo(Root).EnumerateFiles("*", options)) file.IsReadOnly = false;
        Directory.Delete(Root, recursive: true);
    }
}
