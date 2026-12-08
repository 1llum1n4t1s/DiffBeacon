using Avalonia.Controls;
using Avalonia.VisualTree;
using DiffBeacon.Core;

namespace DiffBeacon.App;

internal static partial class HeadlessFolderCopyChecks
{
    // Tree行は側の相対表記。"dir/"、"file=hex"、末尾"!r"は読取り専用、"path:name=hex"はADS。
    private sealed class MoveScenario(string name, string[] selected)
    {
        internal string Name { get; } = name;
        internal string[] Selected { get; } = selected;
        internal string[] Source { get; init; } = [];
        internal string[] Destination { get; init; } = [];
        internal string[] Third { get; init; } = [];
        internal string[] AfterSource { get; init; } = [];
        internal string[] AfterDestination { get; init; } = [];
        internal DirectoryCopyDirection Direction { get; init; } = DirectoryCopyDirection.LeftToRight;
        internal bool ThreeWay { get; init; }
        internal bool ShowsConfirmation { get; init; } = true;
        internal bool Accept { get; init; } = true;
        internal bool DestinationReadOnlySide { get; init; }
        internal bool UsesFilter { get; init; }
        /// <summary>nullは実行前の拒否・確認キャンセル。ok / failed / cancelled / retained。</summary>
        internal string? Outcome { get; init; } = "ok";
        internal bool Mutation { get; init; } = true;
        internal string Statuses { get; init; } = "";
        internal Action<MoveContext>? Arrange { get; init; }
    }

    private sealed record MoveContext(ComparisonPane Pane, string Source, string Destination, string Extra,
        Func<ComparisonPane> AddSession, Action<Task> Wait);

