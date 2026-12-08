using System.ComponentModel;
using System.Runtime.InteropServices;
using DiffBeacon.Core;

namespace DiffBeacon.App;

/// <summary>計画の各項目の動かし方。Carriedは親の改名で一緒に移る。</summary>
internal enum FolderMoveAction { Rename, Replace, Merge, Carried }

/// <summary>置き換えて削除する移動先の一項目。RelativePathは置換対象からの相対で、本体は空文字。</summary>
internal sealed record FolderMoveReplacedItem(string RelativePath, FolderCopySnapshot Snapshot, FolderCopyStreamSet? Streams);

public sealed class FolderMovePlan
{
    private readonly Dictionary<string, FolderMoveAction> _actions;
    private readonly Dictionary<string, IReadOnlyList<FolderMoveReplacedItem>> _replaced;

    internal FolderMovePlan(FolderCopyPlan copyPlan, Dictionary<string, FolderMoveAction> actions,
        Dictionary<string, IReadOnlyList<FolderMoveReplacedItem>> replaced, IEnumerable<string> createdDirectories,
        long preparationReadBytes)
    {
        CopyPlan = copyPlan;
        _actions = actions;
        _replaced = replaced;
        CreatedDirectories = Array.AsReadOnly(createdDirectories.ToArray());
        PreparationReadBytes = preparationReadBytes;
    }

    public FolderCopyPlan CopyPlan { get; }
    internal long PreparationReadBytes { get; }
    internal FolderMoveAction Action(FolderCopyEntry entry) => _actions[entry.RelativePath];
    internal IReadOnlyList<FolderMoveReplacedItem> Replaced(FolderCopyEntry entry) => _replaced[entry.RelativePath];

    /// <summary>同じ種別の既存ファイルを上書きする相対パス。</summary>
    public IReadOnlyList<string> OverwrittenFiles => Array.AsReadOnly(CopyPlan.Entries
        .Where(entry => Action(entry) == FolderMoveAction.Replace && !entry.ReplacesDifferentKind)
        .Select(entry => entry.RelativePath).ToArray());

    /// <summary>ファイルとディレクトリが入れ替わる相対パスと、削除する移動先の項目数。</summary>
    public IReadOnlyList<(string RelativePath, DirectoryEntryKind SourceKind, int ReplacedItems)> KindReplacements =>
        Array.AsReadOnly(CopyPlan.Entries
            .Where(entry => Action(entry) == FolderMoveAction.Replace && entry.ReplacesDifferentKind)
            .Select(entry => (entry.RelativePath, entry.Kind, Replaced(entry).Count)).ToArray());

    public IReadOnlyList<string> MergedDirectories => Array.AsReadOnly(CopyPlan.Entries
        .Where(entry => Action(entry) == FolderMoveAction.Merge).Select(entry => entry.RelativePath).ToArray());

    public IReadOnlyList<string> CreatedDirectories { get; }

    /// <summary>置き換えで削除する移動先の全項目。出力保護の検査に使う。</summary>
    public IReadOnlyList<string> ReplacedDestinationPaths => Array.AsReadOnly(CopyPlan.Entries
        .Where(entry => Action(entry) == FolderMoveAction.Replace)
        .SelectMany(entry => Replaced(entry).Select(item => FolderOperations.ReplacedPath(entry.DestinationPath, item.RelativePath)))
        .ToArray());
}

public enum FolderMoveEntryStatus { Moved, Failed, Cancelled, NotExecuted, SourceRetained }

public sealed record FolderMoveEntryResult(string RelativePath, string SourcePath,
    string DestinationPath, FolderMoveEntryStatus Status, string? Reason = null)
{
    /// <summary>この項目の改名で既存の移動先を置き換えたか。</summary>
    public bool Overwritten { get; init; }
    /// <summary>戻せなかった、または削除できなかった古い移動先の退避パス。</summary>
    public string? RetiredPath { get; init; }
}

public sealed class FolderMoveResult
{
    internal FolderMoveResult(IEnumerable<FolderMoveEntryResult> entries, string? reason,
        bool cancelled, bool mutationOccurred)
    {
        Entries = Array.AsReadOnly(entries.ToArray());
        Reason = reason;
        Cancelled = cancelled;
        MutationOccurred = mutationOccurred;
    }

    public IReadOnlyList<FolderMoveEntryResult> Entries { get; }
    public string? Reason { get; }
    public bool Cancelled { get; }
    public bool MutationOccurred { get; }
    public bool Succeeded => Reason is null && !Cancelled && Entries.All(entry => entry.Status == FolderMoveEntryStatus.Moved);
    public int MovedCount => Entries.Count(entry => entry.Status == FolderMoveEntryStatus.Moved);
    public int OverwrittenCount => Entries.Count(entry => entry.Overwritten);
    public int RetainedCount => Entries.Count(entry => entry.Status == FolderMoveEntryStatus.SourceRetained);
}

