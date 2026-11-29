using System.Buffers.Binary;
using System.Security.Cryptography;

namespace DiffBeacon.Core;

public sealed record BinaryDifference(long Offset, int LeftLength, int RightLength);
public sealed record BinaryDiffResult(long LeftLength, long RightLength, IReadOnlyList<BinaryDifference> Differences)
{
    public bool HasDifferences => Differences.Count != 0;
    public bool IsApproximate { get; init; }
}

public static class BinaryDiffer
{
    public static BinaryDiffResult Compare(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right,
        int maxDifferenceRanges = 65_536, CancellationToken cancellationToken = default)
    {
        if (maxDifferenceRanges < 1) throw new ArgumentOutOfRangeException(nameof(maxDifferenceRanges));
        var differences = new List<BinaryDifference>();
        var common = Math.Min(left.Length, right.Length);
        var index = 0;
        while (index < common)
        {
            if ((index & 0xffff) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (left[index] == right[index]) { index++; continue; }
            if (differences.Count == maxDifferenceRanges - 1)
            {
                differences.Add(new(index, left.Length - index, right.Length - index));
                return new(left.Length, right.Length, differences) { IsApproximate = true };
            }
            var start = index++;
            while (index < common && left[index] != right[index]) index++;
            differences.Add(new(start, index - start, index - start));
        }
        if (left.Length != right.Length) differences.Add(new(common, left.Length - common, right.Length - common));
        return new(left.Length, right.Length, differences);
    }

    public static bool IsProbablyBinary(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(new byte[] { 0xff, 0xfe }) || bytes.StartsWith(new byte[] { 0xfe, 0xff }) ||
            bytes.StartsWith(new byte[] { 0, 0, 0xfe, 0xff })) return false;
        var length = Math.Min(bytes.Length, 8192);
        var evenZeros = 0;
        var oddZeros = 0;
        var controls = 0;
        for (var i = 0; i < length; i++)
        {
            if (bytes[i] == 0) { if (i % 2 == 0) evenZeros++; else oddZeros++; }
            if (bytes[i] < 32 && bytes[i] is not (9 or 10 or 12 or 13)) controls++;
        }
        if (length >= 4 && bytes.Length % 2 == 0 &&
            ((oddZeros > length / 4 && evenZeros < length / 16) || (evenZeros > length / 4 && oddZeros < length / 16))) return false;
        return evenZeros + oddZeros > 0 || (length > 0 && controls > length / 10);
    }
}

public sealed record FileComparisonResult(string LeftPath, string RightPath, bool IsBinary,
    DiffResult? TextDiff, BinaryDiffResult? BinaryDiff, TextDocument? LeftDocument, TextDocument? RightDocument)
{
    public bool HasDifferences => TextDiff?.HasDifferences ?? BinaryDiff?.HasDifferences ?? false;
}

public static class FileComparer
{
    public static async Task<FileComparisonResult> CompareAsync(string leftPath, string rightPath,
        ComparisonOptions? options = null, CancellationToken cancellationToken = default)
    {
        leftPath = Path.GetFullPath(leftPath);
        rightPath = Path.GetFullPath(rightPath);
        if (new FileInfo(leftPath).Length > 256L * 1024 * 1024 || new FileInfo(rightPath).Length > 256L * 1024 * 1024)
            throw new InvalidDataException("ファイル比較の上限 256 MiB を超えています。ディレクトリのハッシュ比較を使用してください。");
        var leftBytes = await File.ReadAllBytesAsync(leftPath, cancellationToken).ConfigureAwait(false);
        var rightBytes = await File.ReadAllBytesAsync(rightPath, cancellationToken).ConfigureAwait(false);
        if (BinaryDiffer.IsProbablyBinary(leftBytes) || BinaryDiffer.IsProbablyBinary(rightBytes))
            return new(leftPath, rightPath, true, null, BinaryDiffer.Compare(leftBytes, rightBytes,
                cancellationToken: cancellationToken), null, null);
        var left = TextDocument.FromBytes(leftPath, leftBytes, new());
        var right = TextDocument.FromBytes(rightPath, rightBytes, new());
        return new(leftPath, rightPath, false, TextDiffer.CompareWithSourcePaths(left.Text, right.Text,
            new(left: left.Path, right: right.Path, leftEncodingName: left.EncodingName, rightEncodingName: right.EncodingName),
            options, cancellationToken), null, left, right);
    }
}

