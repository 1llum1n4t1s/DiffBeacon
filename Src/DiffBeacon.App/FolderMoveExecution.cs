using DiffBeacon.Core;

namespace DiffBeacon.App;

public static partial class FolderOperations
{
    private const string MoveRetiredPrefix = ".diffbeacon-move-";

    // 自己検証が、退避と改名の間の失敗や別ボリュームを再現するための差し込み口。通常は null。
    internal static Action<string, string>? MoveStageObserver;
    internal static Func<string, string>? MoveVolumeObserver;

    private static async Task<FolderMoveResult> ExecuteMoveCoreAsync(FolderMovePlan movePlan,
        Action<string>? validateSource, Action<string>? validateDestination,
        Action? validateContext, CancellationToken token)
    {
        var plan = movePlan.CopyPlan;
        var results = new Dictionary<FolderCopyEntry, FolderMoveEntryResult>(ReferenceEqualityComparer.Instance);
        FolderCopyEntry? current = null;
        var mutated = false;
        try
        {
            Guard(token, validateContext);
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
                throw new PlatformNotSupportedException("このOSでは上書きしない同一ボリューム移動を検証していないため、移動できません。");
            ValidateLimits(plan.Limits);
            var budget = new CopyBudget(plan.Limits, movePlan.PreparationReadBytes, plan.MetadataRetainedBytes,
                plan.PreparationMetadataQueryBytes, plan.PreparationMetadataNativeOperations);
            // 統合する移動元ディレクトリだけは、子の改名でmtimeが変わるので期待値を追跡する。
            var sourceState = plan.Entries.Where(entry => movePlan.Action(entry) == FolderMoveAction.Merge)
                .ToDictionary(entry => entry.SourcePath, entry => entry.Source, PathComparer);
            var destinationState = plan.DestinationParents.ToDictionary(pair => pair.Key, pair => pair.Value, PathComparer);
            foreach (var entry in plan.Entries) destinationState[entry.DestinationPath] = entry.Destination;
            var windows = plan.UsesWindowsMetadata ? new MoveWindowsState(plan, budget) : null;
            // 既存rootの外側はnamespaceだけ検査し、出力保護callbackはroot内または未作成親だけに適用する。
            Action<string>? destinationGuard = validateDestination is null ? null : path =>
            {
                if (SameOrInside(path, plan.DestinationRoot) || !Directory.Exists(path)) validateDestination(path);
            };

            // 改名の単位と、その改名で一緒に移る子孫。計画は親が先の順なので一度で決まる。
            var members = new Dictionary<FolderCopyEntry, List<FolderCopyEntry>>(ReferenceEqualityComparer.Instance);
            var owners = new Dictionary<string, FolderCopyEntry>(PathComparer);
            foreach (var entry in plan.Entries)
            {
                if (movePlan.Action(entry) == FolderMoveAction.Carried)
                {
                    var owner = owners[Path.GetDirectoryName(entry.SourcePath)!];
                    members[owner].Add(entry);
                    owners[entry.SourcePath] = owner;
                }
                else
                {
                    members[entry] = [entry];
                    owners[entry.SourcePath] = entry;
                }
            }

            // 全件の本文・ADS・namespace・volume・置き換える移動先を、最初の変更より前に照合する。
            foreach (var entry in plan.Entries)
            {
                current = entry;
                await ValidateEntryAsync(entry).ConfigureAwait(false);
                if (movePlan.Action(entry) != FolderMoveAction.Replace) continue;
                ValidateReplacedCallbacks(entry);
                var volume = DestinationVolume(entry);
                foreach (var item in movePlan.Replaced(entry))
                    if (!Volume(ReplacedPath(entry.DestinationPath, item.RelativePath)).Equals(volume, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("置き換える移動先に別ボリュームの項目があるため、移動できません。");
                await RequireReplacedAsync(entry.DestinationPath, movePlan.Replaced(entry), plan.Limits, budget, token).ConfigureAwait(false);
            }

            foreach (var entry in plan.Entries)
            {
                var action = movePlan.Action(entry);
                if (action is not (FolderMoveAction.Rename or FolderMoveAction.Replace)) continue;
                current = entry;
                EnsureParent(Path.GetDirectoryName(entry.DestinationPath)!);
                foreach (var member in members[entry]) await ValidateEntryAsync(member).ConfigureAwait(false);
                if (action == FolderMoveAction.Replace) ValidateReplacedCallbacks(entry);
                // callbackの後にも部分木全体のnamespaceを照合する。no-replaceはOSの原子的renameで保証する。
                foreach (var member in members[entry])
                {
                    RequireMoveSource(member);
                    windows?.RequireChain(member.SourcePath, true, token, validateContext);
                }
                ValidateDestinationChain(entry.DestinationPath, plan.DestinationRoot, destinationState,
                    token, destinationGuard, validateContext);
                windows?.RequireChain(entry.DestinationPath, false, token, validateContext);
                Guard(token, validateContext);
                if (action == FolderMoveAction.Rename)
                {
                    RenameMoveFile(entry.SourcePath, entry.DestinationPath);
                    mutated = true;
                    // rename成功は取消・後続検査失敗でも取り消せない。先にMovedを確定する。
                    RecordMoved(entry, false);
                }
                else await ReplaceAsync(entry).ConfigureAwait(false);
                windows?.Forget(entry.SourcePath, true);
                windows?.Forget(entry.DestinationPath, false);
                RefreshSourceParents(Path.GetDirectoryName(entry.SourcePath)!);
                RefreshDestinationParents(entry.DestinationPath);
            }

            MoveStageObserver?.Invoke("beforeCleanup", plan.SourceRoot);
            // 空になった統合元だけを深い順に非再帰で消す。再帰削除はしない。
            foreach (var entry in plan.Entries.Reverse())
            {
                if (movePlan.Action(entry) != FolderMoveAction.Merge) continue;
                current = entry;
                Guard(token, validateContext);
                ValidateMoveCallbackChain(entry.SourcePath, plan.SourceRoot, validateSource, token, validateContext);
                var actual = ReadSnapshot(entry.SourcePath);
                if (actual is null || (actual with { LastWriteTimeUtc = entry.LastWriteTimeUtc }) != entry.Source)
                    throw new IOException($"確認後に移動元ディレクトリの状態が変わっています: {entry.SourcePath}");
                string? retained = null;
                if (Directory.EnumerateFileSystemEntries(entry.SourcePath).Any())
                    retained = "移動元ディレクトリに項目が残っているため削除していません。";
                else if (OperatingSystem.IsWindows() && FolderCopyWindowsStreams.HasDirectoryStreams(entry.SourcePath, token))
                    retained = "移動元ディレクトリに名前付きストリームがあるため削除していません。";
                if (retained is not null)
                {
                    results[entry] = MoveEntryResult(entry, FolderMoveEntryStatus.SourceRetained, retained);
                    continue;
                }
                Guard(token, validateContext);
                DeleteEmptyMoveSource(entry.SourcePath);
                mutated = true;
                results[entry] = MoveEntryResult(entry, FolderMoveEntryStatus.Moved);
                windows?.Forget(entry.SourcePath, true);
                RefreshSourceParents(Path.GetDirectoryName(entry.SourcePath)!);
            }
            return new(plan.Entries.Select(entry => results[entry]), null, false, mutated);

            async Task ValidateEntryAsync(FolderCopyEntry entry)
            {
                Guard(token, validateContext);
                ValidateCallbacks(entry);
                await RequireSourceAsync(entry, budget, token).ConfigureAwait(false);
                // 本文・ADS確認中に入力保護やフィルターが変わっていないことを、namespace検査より先に再確認する。
                ValidateCallbacks(entry);
                RequireMoveSource(entry);
                windows?.RequireChain(entry.SourcePath, true, token, validateContext);
                // 親と一緒に移る子の移動先は、改名前には存在しないため親の単位で照合する。
                if (movePlan.Action(entry) != FolderMoveAction.Carried)
                {
                    ValidateDestinationChain(entry.DestinationPath, plan.DestinationRoot, destinationState,
                        token, destinationGuard, validateContext);
                    windows?.RequireChain(entry.DestinationPath, false, token, validateContext);
                }
                if (!Volume(entry.SourcePath).Equals(DestinationVolume(entry), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("別ボリュームへの移動はできません。コピーと削除への切替は行いません。");
                Guard(token, validateContext);
            }

            void ValidateCallbacks(FolderCopyEntry entry)
            {
                ValidateMoveCallbackChain(entry.SourcePath, plan.SourceRoot, validateSource, token, validateContext);
                ValidateMoveCallbackChain(entry.DestinationPath, plan.DestinationRoot, destinationGuard, token, validateContext);
            }

            void ValidateReplacedCallbacks(FolderCopyEntry entry)
            {
                foreach (var item in movePlan.Replaced(entry))
                {
                    Guard(token, validateContext);
                    destinationGuard?.Invoke(ReplacedPath(entry.DestinationPath, item.RelativePath));
                }
            }

            void RequireMoveSource(FolderCopyEntry entry)
            {
                Guard(token, validateContext);
                RequireSourceSnapshot(entry.SourcePath,
                    sourceState.TryGetValue(entry.SourcePath, out var own) ? own : entry.Source);
                if (entry.Kind == DirectoryEntryKind.Directory) RequireMembership(entry.SourcePath, entry.Children, token);
                for (var parent = Path.GetDirectoryName(entry.SourcePath); parent is not null; parent = Path.GetDirectoryName(parent))
                    if (sourceState.TryGetValue(parent, out var expected)) RequireSourceSnapshot(parent, expected);
                    else RejectLinks(parent);
                Guard(token, validateContext);
            }

            async Task ReplaceAsync(FolderCopyEntry entry)
            {
                var items = movePlan.Replaced(entry);
                var destination = entry.DestinationPath;
                var retired = Path.Combine(Path.GetDirectoryName(destination)!, MoveRetiredPrefix + Guid.NewGuid().ToString("N") + ".tmp");
                destinationGuard?.Invoke(retired);
                RejectLinks(retired);
                MoveStageObserver?.Invoke("beforeRetire", destination);
                Guard(token, validateContext);
                RenameMoveFile(destination, retired);
                mutated = true;
                // ここから改名の完了まではcallbackも取消も受け付けない。途中で止めると移動先が退避名のまま残る。
                try
                {
                    MoveStageObserver?.Invoke("retired", retired);
                    await RequireReplacedAsync(retired, items, plan.Limits, budget, CancellationToken.None).ConfigureAwait(false);
                    MoveStageObserver?.Invoke("beforeReplaceRename", retired);
                    RenameMoveFile(entry.SourcePath, destination);
                }
                catch (Exception exception) when (IsCopyFailure(exception))
                {
                    try
                    {
                        MoveStageObserver?.Invoke("beforeRestore", retired);
                        RenameMoveFile(retired, destination);
                    }
                    catch (Exception restore) when (IsCopyFailure(restore))
                    {
                        var reason = $"{exception.Message} 退避した移動先を戻せませんでした。内容は次の場所に残っています: {retired}";
                        results[entry] = MoveEntryResult(entry, FolderMoveEntryStatus.Failed, reason) with { RetiredPath = retired };
                        throw new IOException(reason, restore);
                    }
                    throw;
                }
                RecordMoved(entry, true);
                try
                {
                    MoveStageObserver?.Invoke("beforeDeleteRetired", retired);
                    DeleteReplacedDestination(retired, items[0].Snapshot.Kind, plan.Limits.MaximumEntries);
                }
                catch (Exception exception) when (IsCopyFailure(exception))
                {
                    var reason = $"移動は完了しましたが、置き換えた古い移動先を削除できませんでした: {retired} ({exception.Message})";
                    results[entry] = results[entry] with { RetiredPath = retired };
                    throw new IOException(reason, exception);
                }
            }

            void RecordMoved(FolderCopyEntry unit, bool replaced)
            {
                foreach (var member in members[unit])
                    results[member] = MoveEntryResult(member, FolderMoveEntryStatus.Moved) with
                    {
                        Overwritten = replaced && ReferenceEquals(member, unit)
                    };
            }

            void EnsureParent(string path)
            {
                var missing = new Stack<string>();
                for (var directory = path; directory is not null && ReadSnapshot(directory) is null; directory = Path.GetDirectoryName(directory))
                    missing.Push(directory);
                while (missing.TryPop(out var directory))
                {
                    Guard(token, validateContext);
                    ValidateDestinationChain(directory, plan.DestinationRoot, destinationState, token, destinationGuard, validateContext);
                    windows?.RequireChain(directory, false, token, validateContext);
                    Guard(token, validateContext);
                    Directory.CreateDirectory(directory);
                    mutated = true;
                    destinationState[directory] = ReadSnapshot(directory);
                    RefreshDestinationParents(directory);
                }
            }

            // 自分の改名で変化した親mtimeだけを追跡する。他の属性の変化は拒否する。
            void RefreshSourceParents(string directory)
            {
                windows?.RefreshParents(directory, true);
                for (var parent = directory; parent is not null; parent = Path.GetDirectoryName(parent))
                    if (sourceState.TryGetValue(parent, out var expected)) sourceState[parent] = RequireOnlyMtimeChanged(parent, expected);
            }

            void RefreshDestinationParents(string child)
            {
                windows?.RefreshParents(Path.GetDirectoryName(child)!, false);
                for (var parent = Path.GetDirectoryName(child); parent is not null; parent = Path.GetDirectoryName(parent))
                    if (destinationState.TryGetValue(parent, out var expected) && expected is not null)
                        destinationState[parent] = RequireOnlyMtimeChanged(parent, expected);
            }
        }
        catch (Exception exception) when (IsCopyFailure(exception))
        {
            var cancelled = exception is OperationCanceledException;
            current ??= plan.Entries.FirstOrDefault();
            if (current is not null)
                if (!results.TryGetValue(current, out var existing))
                    results[current] = MoveEntryResult(current,
                        cancelled ? FolderMoveEntryStatus.Cancelled : FolderMoveEntryStatus.Failed, exception.Message);
                else if (existing.Reason is null) results[current] = existing with { Reason = exception.Message };
            return new(plan.Entries.Select(entry => results.TryGetValue(entry, out var result)
                    ? result : MoveEntryResult(entry, FolderMoveEntryStatus.NotExecuted, exception.Message)),
                exception.Message, cancelled, mutated);
        }
    }

    private static FolderMoveEntryResult MoveEntryResult(FolderCopyEntry entry,
        FolderMoveEntryStatus status, string? reason = null) =>
        new(entry.RelativePath, entry.SourcePath, entry.DestinationPath, status, reason);

    private static FolderCopySnapshot RequireOnlyMtimeChanged(string path, FolderCopySnapshot expected)
    {
        var actual = ReadSnapshot(path) ?? throw new IOException($"移動後に親ディレクトリが不在になりました: {path}");
        if ((actual with { LastWriteTimeUtc = expected.LastWriteTimeUtc }) != expected)
            throw new IOException($"移動後に親ディレクトリの属性が変わっています: {path}");
        return actual;
    }

    private static void ValidateMoveCallbackChain(string path, string root, Action<string>? validate,
        CancellationToken token, Action? context)
    {
        for (var current = path; current is not null && SameOrInside(current, root); current = Path.GetDirectoryName(current))
        {
            Guard(token, context);
            validate?.Invoke(current);
        }
        Guard(token, context);
    }

    private static void DeleteEmptyMoveSource(string path)
    {
        RejectLinks(path);
        var attributes = File.GetAttributes(path);
        var readOnly = OperatingSystem.IsWindows() && (attributes & FileAttributes.ReadOnly) != 0;
        if (readOnly) File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        try { Directory.Delete(path, recursive: false); }
        catch when (readOnly && Directory.Exists(path))
        {
            File.SetAttributes(path, attributes);
            throw;
        }
    }

    private static string Volume(string path) => MoveVolumeObserver?.Invoke(path) ?? MoveVolume(path);

    private static string DestinationVolume(FolderCopyEntry entry)
    {
        // 親が未作成なら、作成先になる最も近い既存ディレクトリで照合する。
        var anchor = Path.GetDirectoryName(entry.DestinationPath)!;
        while (!Directory.Exists(anchor)) anchor = Path.GetDirectoryName(anchor)!;
        return Volume(anchor);
    }

    private sealed class MoveWindowsState
    {
        private readonly FolderCopyPlan _plan;
        private readonly CopyBudget _budget;
        private readonly Dictionary<string, ulong> _writeTimes = new(PathComparer);
        private readonly Dictionary<string, FolderCopyWindowsMetadata> _source, _destination;
        internal MoveWindowsState(FolderCopyPlan plan, CopyBudget budget)
        {
            _plan = plan;
            _budget = budget;
            _source = plan.SourceWindowsMetadata.ToDictionary(pair => pair.Key, pair => pair.Value, PathComparer);
            _destination = plan.DestinationWindowsMetadata.ToDictionary(pair => pair.Key, pair => pair.Value, PathComparer);
            foreach (var pair in plan.SourceWindowsMetadata.Concat(plan.DestinationWindowsMetadata))
                _writeTimes.TryAdd(pair.Key, pair.Value.LastWriteTime);
        }

        internal void RequireChain(string path, bool source, CancellationToken token, Action? context)
        {
            var root = source ? _plan.SourceRoot : _plan.DestinationRoot;
            var metadata = source ? _source : _destination;
            for (var current = path; current is not null; current = Path.GetDirectoryName(current))
                if (metadata.TryGetValue(current, out var expected))
                {
                    Guard(token, context);
                    if (SameOrInside(current, root))
                        FolderCopyWindowsMetadata.RequireUnchanged(current, expected, _writeTimes[current], _budget, token);
                    else RequirePreparedWindowsPath(current, root, expected, _budget, token, context);
                }
            Guard(token, context);
        }

        internal void RefreshParents(string path, bool source)
        {
            var root = source ? _plan.SourceRoot : _plan.DestinationRoot;
            var metadata = source ? _source : _destination;
            for (var current = path; current is not null && SameOrInside(current, root); current = Path.GetDirectoryName(current))
                if (metadata.TryGetValue(current, out var expected))
                    _writeTimes[current] = FolderCopyWindowsMetadata.RefreshOwnedParentMtime(current,
                        expected, _writeTimes[current], _budget, CancellationToken.None);
        }

        /// <summary>改名・削除で無くなった、または入れ替わったパスを照合対象から外す。</summary>
        internal void Forget(string path, bool source)
        {
            var metadata = source ? _source : _destination;
            var prefix = path + Path.DirectorySeparatorChar;
            foreach (var key in metadata.Keys.Where(key => key.Equals(path, PathComparison)
                         || key.StartsWith(prefix, PathComparison)).ToArray())
                metadata.Remove(key);
        }
    }
}
