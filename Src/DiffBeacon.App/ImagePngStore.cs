using System.Buffers.Binary;
using System.Runtime.InteropServices;
using DiffBeacon.Providers;
using SkiaSharp;

namespace DiffBeacon.App;

// 編集した画素を、PNG・JPEG・WebP・GIF・BMP・TIFF で保存する。TIFF は渡したページをすべて書く。
internal static class ImagePngStore
{
    internal static string ValidateTarget(string output, IEnumerable<string> protectedPaths)
    {
        var target = ValidateLocal(output);
        var extension = Path.GetExtension(target);
        if (!IsSupportedTarget(target))
            throw new ArgumentException("画像編集の保存先は PNG、JPEG、WebP、GIF、BMP、TIFF です。");
        if (!Directory.Exists(Path.GetDirectoryName(target))) throw new DirectoryNotFoundException("画像の保存先フォルダーがありません。");
        if (Directory.Exists(target)) throw new IOException("保存先がディレクトリです。");
        foreach (var source in protectedPaths)
            if (ArchivePaths.SameFile(source, target)) throw new InvalidOperationException("画像の別名保存で入力画像・操作scriptを上書きできません。");
        if (File.Exists(target) && File.GetAttributes(target).HasFlag(FileAttributes.ReadOnly))
            throw new UnauthorizedAccessException("読取り専用の画像出力を上書きできません。");
        return target;
    }

