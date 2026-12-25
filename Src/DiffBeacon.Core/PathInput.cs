namespace DiffBeacon.Core;

/// <summary>欄へ入力されたパスの前後の空白を取り除く。</summary>
public static class PathInput
{
    public static string Trim(string? text)
    {
        var value = text ?? "";
        var trimmed = value.Trim();
        if (trimmed == value || trimmed.Length > 0 && IsSameFullPath(value, trimmed)) return trimmed;
        // 空白込みの名前で実在する項目は、別のパスへ書き換えない。
        return File.Exists(value) || Directory.Exists(value) ? value : trimmed;
    }

    private static bool IsSameFullPath(string left, string right)
    {
        try { return Path.GetFullPath(left) == Path.GetFullPath(right); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or IOException) { return true; }
    }
}
