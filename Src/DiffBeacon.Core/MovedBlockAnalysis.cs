namespace DiffBeacon.Core;

/// <summary>
/// 本家 MovedBlocks.cpp の移動ブロック検出。
/// 変更行の本文が左右に一つずつある行を種にし、前後で本文が一致し相手が変更行である間だけ広げる。
/// </summary>
internal static class MovedBlockAnalysis
{
    /// <summary>移動を行へ印す。種が無ければ同じ結果を返す。</summary>
    internal static DiffResult Apply(DiffResult diff, CancellationToken cancellationToken)
    {
        var rows = diff.Rows.ToArray();
        var groups = new Dictionary<string, (List<int> Left, List<int> Right)>(StringComparer.Ordinal);
        var leftKey = new Dictionary<int, string>();
        var rightKey = new Dictionary<int, string>();
        for (var index = 0; index < rows.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = rows[index];
            if (row.Kind == DiffKind.Equal) continue;
            if (row.LeftLineNumber is int left && row.LeftText is not null)
            {
                leftKey[left] = row.LeftText;
                Add(groups, row.LeftText, left, true);
            }
            if (row.RightLineNumber is int right && row.RightText is not null)
            {
                rightKey[right] = row.RightText;
                Add(groups, row.RightText, right, false);
            }
        }
        var movedLeft = new Dictionary<int, int>();
        var movedRight = new Dictionary<int, int>();
        foreach (var block in diff.Blocks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var leftLines = new List<int>();
            var rightLines = new List<int>();
            for (var row = block.RowStart; row < block.RowStart + block.RowCount; row++)
            {
                if (rows[row].LeftLineNumber is int left) leftLines.Add(left);
                if (rows[row].RightLineNumber is int right) rightLines.Add(right);
            }
            Scan(leftLines, rightLines, true, groups, leftKey, rightKey, movedLeft, movedRight, cancellationToken);
            Scan(leftLines, rightLines, false, groups, leftKey, rightKey, movedLeft, movedRight, cancellationToken);
        }
        if (movedLeft.Count == 0) return diff;
        for (var index = 0; index < rows.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = rows[index];
            int? leftPeer = row.LeftLineNumber is int left && movedLeft.TryGetValue(left, out var toRight) ? toRight : null;
            int? rightPeerLine = row.RightLineNumber is int right && movedRight.TryGetValue(right, out var toLeft) ? toLeft : null;
            if (leftPeer is null && rightPeerLine is null) continue;
            rows[index] = row with { MovedLeftPeer = leftPeer, MovedRightPeer = rightPeerLine };
        }
        return diff with { Rows = rows, MovedSpans = Spans(movedLeft, cancellationToken) };
    }

    /// <summary>等価グループへ、変更行を片側ずつ足す。</summary>
    private static void Add(Dictionary<string, (List<int> Left, List<int> Right)> groups, string key, int line, bool left)
    {
        if (!groups.TryGetValue(key, out var group))
        {
            group = ([], []);
            groups[key] = group;
        }
        (left ? group.Left : group.Right).Add(line);
    }

    /// <summary>一つの差分ブロックを、本家と同じく左から、続いて右から走査する。</summary>
    private static void Scan(List<int> leftLines, List<int> rightLines, bool fromLeft,
        Dictionary<string, (List<int> Left, List<int> Right)> groups, Dictionary<int, string> leftKey, Dictionary<int, string> rightKey,
        Dictionary<int, int> movedLeft, Dictionary<int, int> movedRight, CancellationToken cancellationToken)
    {
        var source = fromLeft ? leftLines : rightLines;
        var keys = fromLeft ? leftKey : rightKey;
        if (source.Count == 0) return;
        var start = 0;
        while (start < source.Count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var at = -1;
            for (var index = start; index < source.Count; index++)
            {
                if (!Perfect(groups, keys[source[index]])) continue;
                at = index;
                break;
            }
            if (at < 0) return;
            var line = source[at];
            var peer = fromLeft ? groups[keys[line]].Right[0] : groups[keys[line]].Left[0];
            var leftLine = fromLeft ? line : peer;
            var rightLine = fromLeft ? peer : line;
            if (movedLeft.ContainsKey(leftLine) || movedRight.ContainsKey(rightLine))
            {
                start = at + 1;
                continue;
            }
            var lowLeft = leftLine;
            var lowRight = rightLine;
            var leftStart = leftLines.Count == 0 ? int.MaxValue : leftLines[0];
            var rightStart = rightLines.Count == 0 ? int.MaxValue : rightLines[0];
            while (leftKey.TryGetValue(lowLeft - 1, out var lowLeftKey) && rightKey.TryGetValue(lowRight - 1, out var lowRightKey)
                && (fromLeft ? lowLeft - 1 >= leftStart : lowRight - 1 >= rightStart)
                && !movedLeft.ContainsKey(lowLeft - 1) && lowLeftKey == lowRightKey)
            {
                lowLeft--;
                lowRight--;
            }
            var highLeft = leftLine;
            var highRight = rightLine;
            var leftEnd = leftLines.Count == 0 ? int.MinValue : leftLines[^1];
            var rightEnd = rightLines.Count == 0 ? int.MinValue : rightLines[^1];
            while (leftKey.TryGetValue(highLeft + 1, out var highLeftKey) && rightKey.TryGetValue(highRight + 1, out var highRightKey)
                && (fromLeft ? highLeft + 1 <= leftEnd : highRight + 1 <= rightEnd)
                && !movedLeft.ContainsKey(highLeft + 1) && highLeftKey == highRightKey)
            {
                highLeft++;
                highRight++;
            }
            for (var offset = 0; offset <= highLeft - lowLeft; offset++)
            {
                movedLeft[lowLeft + offset] = lowRight + offset;
                movedRight[lowRight + offset] = lowLeft + offset;
            }
            var high = fromLeft ? highLeft : highRight;
            var next = source.IndexOf(high);
            start = next < 0 ? source.Count : next + 1;
        }
    }

    /// <summary>本文が左の変更行と右の変更行に一つずつある。</summary>
    private static bool Perfect(Dictionary<string, (List<int> Left, List<int> Right)> groups, string key)
        => groups.TryGetValue(key, out var group) && group.Left.Count == 1 && group.Right.Count == 1;

    /// <summary>連続する移動行を一つの範囲にまとめる。</summary>
    private static MovedSpan[] Spans(Dictionary<int, int> movedLeft, CancellationToken cancellationToken)
    {
        var ordered = movedLeft.OrderBy(pair => pair.Key).ToArray();
        var spans = new List<MovedSpan>();
        var index = 0;
        while (index < ordered.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var left = ordered[index].Key;
            var right = ordered[index].Value;
            var count = 1;
            while (index + count < ordered.Length && ordered[index + count].Key == left + count && ordered[index + count].Value == right + count)
                count++;
            spans.Add(new(left, right, count));
            index += count;
        }
        return spans.ToArray();
    }
}
