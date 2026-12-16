using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

namespace RustCommandCenter.Services;

public sealed class ScreenCaptureToolsService
{
    private const int OcrTimeoutMs = 20000;

    /// <summary>
    /// Captures the specified screen rectangle to a temporary PNG, runs Windows built-in WinRT OCR,
    /// deletes the temporary file, and returns the recognized text.
    /// </summary>
    public async Task<(bool Ok, string Text, string Error)> CaptureAndOcrAsync(
        Rectangle region,
        CancellationToken ct = default)
    {
        if (region.Width <= 0 || region.Height <= 0)
            return (false, string.Empty, "Geçersiz ekran bölgesi seçildi.");

        var tempPng = Path.Combine(Path.GetTempPath(), $"rcc_ocr_{Guid.NewGuid():N}.png");

        try
        {
            ct.ThrowIfCancellationRequested();

            await Task.Run(() =>
            {
                using var bmp = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(
                        region.Left,
                        region.Top,
                        0,
                        0,
                        region.Size,
                        CopyPixelOperation.SourceCopy);
                }

                bmp.Save(tempPng, ImageFormat.Png);
            }, ct).ConfigureAwait(false);

            return await RunWinRtOcrAsync(tempPng, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return (false, string.Empty, "OCR işlemi iptal edildi.");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"Ekran yakalama/OCR hatası: {ex.Message}");
        }
        finally
        {
            try
            {
                if (File.Exists(tempPng))
                    File.Delete(tempPng);
            }
            catch
            {
                // Ignore temp file cleanup errors
            }
        }
    }

    public static string FormatColorHex(Color color)
        => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    public static string FormatColorRgb(Color color)
        => $"rgb({color.R}, {color.G}, {color.B})";

    private static async Task<(bool Ok, string Text, string Error)> RunWinRtOcrAsync(
        string imagePath,
        CancellationToken ct)
    {
        const string psScript = @"
param([string]$ImgPath)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

Add-Type -AssemblyName System.Runtime.WindowsRuntime

$asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() |
    Where-Object {
        $_.Name -eq 'AsTask' -and
        $_.GetParameters().Count -eq 1 -and
        $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
    })[0]

function Await-WinRt([object]$WinRtTask, [Type]$ResultType) {
    $asTask = $asTaskGeneric.MakeGenericMethod($ResultType)
    $netTask = $asTask.Invoke($null, @($WinRtTask))
    $netTask.Wait(-1) | Out-Null
    return $netTask.Result
}

[void][Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime]
[void][Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics, ContentType=WindowsRuntime]
[void][Windows.Graphics.Imaging.SoftwareBitmap, Windows.Graphics, ContentType=WindowsRuntime]
[void][Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime]
[void][Windows.Media.Ocr.OcrResult, Windows.Foundation, ContentType=WindowsRuntime]
[void][Windows.Globalization.Language, Windows.Globalization, ContentType=WindowsRuntime]

$engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
if ($null -eq $engine) {
    $enLang = New-Object Windows.Globalization.Language('en-US')
    $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage($enLang)
}
if ($null -eq $engine) {
    throw 'Windows OCR motoru oluşturulamadı (dil paketi eksik olabilir).'
}

$file = Await-WinRt ([Windows.Storage.StorageFile]::GetFileFromPathAsync($ImgPath)) ([Windows.Storage.StorageFile])
$stream = Await-WinRt ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
try {
    $decoder = Await-WinRt ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
    $bitmap = Await-WinRt ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
    try {
        $ocrResult = Await-WinRt ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
        if ($ocrResult.Lines -and $ocrResult.Lines.Count -gt 0) {
            ($ocrResult.Lines | ForEach-Object { $_.Text }) -join [Environment]::NewLine
        } else {
            $ocrResult.Text
        }
    } finally {
        $bitmap.Dispose()
    }
} finally {
    $stream.Dispose()
}
";

        var tempScript = Path.Combine(Path.GetTempPath(), $"rcc_ocr_{Guid.NewGuid():N}.ps1");

        try
        {
            await File.WriteAllTextAsync(tempScript, psScript, new UTF8Encoding(false), ct).ConfigureAwait(false);

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-ExecutionPolicy");
            psi.ArgumentList.Add("Bypass");
            psi.ArgumentList.Add("-File");
            psi.ArgumentList.Add(tempScript);
            psi.ArgumentList.Add("-ImgPath");
            psi.ArgumentList.Add(imagePath);

            using var proc = new Process { StartInfo = psi };
            if (!proc.Start())
                return (false, string.Empty, "PowerShell OCR işlemi başlatılamadı.");

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(OcrTimeoutMs);

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);

            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryKillProcess(proc);
                if (ct.IsCancellationRequested)
                    return (false, string.Empty, "OCR işlemi iptal edildi.");
                return (false, string.Empty, "OCR işlemi zaman aşımına uğradı.");
            }

            var stdout = (await stdoutTask.ConfigureAwait(false)).Trim();
            var stderr = (await stderrTask.ConfigureAwait(false)).Trim();

            if (proc.ExitCode != 0)
            {
                var errMsg = string.IsNullOrWhiteSpace(stderr)
                    ? $"OCR çıkış kodu: {proc.ExitCode}"
                    : stderr;
                return (false, string.Empty, errMsg);
            }

            return (true, stdout, string.Empty);
        }
        finally
        {
            try
            {
                if (File.Exists(tempScript))
                    File.Delete(tempScript);
            }
            catch
            {
                // Ignore temp script cleanup errors
            }
        }
    }

    private static void TryKillProcess(Process proc)
    {
        try
        {
            if (!proc.HasExited)
                proc.Kill(entireProcessTree: true);
        }
        catch
        {
            // Ignore kill failures
        }
    }
}
