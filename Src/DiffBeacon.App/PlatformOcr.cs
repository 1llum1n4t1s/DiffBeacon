using System.Runtime.InteropServices;

namespace DiffBeacon.App;

/// <summary>
/// 画像の文字認識。Windows ではプロセス内の Windows.Media.Ocr、macOS では同梱の Vision シム、
/// どちらも使えないときは外部コマンドの JSON を使う。
/// </summary>
internal static class PlatformOcr
{
    /// <summary>自己検証が、プロセスを起動せず画像ビューの経路を通すために使う。通常は null。</summary>
    internal static Func<string, string?, CancellationToken, Task<string>>? TestRecognize { get; set; }

    /// <summary>認識する。プラットフォームの実装が無ければ外部コマンド、それも無ければ理由を出して失敗する。</summary>
    internal static async Task<string> RecognizeAsync(string imagePath, string? externalCommand, CancellationToken cancellationToken)
    {
        if (TestRecognize is not null) return await TestRecognize(imagePath, externalCommand, cancellationToken);
#if DIFFBEACON_WINDOWS_OCR
        var windows = await WindowsMediaOcr.TryRecognizeAsync(imagePath, cancellationToken);
        if (windows is not null) return windows;
#endif
        if (OperatingSystem.IsMacOS() && MacIntegration.TryRecognize(imagePath, out var text, out _)) return text;
        if (!string.IsNullOrWhiteSpace(externalCommand))
        {
            var stdout = await RunExternalAsync(externalCommand, imagePath, cancellationToken);
            return ExternalOcr.ReadResponse(stdout);
        }
        throw new InvalidOperationException(ExternalOcr.Availability);
    }

    /// <summary>画像パスは空白を含んでも1つの引数として渡す。</summary>
    internal static System.Diagnostics.ProcessStartInfo CreateStartInfo(string command, string imagePath)
    {
        var start = new System.Diagnostics.ProcessStartInfo(command)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
        };
        start.ArgumentList.Add(imagePath);
        return start;
    }

    private static async Task<string> RunExternalAsync(string command, string imagePath, CancellationToken cancellationToken)
    {
        using var process = System.Diagnostics.Process.Start(CreateStartInfo(command, imagePath)) ?? throw new InvalidOperationException("OCR コマンドを起動できません。");
        try
        {
            // 標準エラーも読み続けないと、出力が多いコマンドが書き込みで止まる。
            var errors = process.StandardError.ReadToEndAsync(cancellationToken);
            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            await errors;
            if (process.ExitCode != 0) throw new InvalidOperationException("OCR コマンドが失敗しました。");
            return output;
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
            {
                // 終了済み・子孫を止められない場合も、呼び出し元へはキャンセルとして返す。
                System.Diagnostics.Debug.WriteLine(e.Message);
            }
            throw;
        }
    }
}

/// <summary>macOS の libdiffbeacon-mac.dylib。発行物の横に無い開発実行では何もしない。</summary>
internal static class MacIntegration
{
    private const string Library = "diffbeacon-mac";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PathsCallback(IntPtr paths);

    private static PathsCallback? _serviceCallback;

    private static void OnServicePaths(IntPtr paths)
    {
        var text = Marshal.PtrToStringUTF8(paths);
        if (string.IsNullOrWhiteSpace(text)) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => PendingPaths = text);
    }

    /// <summary>サービスが渡したパス。ウィンドウが次の比較に使う。</summary>
    internal static string? PendingPaths { get; private set; }

    [DllImport(Library, EntryPoint = "db_ocr_file")]
    private static extern int RecognizeFile(IntPtr path, IntPtr output, int outputLength, IntPtr error, int errorLength);

    /// <summary>Finder サービスを受け取る。ライブラリが無い、NSApp が無い、登録に失敗したときはアプリを止めない。</summary>
    internal static bool TryInstallServices()
    {
        if (!OperatingSystem.IsMacOS()) return false;
        try
        {
            var library = Path.Combine(AppContext.BaseDirectory, "libdiffbeacon-mac.dylib");
            if (!File.Exists(library) || !NativeLibrary.TryLoad(library, out var handle)) return false;
            var export = NativeLibrary.GetExport(handle, "db_install_services");
            var install = Marshal.GetDelegateForFunctionPointer<PathsCallbackInstaller>(export);
            _serviceCallback ??= OnServicePaths;
            install(_serviceCallback);
            return true;
        }
        catch (Exception) { return false; }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PathsCallbackInstaller(PathsCallback callback);

    /// <summary>Vision で読む。シムが無ければ false。</summary>
    internal static bool TryRecognize(string imagePath, out string text, out string error)
    {
        text = "";
        error = "";
        if (!OperatingSystem.IsMacOS()) return false;
        var path = Marshal.StringToCoTaskMemUTF8(imagePath);
        var output = Marshal.AllocHGlobal(64 * 1024);
        var errors = Marshal.AllocHGlobal(1024);
        try
        {
            var code = RecognizeFile(path, output, 64 * 1024, errors, 1024);
            text = Marshal.PtrToStringUTF8(output) ?? "";
            error = Marshal.PtrToStringUTF8(errors) ?? "";
            return code == 0;
        }
        catch (DllNotFoundException) { return false; }
        finally
        {
            Marshal.FreeCoTaskMem(path);
            Marshal.FreeHGlobal(output);
            Marshal.FreeHGlobal(errors);
        }
    }
}

#if DIFFBEACON_WINDOWS_OCR
/// <summary>Windows.Media.Ocr。言語パックが無いときは null。</summary>
internal static class WindowsMediaOcr
{
    internal static async Task<string?> TryRecognizeAsync(string imagePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine is null) return null;
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(imagePath);
        using var stream = await file.OpenReadAsync();
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
        var bitmap = await decoder.GetSoftwareBitmapAsync();
        var result = await engine.RecognizeAsync(bitmap);
        cancellationToken.ThrowIfCancellationRequested();
        return result.Text;
    }
}
#endif
