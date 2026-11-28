using System.Text;

namespace DiffBeacon.Core;

public static class TextDiffer
{
    private sealed record ComparisonSegment(int EndLeft, int EndRight, int ActiveLeftStart,
        int ActiveRightStart, GnuLineMatches Matches);

    public const int MaximumSyncPoints = 256;

    public static DiffResult Compare(string left, string right, ComparisonOptions? options = null,
        CancellationToken cancellationToken = default)
        => CompareCore(left, right, options, null, cancellationToken);

    public static DiffResult CompareWithSourcePaths(string left, string right, TextComparisonSourcePaths sourcePaths,
        ComparisonOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        return CompareCore(left, right, options, null, cancellationToken, sourcePaths: sourcePaths);
    }

    internal static DiffResult CompareWithContext(string left, string right, ComparisonOptions options,
        TextFilterContext context, TablePaneMask leftPane, TablePaneMask rightPane, CancellationToken token)
        => CompareCore(left, right, options, null, token, context, leftPane, rightPane);

    public static DiffResult CompareForPanes(string left, string right, TablePaneMask leftPane,
        TablePaneMask rightPane, ComparisonOptions? options = null, CancellationToken cancellationToken = default)
        => CompareForPanesCore(left, right, leftPane, rightPane, options, cancellationToken, null);

    public static DiffResult CompareForPanesWithSourcePaths(string left, string right, TablePaneMask leftPane,
        TablePaneMask rightPane, TextComparisonSourcePaths sourcePaths, ComparisonOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        return CompareForPanesCore(left, right, leftPane, rightPane, options, cancellationToken, sourcePaths);
    }

    private static DiffResult CompareForPanesCore(string left, string right, TablePaneMask leftPane,
        TablePaneMask rightPane, ComparisonOptions? options, CancellationToken cancellationToken, TextComparisonSourcePaths? sourcePaths)
    {
        if (leftPane is not (TablePaneMask.Left or TablePaneMask.Base or TablePaneMask.Right) ||
            rightPane is not (TablePaneMask.Left or TablePaneMask.Base or TablePaneMask.Right) || leftPane == rightPane)
            throw new ArgumentException("比較する二つの側を左・祖先・右から指定してください。");
        options ??= new();
        return CompareWithContext(left, right, options, new TextFilterContext(options, cancellationToken, sourcePaths),
            leftPane, rightPane, cancellationToken);
    }

    public static (DiffResult BaseLeft, DiffResult BaseRight, DiffResult LeftRight) CompareThree(
        string left, string ancestor, string right, ComparisonOptions? options = null, CancellationToken cancellationToken = default)
        => CompareThreeCore(left, ancestor, right, options, cancellationToken, null);

    public static (DiffResult BaseLeft, DiffResult BaseRight, DiffResult LeftRight) CompareThreeWithSourcePaths(
        string left, string ancestor, string right, TextComparisonSourcePaths sourcePaths,
        ComparisonOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        return CompareThreeCore(left, ancestor, right, options, cancellationToken, sourcePaths);
    }

