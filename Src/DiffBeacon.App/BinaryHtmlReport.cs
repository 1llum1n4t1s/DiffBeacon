using System.Net;
using System.Text;
using DiffBeacon.Core;

namespace DiffBeacon.App;

/// <summary>バイナリ比較の HTML。差異のある 16 バイト行と、その前後 1 行を出す。</summary>
internal static class BinaryHtmlReport
{
    private const int RowBytes = 16;
    private const int MaximumRows = 2048;

    /// <summary>左右、または左・中央・右のバイト列から HTML を作る。</summary>
    internal static string Create(IReadOnlyList<string> names, IReadOnlyList<byte[]> sides, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(sides);
        if (names.Count != sides.Count || sides.Count is < 2 or > 3)
            throw new ArgumentException("バイナリHTMLは左右、または左・中央・右です。");
        foreach (var side in sides)
        {
            token.ThrowIfCancellationRequested();
            if (side is null) throw new ArgumentException("バイナリHTMLの側がありません。");
            if (side.Length > BinaryEditSession.MaximumFileBytes) throw new InvalidDataException("バイナリHTMLは16 MiBまでです。");
        }
        var length = 0;
        foreach (var side in sides) length = Math.Max(length, side.Length);
        var rows = new List<int>();
        var differenceCount = 0;
        var truncated = false;
        for (var offset = 0; offset < length;)
        {
            token.ThrowIfCancellationRequested();
            var row = offset / RowBytes * RowBytes;
            var differs = false;
            var end = Math.Min(length, row + RowBytes);
            for (var index = row; index < end; index++)
                if (Differs(sides, index)) { differs = true; differenceCount++; }
            if (differs && !truncated)
            {
                AddRow(rows, Math.Max(0, row - RowBytes));
                AddRow(rows, row);
                AddRow(rows, row + RowBytes < length ? row + RowBytes : -1);
                if (rows.Count > MaximumRows) truncated = true;
            }
            offset = end;
        }
        var html = new StringBuilder();
        html.Append("<!doctype html><meta charset=\"utf-8\"><title>バイナリ比較</title>");
        html.Append("<style>mark{background:#efcb05}td,th{font-family:monospace;text-align:left}</style><h1>バイナリ比較</h1><p>");
        for (var side = 0; side < sides.Count; side++)
        {
            if (side > 0) html.Append(" / ");
            html.Append(WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(names[side]) ? SideName(side, sides.Count) : names[side]));
            html.Append(' ').Append(sides[side].Length).Append(" バイト");
        }
        html.Append(" / 差異 ").Append(differenceCount).Append(" バイト</p>");
        if (differenceCount == 0) html.Append("<p>差異はありません。</p>");
        else
        {
            html.Append("<table><tr><th>位置</th>");
            for (var side = 0; side < sides.Count; side++)
            {
                html.Append("<th>");
                html.Append(WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(names[side]) ? SideName(side, sides.Count) : names[side]));
                html.Append("</th>");
            }
            html.Append("</tr>");
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                if (html.Length > ProjectReport.MaximumBytes - 1024) { truncated = true; break; }
                html.Append("<tr><td>").Append(row.ToString("X8")).Append("</td>");
                for (var side = 0; side < sides.Count; side++)
                {
                    html.Append("<td>");
                    for (var index = 0; index < RowBytes && row + index < length; index++)
                    {
                        var offset = row + index;
                        if (index > 0) html.Append(' ');
                        if (offset >= sides[side].Length) html.Append("--");
                        else
                        {
                            var text = sides[side][offset].ToString("X2");
                            if (Differs(sides, offset)) html.Append("<mark>").Append(text).Append("</mark>");
                            else html.Append(text);
                        }
                    }
                    html.Append("</td>");
                }
                html.Append("</tr>");
            }
            html.Append("</table>");
            if (truncated) html.Append("<p>差異が多いため、表示はここまでです。</p>");
        }
        if (html.Length > ProjectReport.MaximumBytes) throw new InvalidDataException("HTMLレポートは32 MiBまでです。");
        return html.ToString();
    }

    /// <summary>同じ位置のバイトが側によって違う、または片側にしか無い。</summary>
    private static bool Differs(IReadOnlyList<byte[]> sides, int offset)
    {
        int? first = null;
        foreach (var side in sides)
        {
            if (offset >= side.Length) return true;
            if (first is null) first = side[offset];
            else if (side[offset] != first) return true;
        }
        return false;
    }

    /// <summary>出す行の先頭位置を、重複なく昇順で足す。</summary>
    private static void AddRow(List<int> rows, int row)
    {
        if (row < 0 || rows.Contains(row)) return;
        rows.Add(row);
    }

    /// <summary>名前が空のときの側の名前。</summary>
    internal static string SideName(int side, int count) => side switch { 0 => "左", 1 when count == 3 => "中央", _ => "右" };
}