public enum DirectoryComparisonMode { Content, Hash, TimeAndSize }
public enum DirectoryEntryKind { File, Directory, SymbolicLink }
public enum DirectoryDifferenceKind { Equal, Modified, LeftOnly, RightOnly, TypeConflict, Error, Uncompared, MiddleOnly }
public enum DirectoryScanState { NotApplicable, Unscanned, Scanned, Error }
public sealed record DirectorySideSnapshot(string Path, DirectoryEntryKind Kind, long Size,
    DateTime LastWriteTimeUtc, FileAttributes Attributes, bool IsFiltered, DirectoryScanState ScanState,
    string? LinkTarget = null, string? Error = null)
{
    /// <summary>作成日時。取得できないときは null。</summary>
    public DateTime? CreationTimeUtc { get; init; }
    /// <summary>BOM かサンプルから読んだ文字コード名。バイナリや不明なときは空。</summary>
    public string TextEncoding { get; init; } = "";
    /// <summary>改行の種類。Win、Unix、Mac、Mixed、Binary。無ければ空。</summary>
    public string Eol { get; init; } = "";
    /// <summary>ファイルに埋め込まれたバージョン。無ければ空。</summary>
    public string FileVersion { get; init; } = "";
    /// <summary>バージョン情報の文字列。キーは CompanyName など。無ければ空。</summary>
    public IReadOnlyDictionary<string, string> VersionStrings { get; init; } = EmptyVersionStrings;
    internal static readonly IReadOnlyDictionary<string, string> EmptyVersionStrings = new Dictionary<string, string>();
    /// <summary>走査時に読んだ先頭 8 KiB がバイナリか。読めなかったときは null（バイナリ扱いにしない）。</summary>
    public bool? SampleIsBinary { get; init; }
}
public sealed record DirectoryComparisonOptions
{
    public bool Recursive { get; init; } = true;
    public DirectoryComparisonMode Mode { get; init; } = DirectoryComparisonMode.Content;
    public IReadOnlyList<string> ExcludePatterns { get; init; } = [];
    public ComparisonOptions? TextOptions { get; init; }
    public FileFilter? FileFilter { get; init; }
    public IFileFilterPropertyService? PropertyService { get; init; }
    public bool ShowFiltered { get; init; }
    /// <summary>
    /// 内容比較で差異数を数えるために差異のあるファイルを読み直すか。false なら数えず「*」（-9）にする。
    /// </summary>
    public bool CountDifferences { get; init; } = true;
    public int MaximumEntries { get; init; } = 100_000;
    public int MaximumDepth { get; init; } = 256;
    public long MaximumContentBytes { get; init; } = 768L * 1024 * 1024;
    public Action<string, DirectoryEntryKind>? EntryTypeValidator { get; init; }
}
public sealed record DirectoryEntry(string RelativePath, string? LeftPath, string? RightPath,
    DirectoryEntryKind EntryKind, DirectoryDifferenceKind Kind, long? LeftSize, long? RightSize, string? Error = null)
{
    public DirectorySideSnapshot? LeftState { get; init; }
    public DirectorySideSnapshot? RightState { get; init; }
    public string? MiddlePath { get; init; }
    public long? MiddleSize { get; init; }
    public DirectorySideSnapshot? MiddleState { get; init; }
    public DirectoryThreeWayComparison? ThreeWay { get; init; }
    /// <summary>ファイルの中身がバイナリと判定されたか。フォルダーでは使わない。</summary>
    public bool IsBinary { get; init; }
    /// <summary>差異の数。null は空欄、-9 は簡易比較の「*」。</summary>
    public int? DifferenceCount { get; init; }
    /// <summary>無視した差異の数。null は空欄、-9 は簡易比較の「*」。</summary>
    public int? IgnoredDifferenceCount { get; init; }
    /// <summary>簡易比較で差異数を数えていないときの印。本家の DIFFS_UNKNOWN_QUICKCOMPARE。</summary>
    public const int QuickCompareDifferences = -9;
    public IReadOnlyList<DirectoryEntry> Children { get; init; } = [];
    public bool IsFiltered => (LeftState is null || LeftState.IsFiltered)
        && (RightState is null || RightState.IsFiltered)
        && (MiddleState is null || MiddleState.IsFiltered)
        && (LeftState is not null || RightState is not null || MiddleState is not null);
    public DirectoryDifferenceKind Status => Error is null ? Kind : DirectoryDifferenceKind.Error;
}
public sealed record DirectoryComparisonResult(string LeftPath, string RightPath, IReadOnlyList<DirectoryEntry> Entries)
{
    public IReadOnlyList<DirectoryEntry> AllEntries { get; init; } = Entries;
    public IReadOnlyList<DirectoryEntry> RootNodes { get; init; } = Entries;
    public DirectoryComparisonOptions Options { get; init; } = new();
    public string? MiddlePath { get; init; }
    public bool IsThreeWay => MiddlePath is not null;
    public bool HasDifferences => AllEntries.Any(entry => !entry.IsFiltered && entry.Status != DirectoryDifferenceKind.Equal);
}