    private static (DiffResult BaseLeft, DiffResult BaseRight, DiffResult LeftRight) CompareThreeCore(
        string left, string ancestor, string right, ComparisonOptions? options, CancellationToken cancellationToken,
        TextComparisonSourcePaths? sourcePaths)
    {
        options ??= new();
        var context = new TextFilterContext(options, cancellationToken, sourcePaths);
        var baseLeft = CompareWithContext(ancestor, left, options, context, TablePaneMask.Base, TablePaneMask.Left, cancellationToken);
        var baseRight = CompareWithContext(ancestor, right, options, context, TablePaneMask.Base, TablePaneMask.Right, cancellationToken);
        var leftRight = CompareWithContext(left, right, options, context, TablePaneMask.Left, TablePaneMask.Right, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return (baseLeft, baseRight, leftRight);
    }

    public static DiffResult CompareWithSyncPoints(string left, string right,
        IReadOnlyList<TextSyncPoint> syncPoints, ComparisonOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(syncPoints);
        return CompareCore(left, right, options, syncPoints, cancellationToken);
    }

    public static DiffResult CompareWithSyncPointsWithSourcePaths(string left, string right,
        IReadOnlyList<TextSyncPoint> syncPoints, TextComparisonSourcePaths sourcePaths,
        ComparisonOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(syncPoints);
        ArgumentNullException.ThrowIfNull(sourcePaths);
        return CompareCore(left, right, options, syncPoints, cancellationToken, sourcePaths: sourcePaths);
    }

    public static DiffResult CompareWithSyncPointsForPanes(string left, string right,
        IReadOnlyList<TextSyncPoint> syncPoints, TablePaneMask leftPane, TablePaneMask rightPane,
        ComparisonOptions? options = null, CancellationToken cancellationToken = default)
        => CompareWithSyncPointsForPanesCore(left, right, syncPoints, leftPane, rightPane, options, cancellationToken, null);

    public static DiffResult CompareWithSyncPointsForPanesWithSourcePaths(string left, string right,
        IReadOnlyList<TextSyncPoint> syncPoints, TablePaneMask leftPane, TablePaneMask rightPane,
        TextComparisonSourcePaths sourcePaths, ComparisonOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        return CompareWithSyncPointsForPanesCore(left, right, syncPoints, leftPane, rightPane, options, cancellationToken, sourcePaths);
    }

    private static DiffResult CompareWithSyncPointsForPanesCore(string left, string right,
        IReadOnlyList<TextSyncPoint> syncPoints, TablePaneMask leftPane, TablePaneMask rightPane,
        ComparisonOptions? options, CancellationToken cancellationToken, TextComparisonSourcePaths? sourcePaths)
    {
        ArgumentNullException.ThrowIfNull(syncPoints);
        if (leftPane is not (TablePaneMask.Left or TablePaneMask.Base or TablePaneMask.Right) ||
            rightPane is not (TablePaneMask.Left or TablePaneMask.Base or TablePaneMask.Right) || leftPane == rightPane)
            throw new ArgumentException("比較する二つの側を左・祖先・右から指定してください。");
        return CompareCore(left, right, options, syncPoints, cancellationToken, null, leftPane, rightPane, sourcePaths);
    }

    private static DiffResult CompareCore(string left, string right, ComparisonOptions? options,
        IReadOnlyList<TextSyncPoint>? syncPoints, CancellationToken cancellationToken,
        TextFilterContext? filterContext = null, TablePaneMask leftPane = TablePaneMask.Left,
        TablePaneMask rightPane = TablePaneMask.Right, TextComparisonSourcePaths? sourcePaths = null)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        cancellationToken.ThrowIfCancellationRequested();
        options ??= new();
        WordDiffer.ValidateSeparators(options.WordBreakSeparators, nameof(options));
        var a = TextLines.Parse(left, cancellationToken);
        var b = TextLines.Parse(right, cancellationToken);
        var preprocessor = new TextPreprocessor(options, cancellationToken);
        var ignoredPattern = options.CreateIgnoredLineRegex();
        filterContext ??= new TextFilterContext(options, cancellationToken, sourcePaths);
        var preparedA = Prepare(a, options, preprocessor, ignoredPattern, cancellationToken,
            filterContext.Transform(left, a, leftPane));
        var preparedB = Prepare(b, options, preprocessor, ignoredPattern, cancellationToken,
            filterContext.Transform(right, b, rightPane));
        var ignoredA = preparedA.Ignored;
        var ignoredB = preparedB.Ignored;
        var activeA = preparedA.Active;
        var activeB = preparedB.Active;
        var keysA = preparedA.Keys;
        var keysB = preparedB.Keys;
        var comparisonSegments = new List<ComparisonSegment>();
        GnuLineMatches lineMatches;
        if (syncPoints is null || syncPoints.Count == 0)
        {
            lineMatches = GnuLineMatcher.Match(keysA, keysB, a, b, activeA, activeB, options, cancellationToken);
            comparisonSegments.Add(new(a.Count, b.Count, 0, 0, lineMatches));
        }
        else
        {
            if (syncPoints.Count > MaximumSyncPoints)
                throw new ArgumentOutOfRangeException(nameof(syncPoints), $"同期点は{MaximumSyncPoints}個までです。");

            var budget = new GnuLineMatcher.LineBudget(options.MaxFallbackComparisons, cancellationToken);
            var fallback = false;
            string? fallbackReason = null;
            var startA = 0;
            var startB = 0;
            var previousLineA = 0;
            var previousLineB = 0;
            for (var index = 0; index <= syncPoints.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var endA = a.Count;
                var endB = b.Count;
                if (index < syncPoints.Count)
                {
                    var point = syncPoints[index] ?? throw new ArgumentException("同期点がnullです。", nameof(syncPoints));
                    if (point.LeftLineNumber < 1 || point.LeftLineNumber > a.Count
                        || point.RightLineNumber < 1 || point.RightLineNumber > b.Count
                        || point.LeftLineNumber <= previousLineA || point.RightLineNumber <= previousLineB)
                        throw new ArgumentException("同期点は両側の行範囲内で、左右とも前の点より後ろに指定してください。", nameof(syncPoints));
                    previousLineA = point.LeftLineNumber;
                    previousLineB = point.RightLineNumber;
                    endA = point.LeftLineNumber - 1;
                    endB = point.RightLineNumber - 1;
                }

                var activeStartA = LowerBound(activeA, startA);
                var activeEndA = LowerBound(activeA, endA);
                var activeStartB = LowerBound(activeB, startB);
                var activeEndB = LowerBound(activeB, endB);
                var segmentMatches = GnuLineMatcher.Match(
                    keysA[activeStartA..activeEndA], keysB[activeStartB..activeEndB], a, b,
                    activeA[activeStartA..activeEndA], activeB[activeStartB..activeEndB],
                    options, budget, cancellationToken);
                comparisonSegments.Add(new(endA, endB, activeStartA, activeStartB, segmentMatches));
                fallback |= segmentMatches.Fallback;
                fallbackReason ??= segmentMatches.FallbackReason;
                startA = endA;
                startB = endB;
            }
            lineMatches = new([], budget.Used, fallback, fallbackReason);
        }
        var rows = new List<DiffRow>();
        var nextA = 0;
        var nextB = 0;
        var inlineBudget = Math.Clamp(options.MaxFallbackComparisons, 0, 8_000_000);
        var inlineInitialBudget = inlineBudget;
        var inlineFallbackCount = 0;
        void AddRow(int? ai, int? bi, DiffKind kind)
        {
            var row = new DiffRow(ai + 1, bi + 1, ai.HasValue ? a[ai.Value].Content : null,
                bi.HasValue ? b[bi.Value].Content : null, kind)
            {
                IsIgnored = options.LineTransformRules.Count > 0 && kind == DiffKind.Equal &&
                    (ai.HasValue != bi.HasValue || ai.HasValue && bi.HasValue && a[ai.Value].Raw != b[bi.Value].Raw)
            };
            rows.Add(row);
        }
        void AddSegment(int stopA, int stopB)
        {
            while (nextA < stopA || nextB < stopB)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var skipA = nextA < stopA && ignoredA[nextA];
                var skipB = nextB < stopB && ignoredB[nextB];
                if (skipA || skipB)
                {
                    AddRow(skipA ? nextA++ : null, skipB ? nextB++ : null, DiffKind.Equal);
                    continue;
                }
                var ai = nextA < stopA ? nextA++ : (int?)null;
                var bi = nextB < stopB ? nextB++ : (int?)null;
                AddRow(ai, bi, ai.HasValue ? bi.HasValue ? DiffKind.Modified : DiffKind.Deleted : DiffKind.Added);
            }
        }
        foreach (var segment in comparisonSegments)
        {
            foreach (var (ai, bi) in segment.Matches.Pairs)
            {
                var rawA = activeA[segment.ActiveLeftStart + ai];
                var rawB = activeB[segment.ActiveRightStart + bi];
                AddSegment(rawA, rawB);
                AddRow(rawA, rawB, DiffKind.Equal);
                nextA = rawA + 1;
                nextB = rawB + 1;
            }
            AddSegment(segment.EndLeft, segment.EndRight);
            nextA = segment.EndLeft;
            nextB = segment.EndRight;
        }
        var blocks = new List<DiffBlock>();
        var consumedA = 0;
        var consumedB = 0;
        for (var index = 0; index < rows.Count;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (rows[index].Kind == DiffKind.Equal)
            {
                if (rows[index].LeftLineNumber.HasValue) consumedA++;
                if (rows[index++].RightLineNumber.HasValue) consumedB++;
                continue;
            }
            var start = index;
            var beginA = consumedA;
            var beginB = consumedB;
            while (index < rows.Count && rows[index].Kind != DiffKind.Equal)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (rows[index].LeftLineNumber.HasValue) consumedA++;
                if (rows[index++].RightLineNumber.HasValue) consumedB++;
            }
            blocks.Add(new(blocks.Count, start, index - start, beginA, consumedA - beginA,
                beginB, consumedB - beginB));
        }
        var wordOptions = new WordDiffOptions
        {
            CharacterLevel = options.InlineCharacterLevel,
            MatchCase = !options.IgnoreCase, IgnoreNumbers = options.IgnoreNumbers,
            Whitespace = (options.IgnoreWhitespace ? WhitespaceMode.IgnoreAll : options.Whitespace) switch
            {
                WhitespaceMode.IgnoreAll => WordWhitespaceMode.IgnoreAll,
                WhitespaceMode.IgnoreChanges => WordWhitespaceMode.IgnoreChanges,
                _ => WordWhitespaceMode.CompareAll
            },
            Eol = options.CompareLineEndings ? WordEolMode.Strict : WordEolMode.Ignore,
            BreakOnSeparators = options.BreakOnSeparators,
            Separators = options.WordBreakSeparators
        };
        foreach (var block in blocks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var leftBlock = JoinBlock(block, true);
            var rightBlock = JoinBlock(block, false);
            var words = WordDiffer.Compare(leftBlock.Text, rightBlock.Text, wordOptions,
                inlineBudget, cancellationToken);
            inlineBudget -= words.WorkUsed;
            if (words.Fallback)
                for (var row = block.RowStart; row < block.RowStart + block.RowCount; row++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (rows[row].Kind == DiffKind.Modified) inlineFallbackCount++;
                }
            Project(leftBlock.Lines, words, true);
            Project(rightBlock.Lines, words, false);
        }

        // 各側の実在する行を原文終端ごと連結する。ghost は文字も offset も持たない。
        (string Text, List<(int Row, int Start, int Length)> Lines) JoinBlock(DiffBlock block, bool leftSide)
        {
            var text = new StringBuilder();
            var lines = new List<(int Row, int Start, int Length)>();
            for (var row = block.RowStart; row < block.RowStart + block.RowCount; row++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sourceRow = leftSide ? rows[row].LeftLineNumber : rows[row].RightLineNumber;
                if (sourceRow is null) continue;
                var line = (leftSide ? a : b)[sourceRow.Value - 1];
                lines.Add((row, text.Length, line.Content.Length));
                Append(line.Content);
                Append(line.Ending);
            }
            cancellationToken.ThrowIfCancellationRequested();
            return (text.ToString(), lines);

            void Append(string value)
            {
                for (var start = 0; start < value.Length; start += 4096)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    text.Append(value, start, Math.Min(4096, value.Length - start));
                }
            }
        }

        // 単調な原文区間を前向きに走査し、改行を除く Content との交差だけを投影する。
        void Project(List<(int Row, int Start, int Length)> lines, WordDiffResult words, bool leftSide)
        {
            var ranges = new List<WordRange>();
            foreach (var difference in words.Differences)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var range = leftSide ? difference.Left : difference.Right;
                if (range.Length > 0) ranges.Add(range);
            }
            var rangeIndex = 0;
            foreach (var line in lines)
            {
                cancellationToken.ThrowIfCancellationRequested();
                while (rangeIndex < ranges.Count && ranges[rangeIndex].Start + ranges[rangeIndex].Length <= line.Start)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    rangeIndex++;
                }
                if (rows[line.Row].Kind != DiffKind.Modified) continue;
                var spans = new List<InlineSpan>();
                var end = line.Start + line.Length;
                while (rangeIndex < ranges.Count && ranges[rangeIndex].Start < end)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var range = ranges[rangeIndex];
                    var rangeEnd = range.Start + range.Length;
                    var start = Math.Max(line.Start, range.Start);
                    var stop = Math.Min(end, rangeEnd);
                    if (stop > start) spans.Add(new(start - line.Start, stop - start));
                    if (rangeEnd > end) break;
                    rangeIndex++;
                }
                rows[line.Row] = leftSide ? rows[line.Row] with { LeftSpans = spans.AsReadOnly() }
                    : rows[line.Row] with { RightSpans = spans.AsReadOnly() };
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        var result = new DiffResult(left, right, rows, blocks)
        {
            InlineWorkUsed = inlineInitialBudget - inlineBudget, InlineFallbackCount = inlineFallbackCount,
            LineWorkUsed = lineMatches.WorkUsed, LineFallback = lineMatches.Fallback,
            LineFallbackReason = lineMatches.FallbackReason
        };
        // 移動ブロックは本家と同じく、差分が決まってから検出する。無効のときは行を変えない。
        return options.DetectMovedBlocks ? MovedBlockAnalysis.Apply(result, cancellationToken) : result;
    }

    private static int LowerBound(int[] values, int minimum)
    {
        var low = 0;
        var high = values.Length;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (values[middle] < minimum) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    // 通常比較とfolder Fullで、構文状態・無視行・原文座標・終端キーを共用する。
    internal static PreparedText Prepare(IReadOnlyList<TextLine> lines, ComparisonOptions options,
        TextPreprocessor preprocessor, System.Text.RegularExpressions.Regex? ignoredPattern,
        CancellationToken cancellationToken, IReadOnlyList<string>? transformed = null)
    {
        var filtered = preprocessor.Process(lines, transformed);
        var ignored = new bool[lines.Count];
        var active = new List<int>();
        var keys = new List<GnuLineKey>();
        for (var index = 0; index < lines.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = lines[index];
            var content = transformed is null ? line.Content : transformed[index];
            if (ignoredPattern is not null) TextPreprocessor.CheckRegexInput(content);
            ignored[index] = filtered.CommentOnly[index] ||
                (options.IgnoreBlankLines && string.IsNullOrWhiteSpace(content)) ||
                (ignoredPattern?.IsMatch(content) ?? false);
            if (ignored[index]) continue;
            active.Add(index);
            keys.Add(new(filtered.Keys[index], options.CompareLineEndings ? line.Ending : "",
                !options.IgnoreFinalNewLine && index == lines.Count - 1 && line.Ending.Length == 0));
        }
        return new(lines, ignored, active.ToArray(), keys.ToArray());
    }
}