    private static void RunMoves(string root, Func<ComparisonPane> addSession, Action<Task> wait, Action closeMessages,
        Action<string, bool> report, Action<string> screenshot, Action<ComparisonPane> activate, Action<string> closeCase,
        Action countConfirmation, List<MoveObservation> observations)
    {
        foreach (var scenario in MoveScenarios())
        {
            var location = Path.Combine(root, "move-" + scenario.Name);
            var extra = Path.Combine(root, "move-extra-" + scenario.Name);
            Directory.CreateDirectory(extra);
            var roots = new Dictionary<DirectorySide, string>
            {
                [DirectorySide.Left] = Path.Combine(location, "left"),
                [DirectorySide.Middle] = Path.Combine(location, "middle"),
                [DirectorySide.Right] = Path.Combine(location, "right")
            };
            var (sourceSide, destinationSide) = DirectorySideMapping.GetSides(scenario.Direction);
            var sides = scenario.ThreeWay ? Enum.GetValues<DirectorySide>() : [DirectorySide.Left, DirectorySide.Right];
            foreach (var side in sides) Directory.CreateDirectory(roots[side]);
            var source = roots[sourceSide];
            var destination = roots[destinationSide];
            string? third = scenario.ThreeWay ? roots[sides.Single(side => side != sourceSide && side != destinationSide)] : null;
            CreateTree(source, scenario.Source);
            CreateTree(destination, scenario.Destination);
            if (third is not null) CreateTree(third, scenario.Third);
            PinTree(location);
            ApplyReadOnly(source, scenario.Source);
            ApplyReadOnly(destination, scenario.Destination);

            var filter = scenario.UsesFilter ? Path.Combine(extra, "rules.flt") : null;
            if (filter is not null) File.WriteAllText(filter, "def: include\n## original\n", new System.Text.UTF8Encoding(false));
            var pane = addSession();
            pane.ApplyProject(new()
            {
                Mode = "Folder", LeftPath = roots[DirectorySide.Left], RightPath = roots[DirectorySide.Right],
                BasePath = scenario.ThreeWay ? roots[DirectorySide.Middle] : "", FileFilterPath = filter ?? "",
                RightReadOnly = scenario.DestinationReadOnlySide
            });
            wait(pane.ComparePathsAsync());
            activate(pane);
            var confirmed = false;
            var warned = false;
            FolderMovePlan? plan = null;
            pane.FolderMovePlanReady = value => plan = value;
            FolderMoveResult? result;
            try
            {
                scenario.Arrange?.Invoke(new(pane, source, destination, extra, addSession, wait));
                activate(pane);
                Dialogs.ConfirmationShown = dialog =>
                {
                    countConfirmation();
                    confirmed = true;
                    warned = dialog.GetVisualDescendants().OfType<TextBlock>()
                        .Any(text => text.Text?.Contains("上書き・置換した移動先は戻せません", StringComparison.Ordinal) == true);
                    Answer(dialog, scenario.Accept);
                };
                Select(pane, scenario.Selected);
                if (scenario.ThreeWay)
                    pane.FolderActionRoot.GetVisualDescendants().OfType<ComboBox>()
                        .Single(combo => combo.Name == "FolderCopyDirection").SelectedIndex = (int)scenario.Direction;
                var button = scenario.ThreeWay ? "選択項目を移動"
                    : scenario.Direction == DirectoryCopyDirection.RightToLeft ? "← 選択項目を移動" : "選択項目を移動 →";
                Click(pane, button);
                if (pane.PendingFolderMove is { } pending) wait(pending); else closeMessages();
                result = pane.LastFolderMoveResult;
                if (scenario.Name is "success" or "right-to-left")
                    report("move restores controls " + scenario.Name, pane.FolderCommandButton(button).IsEnabled && List(pane).IsEnabled);
            }
            finally
            {
                FolderOperations.MoveStageObserver = null;
                FolderOperations.MoveVolumeObserver = null;
            }

            var expected = sides.SelectMany(side =>
            {
                var name = side.ToString().ToLowerInvariant();
                var lines = side == sourceSide ? scenario.AfterSource : side == destinationSide ? scenario.AfterDestination : scenario.Third;
                return lines.Select(line => name + "/" + line).Prepend(name + "/");
            }).Order(StringComparer.Ordinal).ToArray();
            var actual = RenderTree(location);
            var outcome = result is null ? null : result.Cancelled ? "cancelled" : result.Reason is not null ? "failed"
                : result.RetainedCount > 0 ? "retained" : result.Succeeded ? "ok" : "failed";
            var statuses = result is null ? "" : string.Join(";", result.Entries.OrderBy(entry => entry.RelativePath, StringComparer.Ordinal)
                .Select(entry => $"{entry.RelativePath}={entry.Status}{(entry.Overwritten ? "+" : "")}{(entry.RetiredPath is null ? "" : "~")}"));
            report("move disk state " + scenario.Name, actual.SequenceEqual(expected));
            report("move outcome " + scenario.Name, confirmed == scenario.ShowsConfirmation && outcome == scenario.Outcome
                && (result?.MutationOccurred ?? false) == (scenario.Outcome is not null && scenario.Mutation)
                && statuses == scenario.Statuses);
            report("move preserves file times " + scenario.Name, Directory.EnumerateFiles(location, "*", SearchOption.AllDirectories)
                .All(path => File.GetLastWriteTimeUtc(path) == FixedTime));
            if (confirmed && plan is not null)
                report("move warns before replacing " + scenario.Name, warned == (plan.ReplacedDestinationPaths.Count > 0));
            if (outcome is "ok" or "retained")
                report("move summary " + scenario.Name, pane.FolderCopyStatusText.StartsWith(
                    $"移動結果: 移動 {result!.MovedCount} 件", StringComparison.Ordinal));
            if (result?.Entries.Any(entry => entry.RetiredPath is not null) == true)
                report("move shows retired path " + scenario.Name, result.Entries.Where(entry => entry.RetiredPath is not null)
                    .All(entry => pane.FolderCopyStatusText.Contains(entry.RetiredPath!, StringComparison.Ordinal)));
            if (scenario.Name == "directory-whole")
                report("move keeps directory time", Directory.GetLastWriteTimeUtc(Path.Combine(destination, "tree")) == FixedTime);

            observations.Add(new(scenario.Name, confirmed, result is null ? null : new(
                result.Succeeded, result.Cancelled, result.MutationOccurred, result.MovedCount, result.Reason,
                result.Entries.Select(entry => new MoveEntryObservation(entry.RelativePath, entry.Status.ToString(),
                    entry.Reason, entry.Overwritten, entry.RetiredPath)).ToArray())));
            screenshot("folder-move-" + scenario.Name + ".png");
            pane.FolderMovePlanReady = null; pane.FolderMoveExecutionStarting = null; pane.FolderMoveSourceChecking = null;
            pane.FolderMoveDestinationChecking = null; Dialogs.ConfirmationShown = null;
            closeCase("move-" + scenario.Name);
        }
    }