public static partial class DirectoryComparer
{
    public static string NormalizeRootPath(string path)
    {
        var full = Path.GetFullPath(path);
        if (!OperatingSystem.IsWindows() || !full.StartsWith(@"\\.\", StringComparison.Ordinal)) return full;
        // DOS名は標準rootへ戻し、長いpathでもSystem.IOの拡張path変換を使う。
        // Volume/GLOBALROOTなどと、拡張pathの固有表記は変更しない。
        if (full.StartsWith(@"\\.\UNC\", StringComparison.OrdinalIgnoreCase))
            return Path.GetFullPath(@"\\" + full[8..]);
        if (full.Length >= 7 && char.IsAsciiLetter(full[4]) && full[5] == ':'
            && full[6] is '\\' or '/') return Path.GetFullPath(full[4..]);
        return full;
    }

    public static async Task<DirectoryComparisonResult> CompareAsync(string leftPath, string rightPath,
        DirectoryComparisonOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new();
        if (options.MaximumEntries < 1 || options.MaximumDepth < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "フォルダー比較の項目数・深度の上限は正数で指定してください。");
        options = options with { ExcludePatterns = Array.AsReadOnly(options.ExcludePatterns.ToArray()) };
        leftPath = NormalizeRootPath(leftPath);
        rightPath = NormalizeRootPath(rightPath);
        if (!Directory.Exists(leftPath)) throw new DirectoryNotFoundException(leftPath);
        if (!Directory.Exists(rightPath)) throw new DirectoryNotFoundException(rightPath);
        // macOS/Linux のパスは大文字・小文字を区別する。リンクは再帰対象にしない。
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var results = new List<DirectoryEntry>();
        var scannedSides = ScanSides([leftPath, rightPath], options, comparer, cancellationToken);
        var left = scannedSides[0];
        var right = scannedSides[1];
        var relativePaths = left.Keys.Union(right.Keys, comparer).Order(comparer).ToArray();
        if (relativePaths.Length > options.MaximumEntries)
            throw new InvalidDataException("フォルダー比較の項目数の上限を超えています。");
        foreach (var relative in relativePaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            left.TryGetValue(relative, out var l);
            right.TryGetValue(relative, out var r);
            var kind = l is { IsFiltered: false } ? l.Kind : r is { IsFiltered: false } ? r.Kind : l?.Kind ?? r!.Kind;
            var status = l is null ? DirectoryDifferenceKind.RightOnly : r is null ? DirectoryDifferenceKind.LeftOnly : DirectoryDifferenceKind.Equal;
            bool? contentBinary = null;
            FileComparisonResult? fileResult = null;
            string? errorMessage = l?.Error ?? r?.Error;
            if (errorMessage is not null) status = DirectoryDifferenceKind.Error;
            else if (l is not null && r is not null)
            {
                try
                {
                    if (l.IsFiltered != r.IsFiltered) status = l.IsFiltered ? DirectoryDifferenceKind.RightOnly : DirectoryDifferenceKind.LeftOnly;
                    else if (l.Kind != r.Kind) status = DirectoryDifferenceKind.TypeConflict;
                    else if (l.IsFiltered && r.IsFiltered) status = DirectoryDifferenceKind.Uncompared;
                    else if (kind == DirectoryEntryKind.Directory) status = DirectoryDifferenceKind.Uncompared;
                    else if (kind == DirectoryEntryKind.SymbolicLink)
                        status = l.LinkTarget == r.LinkTarget ? DirectoryDifferenceKind.Equal : DirectoryDifferenceKind.Modified;
                    else if (kind == DirectoryEntryKind.File)
                    {
                        bool equal;
                        if (options.Mode == DirectoryComparisonMode.TimeAndSize) equal = l.Size == r.Size && l.LastWriteTimeUtc == r.LastWriteTimeUtc;
                        else if (options.TextOptions is not null && options.Mode == DirectoryComparisonMode.Content)
                        {
                            fileResult = await FileComparer.CompareAsync(l.Path, r.Path, options.TextOptions, cancellationToken).ConfigureAwait(false);
                            equal = !fileResult.HasDifferences;
                            contentBinary = fileResult.IsBinary;
                        }
                        else if (l.Size != r.Size) equal = false;
                        else if (options.Mode == DirectoryComparisonMode.Hash)
                        {
                            var lh = await HashAsync(l.Path, cancellationToken).ConfigureAwait(false);
                            var rh = await HashAsync(r.Path, cancellationToken).ConfigureAwait(false);
                            equal = lh.AsSpan().SequenceEqual(rh);
                        }
                        else equal = await ContentEqualsAsync(l.Path, r.Path, cancellationToken).ConfigureAwait(false);
                        status = equal ? DirectoryDifferenceKind.Equal : DirectoryDifferenceKind.Modified;
                    }
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
                {
                    status = DirectoryDifferenceKind.Error;
                    errorMessage = error.Message;
                }
            }
            if (fileResult is null && options.CountDifferences && kind == DirectoryEntryKind.File && l is not null && r is not null
                && status == DirectoryDifferenceKind.Modified && options.Mode == DirectoryComparisonMode.Content)
            {
                try
                {
                    fileResult = await FileComparer.CompareAsync(l.Path, r.Path, options.TextOptions, cancellationToken).ConfigureAwait(false);
                    contentBinary ??= fileResult.IsBinary;
                }
                catch (Exception failure) when (failure is IOException or InvalidDataException or UnauthorizedAccessException
                    or System.Text.DecoderFallbackException)
                {
                    // 件数だけ数えられないときは簡易比較の印にする。比較結果そのものは変えない。
                }
            }
            var binary = contentBinary ?? (kind == DirectoryEntryKind.File && errorMessage is null && AnySideBinary(l, r));
            var (differences, ignored) = DifferenceCounts(kind, l, r, status, options.Mode, fileResult);
            results.Add(new(relative, l?.Path, r?.Path, kind, status, l?.Size, r?.Size, errorMessage)
                { LeftState = l, RightState = r, IsBinary = binary, DifferenceCount = differences, IgnoredDifferenceCount = ignored });
        }
        // 子から先に確定し、除外・未走査の終端と、走査済みの空ディレクトリを分ける。
        var nodes = results.ToDictionary(entry => entry.RelativePath, comparer);
        var childrenByParent = new Dictionary<string, List<string>>(comparer);
        foreach (var entry in results)
        {
            var separator = entry.RelativePath.LastIndexOf('/');
            var parent = separator < 0 ? "" : entry.RelativePath[..separator];
            if (!childrenByParent.TryGetValue(parent, out var children)) childrenByParent[parent] = children = [];
            children.Add(entry.RelativePath);
        }
        foreach (var relative in relativePaths.OrderByDescending(path => path.Count(character => character == '/')))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = nodes[relative];
            var children = childrenByParent.TryGetValue(relative, out var childPaths)
                ? childPaths.Order(comparer).Select(path => nodes[path]).ToArray() : [];
            var visible = children.Where(child => !child.IsFiltered).ToArray();
            var error = entry.Error ?? visible.FirstOrDefault(child => child.Status == DirectoryDifferenceKind.Error)?.Error;
            var status = entry.Kind;
            if (entry.LeftState is { Kind: DirectoryEntryKind.Directory, ScanState: DirectoryScanState.Scanned }
                && entry.RightState is { Kind: DirectoryEntryKind.Directory, ScanState: DirectoryScanState.Scanned })
                status = error is not null ? DirectoryDifferenceKind.Error
                    : visible.Any(child => child.Status != DirectoryDifferenceKind.Equal) ? DirectoryDifferenceKind.Modified : DirectoryDifferenceKind.Equal;
            nodes[relative] = entry with { Kind = status, Error = error, Children = Array.AsReadOnly(children) };
        }
        var allEntries = relativePaths.Select(path => nodes[path]).ToArray();
        var roots = childrenByParent.TryGetValue("", out var rootPaths)
            ? rootPaths.Order(comparer).Select(path => nodes[path]).ToArray() : [];
        return new(leftPath, rightPath, Array.AsReadOnly(allEntries.Where(entry => options.ShowFiltered || !entry.IsFiltered).ToArray()))
        {
            AllEntries = Array.AsReadOnly(allEntries), RootNodes = Array.AsReadOnly(roots), Options = options
        };
    }

    /// <summary>ファイルなら文字コード、改行、埋め込みバージョンをサンプルから読む。</summary>
    private static DirectorySideSnapshot ReadFileFacts(DirectorySideSnapshot snapshot)
    {
        if (snapshot.Kind != DirectoryEntryKind.File || snapshot.LinkTarget is not null) return snapshot;
        try
        {
            using var stream = File.OpenRead(snapshot.Path);
            var length = (int)Math.Min(stream.Length, 65536);
            var buffer = new byte[length];
            if (length > 0) stream.ReadExactly(buffer);
            var binary = BinaryDiffer.IsProbablyBinary(buffer);
            var sampleBinary = BinaryDiffer.IsProbablyBinary(buffer.AsSpan(0, Math.Min(length, 8192)));
            var version = ReadVersion(stream, buffer);
            return snapshot with
            {
                SampleIsBinary = sampleBinary,
                TextEncoding = DetectEncoding(buffer, binary),
                Eol = DetectEol(buffer, binary),
                FileVersion = version.Version,
                VersionStrings = version.Strings,
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return snapshot;
        }
    }

    /// <summary>BOM があるときだけ文字コード名を返す。</summary>
    private static string DetectEncoding(ReadOnlySpan<byte> bytes, bool binary)
    {
        if (binary || bytes.Length < 2) return "";
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return "UTF-8";
        if (bytes[0] == 0xFF && bytes[1] == 0xFE) return "UTF-16 LE";
        if (bytes[0] == 0xFE && bytes[1] == 0xFF) return "UTF-16 BE";
        return "";
    }

    /// <summary>本家の Win / Unix / Mac / Mixed / Binary。サンプル内の改行だけを数える。</summary>
    private static string DetectEol(ReadOnlySpan<byte> bytes, bool binary)
    {
        if (binary) return bytes.Length == 0 ? "" : "Binary";
        var crlf = 0; var cr = 0; var lf = 0;
        // UTF-16 は 2 バイトで 1 文字として数える。BOM が無いときは、サンプルに 0 バイトがあれば UTF-16 とみなす。
        var width = 1; var bigEndian = false;
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) width = 2;
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) { width = 2; bigEndian = true; }
        else if (bytes.Contains((byte)0))
        {
            width = 2;
            var evenZeros = 0; var oddZeros = 0;
            for (var i = 0; i < bytes.Length; i++)
                if (bytes[i] == 0) { if (i % 2 == 0) evenZeros++; else oddZeros++; }
            bigEndian = oddZeros <= evenZeros;
        }
        for (var i = 0; i + width <= bytes.Length; i += width)
        {
            var unit = CodeUnit(bytes, i, width, bigEndian);
            if (unit == '\r')
            {
                if (i + 2 * width <= bytes.Length && CodeUnit(bytes, i + width, width, bigEndian) == '\n') { crlf++; i += width; }
                else cr++;
            }
            else if (unit == '\n') lf++;
        }
        if (crlf == 0 && cr == 0 && lf == 0) return "";
        if (crlf > 0 && cr == 0 && lf == 0) return "Win";
        if (crlf == 0 && cr > 0 && lf == 0) return "Mac";
        if (crlf == 0 && cr == 0 && lf > 0) return "Unix";
        return "Mixed";
    }

    private static int CodeUnit(ReadOnlySpan<byte> bytes, int index, int width, bool bigEndian) =>
        width == 1 ? bytes[index] : bigEndian ? bytes[index] << 8 | bytes[index + 1] : bytes[index + 1] << 8 | bytes[index];

    /// <summary>先頭と、足りなければ末尾のサンプルからバージョン番号と文字列を読む。Win32 API は使わない。</summary>
    private static (string Version, IReadOnlyDictionary<string, string> Strings) ReadVersion(FileStream stream, byte[] sample)
    {
        var version = FindVersion(sample);
        var strings = ReadVersionStrings(sample);
        if ((version is not null && strings.Count == VersionStringKeys.Length) || stream.Length <= sample.Length)
            return (version ?? "", strings);
        var tail = (int)Math.Min(65536, stream.Length);
        stream.Seek(-tail, SeekOrigin.End);
        var end = new byte[tail];
        stream.ReadExactly(end);
        version ??= FindVersion(end);
        var tailStrings = ReadVersionStrings(end);
        if (tailStrings.Count > 0 && strings.Count < VersionStringKeys.Length)
        {
            if (strings.Count == 0) strings = tailStrings;
            else
            {
                var merged = new Dictionary<string, string>(strings);
                foreach (var pair in tailStrings) merged.TryAdd(pair.Key, pair.Value);
                strings = merged;
            }
        }
        return (version ?? "", strings);
    }

    private static readonly string[] VersionStringKeys =
        ["CompanyName", "FileDescription", "ProductName", "ProductVersion", "LegalCopyright", "OriginalFilename", "Comments"];

    /// <summary>UTF-16 のキーの直後にある値を読む。</summary>
    private static IReadOnlyDictionary<string, string> ReadVersionStrings(ReadOnlySpan<byte> bytes)
    {
        var found = new Dictionary<string, string>();
        foreach (var key in VersionStringKeys)
        {
            var needle = System.Text.Encoding.Unicode.GetBytes(key);
            for (var i = 0; i + needle.Length + 4 <= bytes.Length; i++)
            {
                if (!bytes.Slice(i, needle.Length).SequenceEqual(needle)) continue;
                var cursor = i + needle.Length;
                while (cursor + 1 < bytes.Length && bytes[cursor] == 0 && bytes[cursor + 1] == 0) cursor += 2;
                var end = cursor;
                while (end + 1 < bytes.Length && (bytes[end] != 0 || bytes[end + 1] != 0)) end += 2;
                if (end == cursor) continue;
                var value = System.Text.Encoding.Unicode.GetString(bytes[cursor..end]).Trim();
                if (value.Length > 0) { found[key] = value; break; }
            }
        }
        return found.Count == 0 ? DirectorySideSnapshot.EmptyVersionStrings : found;
    }

    /// <summary>0xFEEF04BD の直後の二つの DWORD を「上位.下位.上位.下位」にする。</summary>
    private static string? FindVersion(ReadOnlySpan<byte> bytes)
    {
        for (var i = 0; i + 16 <= bytes.Length; i++)
        {
            if (bytes[i] != 0xBD || bytes[i + 1] != 0x04 || bytes[i + 2] != 0xEF || bytes[i + 3] != 0xFE) continue;
            var ms = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(i + 8)..]);
            var ls = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(i + 12)..]);
            return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{ms >> 16}.{ms & 0xFFFF}.{ls >> 16}.{ls & 0xFFFF}");
        }
        return null;
    }

    /// <summary>両者があるファイルの差異数。簡易比較は -9、片側だけとフォルダーは null。</summary>
    private static (int? Differences, int? Ignored) DifferenceCounts(DirectoryEntryKind kind, DirectorySideSnapshot? left,
        DirectorySideSnapshot? right, DirectoryDifferenceKind status, DirectoryComparisonMode mode, FileComparisonResult? file)
    {
        if (kind != DirectoryEntryKind.File || left is null || right is null || status is DirectoryDifferenceKind.LeftOnly
            or DirectoryDifferenceKind.RightOnly or DirectoryDifferenceKind.Uncompared or DirectoryDifferenceKind.Error or DirectoryDifferenceKind.TypeConflict)
            return (null, null);
        // ハッシュ・日時とサイズの比較は同じファイルでも数えていないので「*」にする。
        if (mode != DirectoryComparisonMode.Content)
            return (DirectoryEntry.QuickCompareDifferences, DirectoryEntry.QuickCompareDifferences);
        (int? Differences, int? Ignored) counted = file?.TextDiff is { } text ? (text.Blocks.Count, text.Rows.Count(row => row.IsIgnored))
            : file?.BinaryDiff is { } binary ? (binary.Differences.Count, 0) : (null, null);
        // 差異ありのはずが数え直すと 0 のとき（読む間にファイルが変わった）は 0 にせず「*」にする。
        if (counted.Differences is { } count && !(count == 0 && status == DirectoryDifferenceKind.Modified)) return counted;
        if (status == DirectoryDifferenceKind.Equal)
            return (0, 0);
        return (DirectoryEntry.QuickCompareDifferences, DirectoryEntry.QuickCompareDifferences);
    }

    /// <summary>走査時に読んだ先頭 8 KiB で、存在するファイル側のどれかがバイナリなら真。読めなかった側は数えない。</summary>
    private static bool AnySideBinary(params DirectorySideSnapshot?[] sides) =>
        sides.Any(side => side is { Kind: DirectoryEntryKind.File, IsFiltered: false, Error: null, SampleIsBinary: true });

    private static Dictionary<string, DirectorySideSnapshot>[] ScanSides(string[] roots, DirectoryComparisonOptions options,
        StringComparer comparer, CancellationToken cancellationToken)
    {
        var sides = roots.Select(_ => new Dictionary<string, DirectorySideSnapshot>(comparer)).ToArray();
        var propertyNames = options.FileFilter?.PropertyNames ?? [];
        if (propertyNames.Count != 0)
        {
            if (options.PropertyService is null) throw new PlatformNotSupportedException("プロパティフィルターには Windows property service が必要です。");
            options.PropertyService.ValidateNames(propertyNames);
        }
        foreach (var root in roots)
            if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("フォルダー比較のルートにリンクを指定できません。");
        var known = new HashSet<string>(comparer);
        var pending = new Stack<(string Relative, bool[] Active)>();
        pending.Push(("", roots.Select(_ => true).ToArray()));
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (parent, active) = pending.Pop();
            var children = new HashSet<string>(comparer);
            for (var side = 0; side < roots.Length; side++)
            {
                if (!active[side]) continue;
                var entries = sides[side];
                var directory = parent.Length == 0 ? roots[side] : entries[parent].Path;
                try
                {
                    if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("リンクへ変更されたフォルダーは走査できません。");
                    options.EntryTypeValidator?.Invoke(directory, DirectoryEntryKind.Directory);
                    foreach (var item in new DirectoryInfo(directory).EnumerateFileSystemInfos())
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var relative = Path.GetRelativePath(roots[side], item.FullName).Replace('\\', '/');
                        children.Add(relative);
                        known.Add(relative);
                        if (known.Count > options.MaximumEntries || relative.Count(character => character == '/') + 1 > options.MaximumDepth)
                            throw new InvalidDataException("フォルダー比較の項目数または深度の上限を超えています。");
                        var attributes = item.Attributes;
                        var link = (attributes & FileAttributes.ReparsePoint) != 0;
                        var kind = link ? DirectoryEntryKind.SymbolicLink : item is DirectoryInfo ? DirectoryEntryKind.Directory : DirectoryEntryKind.File;
                        try { if (!link) options.EntryTypeValidator?.Invoke(item.FullName, kind); }
                        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                        {
                            entries[relative] = new(item.FullName, kind, 0, item.LastWriteTimeUtc, attributes,
                                false, DirectoryScanState.Error, Error: error.Message) { CreationTimeUtc = item.CreationTimeUtc };
                            continue;
                        }
                        var size = item is FileInfo file && !link ? file.Length : 0;
                        var writeTime = item.LastWriteTimeUtc;
                        entries[relative] = ReadFileFacts(new(item.FullName, kind, size, writeTime, attributes, false,
                            kind == DirectoryEntryKind.Directory ? DirectoryScanState.Unscanned : DirectoryScanState.NotApplicable,
                            link ? item.LinkTarget : null) { CreationTimeUtc = item.CreationTimeUtc });
                    }
                    if (entries.TryGetValue(parent, out var scanned))
                        entries[parent] = scanned with { ScanState = DirectoryScanState.Scanned };
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    active[side] = false;
                    var relative = Path.GetRelativePath(roots[side], directory).Replace('\\', '/');
                    if (!entries.TryGetValue(relative, out var failed))
                        failed = new(directory, DirectoryEntryKind.Directory, 0, DateTime.MinValue,
                            FileAttributes.Directory, false, DirectoryScanState.Error);
                    entries[relative] = failed with { ScanState = DirectoryScanState.Error, Error = error.Message };
                }
            }
            foreach (var relative in children.OrderDescending(comparer))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!sides.Any(side => side.ContainsKey(relative))) continue;
                if (options.ExcludePatterns.Any(pattern => GlobMatches(relative, pattern, comparer == StringComparer.OrdinalIgnoreCase)))
                {
                    foreach (var entries in sides)
                        if (entries.TryGetValue(relative, out var excluded) && excluded.Error is null)
                            entries[relative] = excluded with { IsFiltered = true };
                    continue;
                }
                Dictionary<(int Side, string Name), FileFilterPropertyValue>? propertyCache = propertyNames.Count == 0 ? null : [];
                FileFilterPropertyValue ReadProperty(int side, string name)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (propertyCache!.TryGetValue((side, name), out var cached)) return cached;
                    if (!active[side] || !sides[side].TryGetValue(relative, out var item) || item.Kind == DirectoryEntryKind.SymbolicLink || item.Error is not null)
                        return FileFilterPropertyValue.None;
                    // store の成功フラグが false でも hash 値は返る。到達した側・名前だけを一度取得する。
                    options.PropertyService!.Read(item.Path, [name], cancellationToken, out var values);
                    if (values.Count != 1) throw new InvalidDataException("Property service の値数が一致しません。");
                    cancellationToken.ThrowIfCancellationRequested();
                    propertyCache.Add((side, name), values[0]);
                    return values[0];
                }
                var filterMatches = options.FileFilter?.MatchesSides(relative,
                    sides.Select(side => side.GetValueOrDefault(relative)).ToArray(), propertyCache is null ? null : ReadProperty,
                    sides.Select((entries, index) => entries.TryGetValue(relative, out var item) ? Path.GetRelativePath(roots[index], item.Path)
                        : parent.Length != 0 && entries.TryGetValue(parent, out var directory)
                            ? Path.Combine(Path.GetRelativePath(roots[index], directory.Path), Path.GetFileName(relative)) : relative).ToArray(), cancellationToken);
                var recurse = new bool[roots.Length];
                for (var side = 0; side < roots.Length; side++)
                {
                    if (!sides[side].TryGetValue(relative, out var item) || item.Error is not null) continue;
                    var filtered = filterMatches is not null && !filterMatches[side];
                    sides[side][relative] = item with { IsFiltered = filtered };
                    recurse[side] = active[side] && !filtered && item.Kind == DirectoryEntryKind.Directory && options.Recursive;
                }
                if (recurse.Any(value => value)) pending.Push((relative, recurse));
            }
        }
        return sides;
    }

    public static bool GlobMatches(string path, string pattern, bool ignoreCase = false)
    {
        path = path.Replace('\\', '/');
        pattern = pattern.Replace('\\', '/');
        // 区切りなしのパターンは任意階層のファイル名にも適用する。
        if (!pattern.Contains('/')) path = path[(path.LastIndexOf('/') + 1)..];
        var p = 0;
        var s = 0;
        var star = -1;
        var retry = 0;
        while (s < path.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || (ignoreCase ? char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(path[s]) : pattern[p] == path[s]))) { p++; s++; }
            else if (p < pattern.Length && pattern[p] == '*') { star = p++; retry = s; }
            else if (star >= 0) { p = star + 1; s = ++retry; }
            else return false;
        }
        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }

    private static async Task<byte[]> HashAsync(string path, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        return await SHA256.HashDataAsync(stream, token).ConfigureAwait(false);
    }

    private static async Task<bool> ContentEqualsAsync(string left, string right, CancellationToken token)
    {
        await using var a = File.OpenRead(left);
        await using var b = File.OpenRead(right);
        var ab = new byte[64 * 1024];
        var bb = new byte[64 * 1024];
        while (true)
        {
            var al = await a.ReadAtLeastAsync(ab, ab.Length, false, token).ConfigureAwait(false);
            var bl = await b.ReadAtLeastAsync(bb, bb.Length, false, token).ConfigureAwait(false);
            if (al != bl || !ab.AsSpan(0, al).SequenceEqual(bb.AsSpan(0, bl))) return false;
            if (al == 0) return true;
        }
    }
}