    /// <summary>保存できる拡張子か。</summary>
    internal static bool IsSupportedTarget(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".png", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".webp", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".gif", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase)
            || IsTiffTarget(path);
    }

    /// <summary>保存した形式の表示名。</summary>
    internal static string FormatName(string path)
    {
        var extension = Path.GetExtension(path);
        if (IsTiffTarget(path)) return "TIFF";
        if (extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)) return "JPEG";
        if (extension.Equals(".webp", StringComparison.OrdinalIgnoreCase)) return "WebP";
        if (extension.Equals(".gif", StringComparison.OrdinalIgnoreCase)) return "GIF";
        if (extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase)) return "BMP";
        return "PNG";
    }

    internal static bool IsTiffTarget(string path)
        => Path.GetExtension(path).Equals(".tif", StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(path).Equals(".tiff", StringComparison.OrdinalIgnoreCase);

    internal static string ValidateLocal(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            throw new ArgumentException("ローカルのファイルを指定してください。");
        var full = Path.GetFullPath(path);
        for (var current = full; current is not null; current = Path.GetDirectoryName(current))
        {
            FileSystemInfo item = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (item.LinkTarget is not null || item.Exists && item.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("画像編集のパスにリンクを使用できません。");
        }
        return full;
    }

    internal static async Task<ImageComparisonEngine.Snapshot> SaveAsync(string output, ImageComparisonEngine.DecodedFrame frame,
        IEnumerable<string> protectedPaths, CancellationToken token = default,
        Func<IEnumerable<string>>? currentProtectedPaths = null, Action<string>? outputGuard = null)
    {
        var paths = protectedPaths.ToArray();
        var target = ValidateTarget(output, paths);
        if (frame.Width <= 0 || frame.Height <= 0 || (long)frame.Width * frame.Height > ImageComparisonEngine.MaximumPixels
            || frame.Pixels.LongLength != (long)frame.Width * frame.Height * 4) throw new ArgumentException("保存するBGRA画像が不正です。");
        token.ThrowIfCancellationRequested();
        // 操作状態を描画してから、encoderをUIスレッドの外で実行する。
        await Task.Yield();
        var tiff = IsTiffTarget(target);
        var png = Path.GetExtension(target).Equals(".png", StringComparison.OrdinalIgnoreCase);
        var bytes = await Task.Run(() => Encode(target, [frame], token), token);
        var savedSnapshot = tiff || !png
            ? await ImageComparisonEngine.OpenBytesAsync(bytes, token)
            : new ImageComparisonEngine.Snapshot(bytes, frame.Width, frame.Height, 1);
        await WriteAtomicAsync(target, bytes, paths, token, currentProtectedPaths, outputGuard);
        return savedSnapshot;
    }

    /// <summary>一時ファイルへ書いてから置き換える。</summary>
    private static async Task WriteAtomicAsync(string target, byte[] bytes, IEnumerable<string> protectedPaths, CancellationToken token,
        Func<IEnumerable<string>>? currentProtectedPaths, Action<string>? outputGuard)
    {
        var paths = protectedPaths as string[] ?? protectedPaths.ToArray();
        var exists = File.Exists(target);
        var attributes = exists ? File.GetAttributes(target) : FileAttributes.Normal;
        UnixFileMode? mode = !OperatingSystem.IsWindows() && exists ? File.GetUnixFileMode(target) : null;
        var temporary = Path.Combine(Path.GetDirectoryName(target)!, "." + Path.GetFileName(target) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65_536, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(bytes, token); await stream.FlushAsync(token); stream.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            if (mode.HasValue && !OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, mode.Value);
            if (OperatingSystem.IsWindows() && exists)
            {
                var preserved = attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive | FileAttributes.NotContentIndexed);
                File.SetAttributes(temporary, preserved == 0 ? FileAttributes.Normal : preserved);
            }
            ValidateTarget(target, paths.Concat(currentProtectedPaths?.Invoke() ?? []));
            outputGuard?.Invoke(target);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, target, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    /// <summary>一時 PNG を書く。保存先の親がリンクでも拒まない。本人だけが読めるモードにする。</summary>
    internal static async Task SaveUnprotectedPngAsync(string output, ImageComparisonEngine.DecodedFrame frame, CancellationToken token)
    {
        ValidateFrame(frame);
        token.ThrowIfCancellationRequested();
        var bytes = await Task.Run(() => EncodePng(frame, token), token);
        var directory = Path.GetDirectoryName(output) ?? throw new ArgumentException("一時 PNG のフォルダーがありません。");
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, "." + Path.GetFileName(output) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65_536, FileOptions.Asynchronous))
            {
                await stream.WriteAsync(bytes, token);
                await stream.FlushAsync(token);
            }
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, output, true);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(output, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    /// <summary>複数ページを保存する。TIFF 以外は編集中のページだけをその形式で書く。</summary>
    internal static async Task<ImageComparisonEngine.Snapshot> SavePagesAsync(string output, IReadOnlyList<ImageComparisonEngine.DecodedFrame> frames,
        int editedIndex, IEnumerable<string> protectedPaths, CancellationToken token = default,
        Func<IEnumerable<string>>? currentProtectedPaths = null, Action<string>? outputGuard = null)
    {
        if (frames.Count == 0 || editedIndex < 0 || editedIndex >= frames.Count) throw new ArgumentException("保存するページがありません。");
        var target = ValidateTarget(output, protectedPaths);
        if (!IsTiffTarget(target)) return await SaveAsync(target, frames[editedIndex], protectedPaths, token, currentProtectedPaths, outputGuard);
        foreach (var frame in frames) ValidateFrame(frame);
        token.ThrowIfCancellationRequested();
        await Task.Yield();
        var bytes = await Task.Run(() => EncodeTiff(frames, token), token);
        var savedSnapshot = await ImageComparisonEngine.OpenBytesAsync(bytes, token);
        await WriteAtomicAsync(target, bytes, protectedPaths, token, currentProtectedPaths, outputGuard);
        return savedSnapshot;
    }

    /// <summary>1枚を拡張子の形式で符号化する。</summary>
    private static byte[] Encode(string target, IReadOnlyList<ImageComparisonEngine.DecodedFrame> frames, CancellationToken token)
        => IsTiffTarget(target) ? EncodeTiff(frames, token)
            : Path.GetExtension(target).Equals(".jpg", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(target).Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
                ? EncodeSkia(frames[0], SKEncodedImageFormat.Jpeg, 90, token)
            : Path.GetExtension(target).Equals(".webp", StringComparison.OrdinalIgnoreCase) ? EncodeSkia(frames[0], SKEncodedImageFormat.Webp, 90, token)
            : Path.GetExtension(target).Equals(".gif", StringComparison.OrdinalIgnoreCase) ? EncodeGif(frames[0], token)
            : Path.GetExtension(target).Equals(".bmp", StringComparison.OrdinalIgnoreCase) ? EncodeBmp(frames[0], token)
            : EncodePng(frames[0], token);

    private static byte[] EncodePng(ImageComparisonEngine.DecodedFrame frame, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var pin = GCHandle.Alloc(frame.Pixels, GCHandleType.Pinned);
        try
        {
            using var pixmap = new SKPixmap(new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888,
                SKAlphaType.Unpremul), pin.AddrOfPinnedObject(), checked(frame.Width * 4));
            using var png = pixmap.Encode(SKEncodedImageFormat.Png, 100) ?? throw new InvalidDataException("PNGを作成できません。");
            token.ThrowIfCancellationRequested();
            if (png.Size > ImageComparisonEngine.MaximumFileBytes) throw new InvalidOperationException("保存するPNGが64 MiBを超えます。");
            return png.ToArray();
        }
        finally { pin.Free(); }
    }

    /// <summary>GIF89a。256色以内はその色、それ以上は6段階の216色へ量子化する。</summary>
    private static byte[] EncodeGif(ImageComparisonEngine.DecodedFrame frame, CancellationToken token)
    {
        ValidateFrame(frame);
        var colors = new List<(byte R, byte G, byte B)>();
        var map = new Dictionary<int, byte>();
        var indices = new byte[frame.Width * frame.Height];
        var exact = true;
        for (var i = 0; i < indices.Length; i++)
        {
            if ((i & 0xffff) == 0) token.ThrowIfCancellationRequested();
            var pixel = i * 4;
            var r = frame.Pixels[pixel + 2];
            var g = frame.Pixels[pixel + 1];
            var b = frame.Pixels[pixel];
            var key = (r << 16) | (g << 8) | b;
            if (!map.TryGetValue(key, out var index))
            {
                if (colors.Count == 256) { exact = false; break; }
                index = (byte)colors.Count;
                colors.Add((r, g, b));
                map[key] = index;
            }
            indices[i] = index;
        }
        if (!exact)
        {
            colors.Clear();
            for (var r = 0; r < 6; r++)
                for (var g = 0; g < 6; g++)
                    for (var b = 0; b < 6; b++)
                        colors.Add(((byte)(r * 51), (byte)(g * 51), (byte)(b * 51)));
            for (var i = 0; i < indices.Length; i++)
            {
                if ((i & 0xffff) == 0) token.ThrowIfCancellationRequested();
                var pixel = i * 4;
                indices[i] = (byte)((frame.Pixels[pixel + 2] / 43) * 36 + (frame.Pixels[pixel + 1] / 43) * 6 + frame.Pixels[pixel] / 43);
            }
        }
        var minCodeSize = 2;
        while ((1 << minCodeSize) < Math.Max(colors.Count, 4)) minCodeSize++;
        var tableSize = 1 << minCodeSize;
        var output = new MemoryStream();
        output.Write("GIF89a"u8);
        Write16(output, frame.Width); Write16(output, frame.Height);
        output.WriteByte((byte)(0x80 | ((minCodeSize - 1) << 4) | (minCodeSize - 1)));
        output.WriteByte(0); output.WriteByte(0);
        for (var i = 0; i < tableSize; i++)
        {
            var color = i < colors.Count ? colors[i] : ((byte)0, (byte)0, (byte)0);
            output.WriteByte(color.Item1); output.WriteByte(color.Item2); output.WriteByte(color.Item3);
        }
        output.WriteByte(0x2C);
        Write16(output, 0); Write16(output, 0); Write16(output, frame.Width); Write16(output, frame.Height);
        output.WriteByte(0);
        output.WriteByte((byte)minCodeSize);
        var compressed = GifLzw(indices, minCodeSize, token);
        var cursor = 0;
        while (cursor < compressed.Length)
        {
            var count = Math.Min(255, compressed.Length - cursor);
            output.WriteByte((byte)count);
            output.Write(compressed, cursor, count);
            cursor += count;
        }
        output.WriteByte(0); output.WriteByte(0x3B);
        token.ThrowIfCancellationRequested();
        if (output.Length > ImageComparisonEngine.MaximumFileBytes) throw new InvalidOperationException("保存する画像が64 MiBを超えます。");
        return output.ToArray();
    }

    /// <summary>GIF の LZW。クリア符号から始め、4096 に達したら表を戻す。</summary>
    private static byte[] GifLzw(byte[] indices, int minCodeSize, CancellationToken token)
    {
        var clear = 1 << minCodeSize;
        var end = clear + 1;
        var next = end + 1;
        var size = minCodeSize + 1;
        var table = new Dictionary<(int Prefix, byte Value), int>();
        var bits = new List<byte>();
        var buffer = 0;
        var count = 0;
        void Write(int code)
        {
            buffer |= code << count;
            count += size;
            while (count >= 8)
            {
                bits.Add((byte)buffer);
                buffer >>= 8;
                count -= 8;
            }
        }
        Write(clear);
        if (indices.Length == 0) { Write(end); if (count > 0) bits.Add((byte)buffer); return bits.ToArray(); }
        var prefix = (int)indices[0];
        for (var i = 1; i < indices.Length; i++)
        {
            if ((i & 0xffff) == 0) token.ThrowIfCancellationRequested();
            var value = indices[i];
            if (table.TryGetValue((prefix, value), out var code)) prefix = code;
            else
            {
                Write(prefix);
                if (next < 4096)
                {
                    table[(prefix, value)] = next++;
                    if (next == 1 << size && size < 12) size++;
                }
                else
                {
                    Write(clear);
                    table.Clear();
                    next = end + 1;
                    size = minCodeSize + 1;
                }
                prefix = value;
            }
        }
        Write(prefix); Write(end);
        if (count > 0) bits.Add((byte)buffer);
        return bits.ToArray();
    }

    /// <summary>リトルエンディアンの 16 ビット。</summary>
    private static void Write16(Stream stream, int value)
    {
        stream.WriteByte((byte)value);
        stream.WriteByte((byte)(value >> 8));
    }

    /// <summary>32bit の BMP。行は下から上へ、画素は BGRA のまま書く。</summary>
    private static byte[] EncodeBmp(ImageComparisonEngine.DecodedFrame frame, CancellationToken token)
    {
        ValidateFrame(frame);
        token.ThrowIfCancellationRequested();
        var row = checked(frame.Width * 4);
        var pixels = checked(row * frame.Height);
        var header = 54;
        var total = checked(header + pixels);
        if (total > ImageComparisonEngine.MaximumFileBytes) throw new InvalidOperationException("保存する画像が64 MiBを超えます。");
        var bytes = new byte[total];
        bytes[0] = (byte)'B'; bytes[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(2), total);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(10), header);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(18), frame.Width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(22), frame.Height);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(26), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(28), 32);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(34), pixels);
        for (var y = 0; y < frame.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            frame.Pixels.AsSpan((frame.Height - 1 - y) * row, row).CopyTo(bytes.AsSpan(header + y * row, row));
        }
        return bytes;
    }

    private static byte[] EncodeSkia(ImageComparisonEngine.DecodedFrame frame, SKEncodedImageFormat format, int quality, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ValidateFrame(frame);
        var pin = GCHandle.Alloc(frame.Pixels, GCHandleType.Pinned);
        try
        {
            using var pixmap = new SKPixmap(new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888,
                SKAlphaType.Unpremul), pin.AddrOfPinnedObject(), checked(frame.Width * 4));
            using var encoded = pixmap.Encode(format, quality) ?? throw new InvalidDataException(format + "を作成できません。");
            token.ThrowIfCancellationRequested();
            if (encoded.Size > ImageComparisonEngine.MaximumFileBytes) throw new InvalidOperationException("保存する画像が64 MiBを超えます。");
            return encoded.ToArray();
        }
        finally { pin.Free(); }
    }

    /// <summary>渡したページを順に一つの TIFF へ書く。1ページの配置はこれまでの単ページ TIFF と同じ。</summary>
    private static byte[] EncodeTiff(IReadOnlyList<ImageComparisonEngine.DecodedFrame> frames, CancellationToken token)
    {
        if (frames.Count == 0) throw new ArgumentException("保存するTIFFのページがありません。");
        const int entryCount = 12;
        const int ifdSize = 2 + entryCount * 12 + 4;
        const int bitsSize = 8;
        var ifdAt = new int[frames.Count];
        var bitsAt = new int[frames.Count];
        var pixelsAt = new int[frames.Count];
        var cursor = 8;
        for (var page = 0; page < frames.Count; page++)
        {
            token.ThrowIfCancellationRequested();
            ValidateFrame(frames[page]);
            ifdAt[page] = cursor;
            cursor += ifdSize;
            bitsAt[page] = cursor;
            cursor += bitsSize;
            pixelsAt[page] = cursor;
            cursor += checked(frames[page].Width * frames[page].Height * 4);
        }
        if (cursor > ImageComparisonEngine.MaximumFileBytes) throw new InvalidOperationException("保存するTIFFが64 MiBを超えます。");
        var bytes = new byte[cursor];
        bytes[0] = (byte)'I'; bytes[1] = (byte)'I';
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2, 2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4, 4), (uint)ifdAt[0]);
        for (var page = 0; page < frames.Count; page++)
        {
            var frame = frames[page];
            var ifd = ifdAt[page];
            var pixelByteCount = checked(frame.Width * frame.Height * 4);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(ifd, 2), entryCount);
            WriteIfdEntry(bytes, ifd, 0, 256, 4, 1, checked((uint)frame.Width));
            WriteIfdEntry(bytes, ifd, 1, 257, 4, 1, checked((uint)frame.Height));
            WriteIfdEntry(bytes, ifd, 2, 258, 3, 4, (uint)bitsAt[page]);
            WriteIfdEntry(bytes, ifd, 3, 259, 3, 1, 1);
            WriteIfdEntry(bytes, ifd, 4, 262, 3, 1, 2);
            WriteIfdEntry(bytes, ifd, 5, 273, 4, 1, (uint)pixelsAt[page]);
            WriteIfdEntry(bytes, ifd, 6, 274, 3, 1, 1);
            WriteIfdEntry(bytes, ifd, 7, 277, 3, 1, 4);
            WriteIfdEntry(bytes, ifd, 8, 278, 4, 1, checked((uint)frame.Height));
            WriteIfdEntry(bytes, ifd, 9, 279, 4, 1, checked((uint)pixelByteCount));
            WriteIfdEntry(bytes, ifd, 10, 284, 3, 1, 1);
            WriteIfdEntry(bytes, ifd, 11, 338, 3, 1, 2);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(ifd + 2 + entryCount * 12, 4), page + 1 < frames.Count ? (uint)ifdAt[page + 1] : 0);
            for (var channel = 0; channel < 4; channel++)
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(bitsAt[page] + channel * 2, 2), 8);
            var rowBytes = checked(frame.Width * 4);
            for (var y = 0; y < frame.Height; y++)
            {
                token.ThrowIfCancellationRequested();
                var rowStart = y * rowBytes;
                for (var x = 0; x < frame.Width; x++)
                {
                    if ((x & 0x3fff) == 0) token.ThrowIfCancellationRequested();
                    var source = rowStart + x * 4;
                    var target = pixelsAt[page] + source;
                    bytes[target] = frame.Pixels[source + 2];
                    bytes[target + 1] = frame.Pixels[source + 1];
                    bytes[target + 2] = frame.Pixels[source];
                    bytes[target + 3] = frame.Pixels[source + 3];
                }
            }
        }
        token.ThrowIfCancellationRequested();
        return bytes;
    }

    /// <summary>幅と高さと BGRA の長さが合うか確かめる。</summary>
    private static void ValidateFrame(ImageComparisonEngine.DecodedFrame frame)
    {
        if (frame.Width <= 0 || frame.Height <= 0 || (long)frame.Width * frame.Height > ImageComparisonEngine.MaximumPixels
            || frame.Pixels.LongLength != (long)frame.Width * frame.Height * 4) throw new ArgumentException("保存するBGRA画像が不正です。");
    }

    private static void WriteIfdEntry(byte[] bytes, int ifd, int index, ushort tag, ushort type, uint count, uint value)
    {
        var offset = ifd + 2 + index * 12;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset, 2), tag);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset + 2, 2), type);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset + 4, 4), count);
        if (type == 3 && count == 1)
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset + 8, 2), checked((ushort)value));
        else
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset + 8, 4), value);
    }
}