    private static IEnumerable<MoveScenario> MoveScenarios()
    {
        yield return new("success", ["a.bin"])
        { Source = ["a.bin=11"], AfterDestination = ["a.bin=11"], Statuses = "a.bin=Moved" };
        yield return new("right-to-left", ["a.bin"])
        {
            Source = ["a.bin=11"], AfterDestination = ["a.bin=11"], Statuses = "a.bin=Moved",
            Direction = DirectoryCopyDirection.RightToLeft
        };
        yield return new("multiple-success", ["a.bin", "b.bin"])
        {
            Source = ["a.bin=11", "b.bin=22"], AfterDestination = ["a.bin=11", "b.bin=22"],
            Statuses = "a.bin=Moved;b.bin=Moved"
        };
        yield return new("overwrite-file", ["a.bin"])
        { Source = ["a.bin=11"], Destination = ["a.bin=44"], AfterDestination = ["a.bin=11"], Statuses = "a.bin=Moved+" };
        yield return new("merge-directory", ["tree"])
        {
            Source = ["tree/", "tree/leaf.bin=55", "tree/only-source.bin=57", "tree/sub/", "tree/sub/new.bin=58"],
            Destination = ["tree/", "tree/leaf.bin=66", "tree/only-destination.bin=67"],
            AfterDestination = ["tree/", "tree/leaf.bin=55", "tree/only-destination.bin=67", "tree/only-source.bin=57",
                "tree/sub/", "tree/sub/new.bin=58"],
            Statuses = "tree=Moved;tree/leaf.bin=Moved+;tree/only-source.bin=Moved;tree/sub=Moved;tree/sub/new.bin=Moved"
        };
        string[] whole = ["tree/", "tree/empty/", "tree/leaf.bin=55!r", "tree/sub/", "tree/sub/new.bin=58"];
        if (OperatingSystem.IsWindows()) whole = [.. whole, "tree/:dir-stream=A1", "tree/leaf.bin:move-stream=5AA5"];
        yield return new("directory-whole", ["tree"])
        {
            Source = whole, AfterDestination = whole,
            Statuses = "tree=Moved;tree/empty=Moved;tree/leaf.bin=Moved;tree/sub=Moved;tree/sub/new.bin=Moved"
        };
        yield return new("replace-file-with-directory", ["tree"])
        {
            Source = ["tree/", "tree/leaf.bin=55"], Destination = ["tree=66"],
            AfterDestination = ["tree/", "tree/leaf.bin=55"], Statuses = "tree=Moved+;tree/leaf.bin=Moved"
        };
        yield return new("replace-directory-with-file", ["node"])
        {
            Source = ["node=11"], Destination = ["node/", "node/old.bin=66", "node/deep/", "node/deep/older.bin=67"],
            AfterDestination = ["node=11"], Statuses = "node=Moved+"
        };
        yield return new("create-parent", ["tree/leaf.bin"])
        {
            Source = ["tree/", "tree/leaf.bin=55"], AfterSource = ["tree/"],
            AfterDestination = ["tree/", "tree/leaf.bin=55"], Statuses = "tree/leaf.bin=Moved"
        };
        yield return Rejected("reject-readonly-destination", ["a.bin"], ["a.bin=11"], ["a.bin=44!r"]);
        yield return new("reject-readonly-side", ["a.bin"])
        {
            Source = ["a.bin=11"], AfterSource = ["a.bin=11"], DestinationReadOnlySide = true,
            ShowsConfirmation = false, Outcome = null
        };
        yield return Rejected("reject-shared-input", ["a.bin"], ["a.bin=11"], [], context =>
        {
            var shared = context.AddSession();
            var external = Path.Combine(context.Extra, "external.bin");
            File.WriteAllBytes(external, [0x77]);
            shared.ApplyProject(new() { Mode = "Binary", LeftPath = Path.Combine(context.Source, "a.bin"), RightPath = external });
            context.Wait(shared.ComparePathsAsync());
        });
        yield return Rejected("reject-shared-root-inside", ["tree"],
            ["tree/", "tree/inner/", "tree/inner/leaf.bin=55"], [], context =>
        {
            var shared = context.AddSession();
            var external = Path.Combine(context.Extra, "external");
            Directory.CreateDirectory(external);
            shared.ApplyProject(new() { Mode = "Folder", LeftPath = Path.Combine(context.Source, "tree", "inner"), RightPath = external });
            context.Wait(shared.ComparePathsAsync());
        });
        yield return new("cancel-confirmation", ["a.bin"])
        {
            Source = ["a.bin=11"], Destination = ["a.bin=44"], AfterSource = ["a.bin=11"], AfterDestination = ["a.bin=44"],
            Accept = false, Outcome = null
        };
        yield return new("source-changed-after-plan", ["a.bin"])
        {
            Source = ["a.bin=11"], AfterSource = ["a.bin=99"], Outcome = "failed", Mutation = false, Statuses = "a.bin=Failed",
            Arrange = context => context.Pane.FolderMoveExecutionStarting = _ => WriteFixed(Path.Combine(context.Source, "a.bin"), 0x99)
        };
        yield return new("member-added-after-plan", ["tree"])
        {
            Source = ["tree/", "tree/leaf.bin=55"], AfterSource = ["tree/", "tree/late.bin=77", "tree/leaf.bin=55"],
            Outcome = "failed", Mutation = false, Statuses = "tree=Failed;tree/leaf.bin=NotExecuted",
            Arrange = context => context.Pane.FolderMoveExecutionStarting = _ =>
            {
                var tree = Path.Combine(context.Source, "tree");
                WriteFixed(Path.Combine(tree, "late.bin"), 0x77);
                Directory.SetLastWriteTimeUtc(tree, FixedTime);
            }
        };
        yield return new("destination-changed-after-confirmation", ["a.bin"])
        {
            Source = ["a.bin=11"], Destination = ["a.bin=44"], AfterSource = ["a.bin=11"], AfterDestination = ["a.bin=45"],
            Outcome = "failed", Mutation = false, Statuses = "a.bin=Failed",
            Arrange = context => context.Pane.FolderMoveExecutionStarting =
                _ => WriteFixed(Path.Combine(context.Destination, "a.bin"), 0x45)
        };
        yield return Replacing("destination-changed-before-retire", ["a.bin=11"], ["a.bin=45"], "failed", "a.bin=Failed",
            context => FolderOperations.MoveStageObserver = (stage, path) =>
            {
                if (stage == "beforeRetire") WriteFixed(path, 0x45);
            });
        yield return Replacing("replace-rename-failure", ["a.bin=11"], ["a.bin=44"], "failed", "a.bin=Failed",
            _ => FolderOperations.MoveStageObserver = (stage, _) =>
            {
                if (stage == "beforeReplaceRename") throw new IOException("検証用に置換の改名を失敗させます。");
            });
        yield return Replacing("replace-restore-failure", ["a.bin=11"], [".diffbeacon-move-*=44"], "failed", "a.bin=Failed~",
            _ => FolderOperations.MoveStageObserver = (stage, _) =>
            {
                if (stage is "beforeReplaceRename" or "beforeRestore") throw new IOException("検証用に復元を失敗させます。");
            });
        yield return new("replace-delete-failure", ["a.bin", "b.bin"])
        {
            Source = ["a.bin=11", "b.bin=22"], Destination = ["a.bin=44"], AfterSource = ["b.bin=22"],
            AfterDestination = [".diffbeacon-move-*=44", "a.bin=11"], Outcome = "failed",
            Statuses = "a.bin=Moved+~;b.bin=NotExecuted",
            Arrange = _ => FolderOperations.MoveStageObserver = (stage, _) =>
            {
                if (stage == "beforeDeleteRetired") throw new IOException("検証用に退避物の削除を失敗させます。");
            }
        };
        string[] three = ["a.bin=11", "b.bin=22", "c.bin=33"];
        yield return new("partial-second-failure", ["a.bin", "b.bin", "c.bin"])
        {
            Source = three, AfterSource = ["b.bin=22", "c.bin=33"], AfterDestination = ["a.bin=11"], Outcome = "failed",
            Statuses = "a.bin=Moved;b.bin=Failed;c.bin=NotExecuted",
            Arrange = context => context.Pane.FolderMoveSourceChecking = path =>
            {
                if (SamePath(path, Path.Combine(context.Source, "b.bin")) && !File.Exists(Path.Combine(context.Source, "a.bin")))
                    throw new IOException("検証用に2件目の移動を拒否しました。");
            }
        };
        yield return new("partial-cancel-after-first", ["a.bin", "b.bin", "c.bin"])
        {
            Source = three, AfterSource = ["b.bin=22", "c.bin=33"], AfterDestination = ["a.bin=11"], Outcome = "cancelled",
            Statuses = "a.bin=Moved;b.bin=Cancelled;c.bin=NotExecuted",
            Arrange = context => context.Pane.FolderMoveSourceChecking = path =>
            {
                if (SamePath(path, Path.Combine(context.Source, "b.bin")) && !File.Exists(Path.Combine(context.Source, "a.bin")))
                    context.Pane.InvalidateFolderCopy();
            }
        };
        yield return new("cancel-during-merge", ["tree"])
        {
            Source = ["tree/", "tree/a.bin=11", "tree/b.bin=22", "tree/c.bin=33"],
            Destination = ["tree/", "tree/keep.bin=67"],
            AfterSource = ["tree/", "tree/b.bin=22", "tree/c.bin=33"],
            AfterDestination = ["tree/", "tree/a.bin=11", "tree/keep.bin=67"], Outcome = "cancelled",
            Statuses = "tree=NotExecuted;tree/a.bin=Moved;tree/b.bin=Cancelled;tree/c.bin=NotExecuted",
            Arrange = context => context.Pane.FolderMoveSourceChecking = path =>
            {
                if (SamePath(path, Path.Combine(context.Source, "tree", "b.bin"))
                    && !File.Exists(Path.Combine(context.Source, "tree", "a.bin"))) context.Pane.InvalidateFolderCopy();
            }
        };
        yield return new("filter-changed-after-hash", ["a.bin"])
        {
            Source = ["a.bin=11"], AfterSource = ["a.bin=11"], UsesFilter = true, Outcome = "cancelled", Mutation = false,
            Statuses = "a.bin=Cancelled",
            Arrange = context =>
            {
                var checks = 0;
                context.Pane.FolderMoveSourceChecking = path =>
                {
                    if (SamePath(path, Path.Combine(context.Source, "a.bin")) && ++checks == 2)
                        File.WriteAllText(Path.Combine(context.Extra, "rules.flt"), "def: include\n## changed after content check\n",
                            new System.Text.UTF8Encoding(false));
                };
            }
        };
        yield return new("destination-appears-after-plan", ["a.bin"])
        {
            Source = ["a.bin=11"], AfterSource = ["a.bin=11"], AfterDestination = ["a.bin=66"], Outcome = "failed",
            Mutation = false, Statuses = "a.bin=Failed",
            Arrange = context =>
            {
                var checks = 0;
                context.Pane.FolderMoveDestinationChecking = path =>
                {
                    if (SamePath(path, Path.Combine(context.Destination, "a.bin")) && ++checks == 2)
                        WriteFixed(Path.Combine(context.Destination, "a.bin"), 0x66);
                };
            }
        };
        yield return new("source-retained-new-child", ["tree"])
        {
            Source = ["tree/", "tree/leaf.bin=55"], Destination = ["tree/", "tree/keep.bin=67"],
            AfterSource = ["tree/", "tree/late.bin=77"], AfterDestination = ["tree/", "tree/keep.bin=67", "tree/leaf.bin=55"],
            Outcome = "retained", Statuses = "tree=SourceRetained;tree/leaf.bin=Moved",
            Arrange = _ => FolderOperations.MoveStageObserver = (stage, path) =>
            {
                if (stage == "beforeCleanup") WriteFixed(Path.Combine(path, "tree", "late.bin"), 0x77);
            }
        };
        // CIでは別ボリュームを用意できないため、volume識別だけを差し替えて拒否経路を通す。
        yield return new("reject-other-volume", ["a.bin"])
        {
            Source = ["a.bin=11"], AfterSource = ["a.bin=11"], Outcome = "failed", Mutation = false, Statuses = "a.bin=Failed",
            Arrange = context => FolderOperations.MoveVolumeObserver = path =>
                path.StartsWith(context.Destination, StringComparison.OrdinalIgnoreCase) ? "other" : "same"
        };
        if (OperatingSystem.IsWindows())
        {
            yield return new("preserve-alternate-stream", ["a.bin"])
            {
                Source = ["a.bin=11", "a.bin:move-stream=5AA5"], AfterDestination = ["a.bin=11", "a.bin:move-stream=5AA5"],
                Statuses = "a.bin=Moved"
            };
            yield return new("source-retained-directory-stream", ["tree"])
            {
                Source = ["tree/", "tree/:dir-stream=A1", "tree/leaf.bin=55"], Destination = ["tree/"],
                AfterSource = ["tree/", "tree/:dir-stream=A1"], AfterDestination = ["tree/", "tree/leaf.bin=55"],
                Outcome = "retained", Statuses = "tree=SourceRetained;tree/leaf.bin=Moved"
            };
        }
        foreach (var direction in Enum.GetValues<DirectoryCopyDirection>())
            yield return new("threeway-" + direction, ["a.bin"])
            {
                Source = ["a.bin=11"], Third = ["a.bin=77"], AfterDestination = ["a.bin=11"], Statuses = "a.bin=Moved",
                Direction = direction, ThreeWay = true
            };
        yield return new("threeway-directory", ["tree"])
        {
            Source = ["tree/", "tree/leaf.bin=55"], Destination = ["tree/", "tree/old.bin=67"],
            Third = ["tree/", "tree/leaf.bin=77"], AfterDestination = ["tree/", "tree/leaf.bin=55", "tree/old.bin=67"],
            Statuses = "tree=Moved;tree/leaf.bin=Moved", Direction = DirectoryCopyDirection.MiddleToRight, ThreeWay = true
        };
    }