public static partial class FolderOperations
{
    /// <summary>選択した項目そのものを移動候補にする。ディレクトリは比較結果の子ではなく実ディスクから展開する。</summary>
    public static DirectoryCopySelection CreateMoveSelection(DirectoryComparisonResult comparison,
        IEnumerable<string> selectedPaths, DirectoryCopyDirection direction)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        ArgumentNullException.ThrowIfNull(selectedPaths);
        if (!Enum.IsDefined(direction)) throw new ArgumentOutOfRangeException(nameof(direction));
        var (sourceSide, destinationSide) = DirectorySideMapping.GetSides(direction);
        var selected = selectedPaths.Select(path => path.Replace('\\', '/')).Distinct(PathComparer)
            .OrderBy(path => path.Count(character => character == '/')).ThenBy(path => path, PathComparer).ToArray();
        if (selected.Length == 0 || selected.Length > comparison.Options.MaximumEntries)
            throw new ArgumentException("移動対象を比較結果から一つ以上選択してください。", nameof(selectedPaths));
        var nodes = comparison.AllEntries.ToDictionary(entry => entry.RelativePath, PathComparer);
        var candidates = new List<DirectoryCopyCandidate>();
        var directories = new HashSet<string>(PathComparer);
        foreach (var path in selected)
        {
            DirectoryCopyPlanner.ValidateRelativePath(path);
            if (!nodes.TryGetValue(path, out var node)) throw new ArgumentException("選択項目が比較結果にありません。", nameof(selectedPaths));
            if (CoveredBySelection(path, directories)) continue;
            var source = DirectorySideMapping.GetState(node, sourceSide)
                ?? throw new IOException($"移動元に存在しない項目は移動できません: {path}");
            var directory = source.Kind == DirectoryEntryKind.Directory;
            candidates.Add(new(node.RelativePath, source, DirectorySideMapping.GetState(node, destinationSide), directory));
            if (directory) directories.Add(path);
        }
        return new(DirectorySideMapping.GetRoot(comparison, sourceSide), DirectorySideMapping.GetRoot(comparison, destinationSide),
            direction, DirectoryCopyMode.All, Array.AsReadOnly(selected), candidates.AsReadOnly());
    }

    public static async Task<FolderMovePlan> PrepareMoveAsync(DirectoryCopySelection selection,
        FolderCopyLimits? limits = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var selected = selection.SelectedPaths.ToArray();
        var candidates = selection.Candidates.ToArray();
        var paths = selected.Select(NormalizeRelativePath).ToHashSet(PathComparer);
        if (paths.Count == 0 || paths.Count != selected.Length)
            throw new IOException("移動には重複のない項目を選択してください。");
        var covering = new HashSet<string>(PathComparer);
        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (candidate.Source.Kind is not (DirectoryEntryKind.File or DirectoryEntryKind.Directory)
                || candidate.ExpandPhysicalDirectory != (candidate.Source.Kind == DirectoryEntryKind.Directory))
                throw new IOException("移動できるのは通常ファイルとディレクトリだけです。");
            var relative = NormalizeRelativePath(candidate.RelativePath);
            if (!paths.Contains(relative) || !covering.Add(relative))
                throw new IOException("移動の選択と候補が一致しません。");
        }
        // 選択した項目が黙って移動対象から落ちないようにする。
        if (paths.Any(path => !CoveredBySelection(path, covering)))
            throw new IOException("移動の選択と候補が一致しません。");
        var plan = await PrepareAsync(selection with
        {
            SelectedPaths = Array.AsReadOnly(selected),
            Candidates = Array.AsReadOnly(candidates)
        }, limits, cancellationToken).ConfigureAwait(false);
        if (!paths.IsSubsetOf(plan.Entries.Select(entry => entry.RelativePath)))
            throw new IOException("移動計画に選択した項目がそろっていません。");
        // 大小文字だけ違う兄弟は計画で一件にまとまる。残りが検査なしで親の改名に付いて移るため拒否する。
        var planned = plan.Entries.Where(entry => entry.RelativePath.Contains('/'))
            .GroupBy(entry => entry.RelativePath[..entry.RelativePath.LastIndexOf('/')], PathComparer)
            .ToDictionary(group => group.Key, group => group.Count(), PathComparer);
        foreach (var entry in plan.Entries)
            if (entry.Kind == DirectoryEntryKind.Directory && entry.Children.Count != planned.GetValueOrDefault(entry.RelativePath))
                throw new IOException($"大文字小文字だけが違う項目があるフォルダーは移動できません: {entry.SourcePath}");

        var actions = new Dictionary<string, FolderMoveAction>(PathComparer);
        var replaced = new Dictionary<string, IReadOnlyList<FolderMoveReplacedItem>>(PathComparer);
        var created = new SortedSet<string>(PathComparer);
        var budget = new CopyBudget(plan.Limits, plan.PreparationReadBytes);
        var replacedCount = 0;
        // 計画は親が先の順なので、親の扱いから子の扱いが決まる。
        foreach (var entry in plan.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var separator = entry.RelativePath.LastIndexOf('/');
            var carried = separator >= 0 && actions.TryGetValue(entry.RelativePath[..separator], out var parentAction)
                && parentAction != FolderMoveAction.Merge;
            var action = carried ? FolderMoveAction.Carried
                : entry.Destination is null ? FolderMoveAction.Rename
                : entry.Kind == DirectoryEntryKind.Directory && !entry.ReplacesDifferentKind ? FolderMoveAction.Merge
                : FolderMoveAction.Replace;
            actions.Add(entry.RelativePath, action);
            if (action is FolderMoveAction.Rename or FolderMoveAction.Replace)
                for (var parent = Path.GetDirectoryName(entry.DestinationPath);
                     parent is not null && ReadSnapshot(parent) is null; parent = Path.GetDirectoryName(parent))
                    created.Add(parent);
            if (action != FolderMoveAction.Replace) continue;
            if (!entry.ReplacesDifferentKind)
            {
                replaced.Add(entry.RelativePath, [new("", entry.Destination!, entry.DestinationStreams!)]);
                replacedCount++;
                continue;
            }
            // 逆の種別はコピー計画に中身が入らない。削除する物をすべて捕捉し、確認と実行直前の照合に使う。
            var items = new List<FolderMoveReplacedItem>();
            foreach (var (relative, snapshot) in ReadReplacedTree(entry.DestinationPath, plan.Limits, cancellationToken))
            {
                if (++replacedCount > plan.Limits.MaximumEntries)
                    throw new IOException("置き換える移動先の項目数が上限を超えています。");
                var path = ReplacedPath(entry.DestinationPath, relative);
                ValidateDestinationKind(path, snapshot, snapshot.Kind);
                FolderCopyStreamSet? streams = null;
                if (snapshot.Kind == DirectoryEntryKind.File)
                {
                    var layout = ReadPlannedStreamLayout(path, snapshot.Size, budget, cancellationToken);
                    budget.ReserveFile(0, StreamLayoutBytes(layout));
                    streams = await CaptureFileStreamsAsync(path, snapshot, layout, budget, cancellationToken).ConfigureAwait(false);
                }
                items.Add(new(relative, snapshot, streams));
            }
            replaced.Add(entry.RelativePath, items.AsReadOnly());
        }
        return new(plan, actions, replaced, created, budget.ReadBytes);
    }

    public static Task<FolderMoveResult> ExecuteMoveAsync(FolderMovePlan plan,
        Action<string>? validateSource = null, Action<string>? validateDestination = null,
        Action? validateContext = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        // callback の実行 thread は保証しない。UI は必要な dispatcher 照合を行う。
        return Task.Run(() => ExecuteMoveCoreAsync(plan, validateSource,
            validateDestination, validateContext, cancellationToken));
    }

    internal static string ReplacedPath(string root, string relative) =>
        relative.Length == 0 ? root : Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

    private static List<(string Relative, FolderCopySnapshot Snapshot)> ReadReplacedTree(string root,
        FolderCopyLimits limits, CancellationToken token)
    {
        var result = new List<(string, FolderCopySnapshot)>();
        var pending = new Queue<string>();
        pending.Enqueue("");
        while (pending.TryDequeue(out var relative))
        {
            token.ThrowIfCancellationRequested();
            if (result.Count >= limits.MaximumEntries
                || (relative.Length != 0 && relative.Count(character => character == '/') + 1 > limits.MaximumDepth))
                throw new IOException("置き換える移動先の項目数または深さが上限を超えています。");
            var path = ReplacedPath(root, relative);
            var snapshot = ReadSnapshot(path) ?? throw new IOException($"置き換える移動先が見つかりません: {path}");
            result.Add((relative, snapshot));
            if (snapshot.Kind != DirectoryEntryKind.Directory) continue;
            foreach (var name in ReadMembership(path, limits.MaximumEntries, token))
                pending.Enqueue(relative.Length == 0 ? name : relative + "/" + name);
        }
        return result;
    }

    /// <summary>削除する移動先が、利用者へ示した時点の内容のままであることを照合する。</summary>
    private static async Task RequireReplacedAsync(string root, IReadOnlyList<FolderMoveReplacedItem> items,
        FolderCopyLimits limits, CopyBudget budget, CancellationToken token)
    {
        // Unixの属性は先頭が.の名前をHiddenにするため、退避名へ改名した起点はその分を含めて照合する。
        var dotName = !OperatingSystem.IsWindows() && Path.GetFileName(root).StartsWith('.');
        FolderCopySnapshot Expected(FolderMoveReplacedItem item) => dotName && item.RelativePath.Length == 0
            ? item.Snapshot with { Attributes = (item.Snapshot.Attributes & ~FileAttributes.Normal) | FileAttributes.Hidden }
            : item.Snapshot;
        var actual = ReadReplacedTree(root, limits, token);
        if (actual.Count != items.Count || actual.Where((item, index) =>
                !item.Relative.Equals(items[index].RelativePath, PathComparison) || item.Snapshot != Expected(items[index])).Any())
            throw new IOException($"確認後に移動先の状態が変わっています: {root}");
        foreach (var item in items)
            if (item.Streams is { } streams)
                await RequireFileStreamsAsync(ReplacedPath(root, item.RelativePath), Expected(item), streams,
                    streams.SupportsNamedStreams, budget, token).ConfigureAwait(false);
    }

    private static void RenameMoveFile(string source, string destination)
    {
        if (OperatingSystem.IsMacOS())
        {
            // Apple sys/stdio.h: RENAME_EXCL=0x4。未対応filesystem/EXDEVも失敗として返し、fallbackしない。
            // https://github.com/apple-oss-distributions/xnu/blob/main/bsd/sys/stdio.h
            if (RenameMoveMac(source, destination, 0x00000004) != 0)
            {
                var error = Marshal.GetLastPInvokeError();
                throw new IOException($"排他的な同一ボリューム移動に失敗しました (errno {error})。");
            }
            return;
        }
        // flags=0なら別volumeのcopy/delete fallbackも既存先の置換も許可しない。
        if (MoveFileNoReplace(FolderCopyWindowsStreams.ExtendedPath(source), FolderCopyWindowsStreams.ExtendedPath(destination), 0) == 0)
        {
            var error = Marshal.GetLastPInvokeError();
            throw new IOException($"同一ボリューム移動に失敗しました (Win32 error {error})。", new Win32Exception(error));
        }
    }

    private static unsafe string MoveVolume(string path)
    {
        if (OperatingSystem.IsMacOS())
        {
            // 既存FolderCopyMacFileKindと同じDarwin inode64 ABI。dev_tは先頭のint32。
            var result = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => MoveLStatX64(path, out var x64State) == 0 ? x64State.Device : MoveStatFailure(),
                Architecture.Arm64 => MoveLStatArm64(path, out var armState) == 0 ? armState.Device : MoveStatFailure(),
                _ => throw new PlatformNotSupportedException("macOSの対応アーキテクチャはx64とARM64です。")
            };
            return result.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        var mount = stackalloc char[32768];
        var volume = stackalloc char[64];
        if (GetMoveVolumePath(FolderCopyWindowsStreams.ExtendedPath(path), mount, 32768) == 0
            || GetMoveVolumeName(mount, volume, 64) == 0)
        {
            var error = Marshal.GetLastPInvokeError();
            throw new IOException($"移動対象のvolumeを確認できません (Win32 error {error})。", new Win32Exception(error));
        }
        return new string(volume);
    }

    private static int MoveStatFailure() => throw new IOException($"移動対象のvolumeを確認できません (errno {Marshal.GetLastPInvokeError()})。");

    [StructLayout(LayoutKind.Explicit, Size = 512)]
    private struct MoveStatBuffer
    {
        [FieldOffset(0)] public int Device;
    }

    [LibraryImport("libSystem.B.dylib", EntryPoint = "renamex_np", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int RenameMoveMac(string source, string destination, uint flags);

    [LibraryImport("libSystem.B.dylib", EntryPoint = "lstat$INODE64", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int MoveLStatX64(string path, out MoveStatBuffer state);

    [LibraryImport("libSystem.B.dylib", EntryPoint = "lstat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int MoveLStatArm64(string path, out MoveStatBuffer state);

    [LibraryImport("kernel32.dll", EntryPoint = "MoveFileExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial int MoveFileNoReplace(string source, string destination, uint flags);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static unsafe partial int GetMoveVolumePath(string path, char* volumePath, uint bufferLength);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", SetLastError = true)]
    private static unsafe partial int GetMoveVolumeName(char* volumePath, char* volumeName, uint bufferLength);
}