    private static MoveScenario Rejected(string name, string[] selected, string[] source, string[] destination,
        Action<MoveContext>? arrange = null) => new(name, selected)
    {
        Source = source, Destination = destination, AfterSource = source, AfterDestination = destination,
        ShowsConfirmation = false, Outcome = null, Arrange = arrange
    };

    private static MoveScenario Replacing(string name, string[] afterSource, string[] afterDestination, string outcome,
        string statuses, Action<MoveContext> arrange) => new(name, ["a.bin"])
    {
        Source = ["a.bin=11"], Destination = ["a.bin=44"], AfterSource = afterSource, AfterDestination = afterDestination,
        Outcome = outcome, Statuses = statuses, Arrange = arrange
    };

    private static bool SamePath(string actual, string expected) => string.Equals(Path.GetFullPath(actual),
        Path.GetFullPath(expected), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static void WriteFixed(string path, byte value)
    {
        File.WriteAllBytes(path, [value]);
        File.SetLastWriteTimeUtc(path, FixedTime);
    }

    private static void CreateTree(string root, string[] lines)
    {
        // 本文を先に作り、ADSは本体がそろってから付ける。
        foreach (var line in lines.OrderBy(line => line.Contains(':')))
        {
            var text = line.EndsWith("!r", StringComparison.Ordinal) ? line[..^2] : line;
            var parts = text.Split('=');
            var stream = parts[0].Split(':');
            var path = Path.Combine(root, stream[0].TrimEnd('/'));
            if (parts.Length == 1) { Directory.CreateDirectory(path); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(stream.Length == 1 ? path : path + ":" + stream[1], Convert.FromHexString(parts[1]));
        }
    }

    private static void PinTree(string root)
    {
        foreach (var path in Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories).Prepend(root))
            if (Directory.Exists(path)) Directory.SetLastWriteTimeUtc(path, FixedTime);
            else File.SetLastWriteTimeUtc(path, FixedTime);
    }

    private static void ApplyReadOnly(string root, string[] lines)
    {
        foreach (var line in lines.Where(line => line.EndsWith("!r", StringComparison.Ordinal)))
        {
            var path = Path.Combine(root, line[..line.IndexOf('=')]);
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        }
    }

    private static string[] RenderTree(string location)
    {
        var lines = new List<string>();
        foreach (var path in Directory.EnumerateFileSystemEntries(location, "*", SearchOption.AllDirectories))
        {
            var directory = Directory.Exists(path);
            var relative = Path.GetRelativePath(location, path).Replace('\\', '/');
            var name = Path.GetFileName(path);
            if (name.StartsWith(".diffbeacon-move-", StringComparison.Ordinal))
                relative = relative[..^name.Length] + ".diffbeacon-move-*";
            var line = directory ? relative + "/" : relative + "=" + Convert.ToHexString(File.ReadAllBytes(path));
            if (!directory && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0) line += "!r";
            lines.Add(line);
            if (!OperatingSystem.IsWindows()) continue;
            foreach (var stream in new[] { "dir-stream", "move-stream" })
            {
                try { lines.Add($"{relative}{(directory ? "/" : "")}:{stream}={Convert.ToHexString(File.ReadAllBytes(path + ":" + stream))}"); }
                catch (FileNotFoundException) { }
            }
        }
        return lines.Order(StringComparer.Ordinal).ToArray();
    }
}
