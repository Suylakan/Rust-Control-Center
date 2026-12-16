using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace RustCommandCenter.Services;

public sealed class ImagePdfService
{
    private const string DefaultFfmpegPath = @"C:\Program Files\WinGet\Links\ffmpeg.exe";
    private const string DefaultPythonPath = @"C:\Python312\python.exe";
    private const int ProcessTimeoutMs = 120_000;

    private static string ResolveFfmpegPath()
        => File.Exists(DefaultFfmpegPath) ? DefaultFfmpegPath : "ffmpeg";

    private static string ResolvePythonPath()
        => File.Exists(DefaultPythonPath) ? DefaultPythonPath : "python";

    /// <summary>
    /// Compresses/resizes an image and optionally strips all EXIF/GPS/camera metadata using ffmpeg.
    /// </summary>
    public async Task<(bool Ok, long BeforeBytes, long AfterBytes, string OutputPath, string Msg)> CompressAndStripExifAsync(
        string inputPath,
        int maxWidth,
        int quality,
        bool stripExif,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            return (false, 0, 0, string.Empty, "Girdi görseli bulunamadı.");

        try
        {
            var beforeBytes = new FileInfo(inputPath).Length;
            var dir = Path.GetDirectoryName(inputPath) ?? Environment.CurrentDirectory;
            var stem = Path.GetFileNameWithoutExtension(inputPath);
            var ext = Path.GetExtension(inputPath);
            if (string.IsNullOrWhiteSpace(ext))
                ext = ".jpg";

            var suffix = stripExif ? "_clean" : "_compressed";
            var outputPath = GetUniquePath(Path.Combine(dir, $"{stem}{suffix}{ext}"));

            var clampedQuality = Math.Clamp(quality, 1, 100);
            var args = new List<string>
            {
                "-y",
                "-hide_banner",
                "-loglevel",
                "error",
                "-i",
                inputPath
            };

            if (stripExif)
            {
                args.Add("-map_metadata");
                args.Add("-1");
            }

            if (maxWidth > 0)
            {
                args.Add("-vf");
                args.Add($"scale='min(iw,{maxWidth})':-2");
            }

            var lowerExt = ext.ToLowerInvariant();
            if (lowerExt is ".jpg" or ".jpeg")
            {
                // Map 1..100 (higher=better) to ffmpeg JPEG -q:v 31..2 (lower=better)
                var qv = Math.Clamp((int)Math.Round(31.0 - (clampedQuality / 100.0) * 29.0), 2, 31);
                args.Add("-q:v");
                args.Add(qv.ToString(CultureInfo.InvariantCulture));
            }
            else if (lowerExt == ".webp")
            {
                args.Add("-quality");
                args.Add(clampedQuality.ToString(CultureInfo.InvariantCulture));
            }
            else if (lowerExt == ".png")
            {
                var level = Math.Clamp((int)Math.Round((100.0 - clampedQuality) / 10.0), 0, 9);
                args.Add("-compression_level");
                args.Add(level.ToString(CultureInfo.InvariantCulture));
            }

            args.Add(outputPath);

            var (exitCode, _, stderr) = await RunProcessAsync(ResolveFfmpegPath(), args, ct).ConfigureAwait(false);
            if (exitCode != 0 || !File.Exists(outputPath))
            {
                var err = string.IsNullOrWhiteSpace(stderr) ? $"ffmpeg çıkış kodu: {exitCode}" : stderr.Trim();
                return (false, beforeBytes, 0, string.Empty, $"Görsel işleme başarısız: {err}");
            }

            var afterBytes = new FileInfo(outputPath).Length;
            var savedPct = beforeBytes > 0 ? ((beforeBytes - afterBytes) / (double)beforeBytes) * 100.0 : 0.0;
            var exifTag = stripExif ? " • EXIF temizlendi" : string.Empty;
            var msg = $"{FormatBytes(beforeBytes)} → {FormatBytes(afterBytes)} ({savedPct:+0.0;-0.0;0.0}% tasarruf){exifTag}";
            return (true, beforeBytes, afterBytes, outputPath, msg);
        }
        catch (OperationCanceledException)
        {
            return (false, 0, 0, string.Empty, "Görsel işleme iptal edildi.");
        }
        catch (Exception ex)
        {
            return (false, 0, 0, string.Empty, $"Görsel işleme hatası: {ex.Message}");
        }
    }

    /// <summary>
    /// Merges multiple PDF files into a single output PDF using Python pypdf.
    /// </summary>
    public async Task<(bool Ok, string OutputPath, string Msg)> MergePdfsAsync(
        IEnumerable<string> inputPaths,
        string outputPath,
        CancellationToken ct = default)
    {
        var files = inputPaths?
            .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
            .ToList() ?? new List<string>();

        if (files.Count < 2)
            return (false, string.Empty, "Birleştirme için en az 2 geçerli PDF dosyası gereklidir.");

        if (string.IsNullOrWhiteSpace(outputPath))
            return (false, string.Empty, "Geçerli bir çıktı PDF yolu belirtilmelidir.");

        const string script = @"
import sys, json
from pypdf import PdfWriter

out_path = sys.argv[1]
inputs = sys.argv[2:]
writer = PdfWriter()
total_pages = 0
for p in inputs:
    writer.append(p)
total_pages = len(writer.pages)
with open(out_path, 'wb') as f:
    writer.write(f)
print(json.dumps({'pages': total_pages, 'files': len(inputs)}))
";

        try
        {
            var outDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrWhiteSpace(outDir))
                Directory.CreateDirectory(outDir);

            var args = new List<string> { "-c", script, outputPath };
            args.AddRange(files);

            var (exitCode, stdout, stderr) = await RunProcessAsync(ResolvePythonPath(), args, ct).ConfigureAwait(false);
            if (exitCode != 0 || !File.Exists(outputPath))
            {
                var err = string.IsNullOrWhiteSpace(stderr) ? $"pypdf çıkış kodu: {exitCode}" : stderr.Trim();
                return (false, string.Empty, $"PDF birleştirme başarısız: {err}");
            }

            int pageCount = 0;
            try
            {
                using var doc = JsonDocument.Parse(stdout.Trim());
                if (doc.RootElement.TryGetProperty("pages", out var pEl))
                    pageCount = pEl.GetInt32();
            }
            catch
            {
                // Non-fatal metadata parse failure
            }

            var size = new FileInfo(outputPath).Length;
            return (true, outputPath, $"{files.Count} PDF birleştirildi ({pageCount} sayfa, {FormatBytes(size)}).");
        }
        catch (OperationCanceledException)
        {
            return (false, string.Empty, "PDF birleştirme iptal edildi.");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"PDF birleştirme hatası: {ex.Message}");
        }
    }

    /// <summary>
    /// Splits a PDF by page range (e.g. "1-3,5" or "all"/empty for individual pages) into outputDir.
    /// </summary>
    public async Task<(bool Ok, List<string> OutputFiles, string Msg)> SplitPdfAsync(
        string inputPath,
        string outputDir,
        string pageRange,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            return (false, new List<string>(), "Girdi PDF dosyası bulunamadı.");

        if (string.IsNullOrWhiteSpace(outputDir))
            return (false, new List<string>(), "Geçerli bir çıktı klasörü belirtilmelidir.");

        const string script = @"
import sys, os, json
from pypdf import PdfReader, PdfWriter

in_path = sys.argv[1]
out_dir = sys.argv[2]
range_spec = (sys.argv[3] if len(sys.argv) > 3 else '').strip()

os.makedirs(out_dir, exist_ok=True)
reader = PdfReader(in_path)
total = len(reader.pages)
stem = os.path.splitext(os.path.basename(in_path))[0]
outputs = []

if not range_spec or range_spec.lower() == 'all':
    for idx in range(total):
        writer = PdfWriter()
        writer.add_page(reader.pages[idx])
        out_file = os.path.join(out_dir, f'{stem}_p{idx + 1}.pdf')
        with open(out_file, 'wb') as f:
            writer.write(f)
        outputs.append(out_file)
else:
    indices = []
    for part in range_spec.split(','):
        part = part.strip()
        if not part:
            continue
        if '-' in part:
            a, b = part.split('-', 1)
            start = max(1, int(a.strip()))
            end = min(total, int(b.strip()))
            if start <= end:
                indices.extend(range(start - 1, end))
        else:
            p = int(part)
            if 1 <= p <= total:
                indices.append(p - 1)
    if not indices:
        raise ValueError(f'Geçersiz sayfa aralığı: {range_spec} (toplam {total} sayfa)')
    writer = PdfWriter()
    for idx in indices:
        writer.add_page(reader.pages[idx])
    safe_tag = range_spec.replace(',', '_').replace(' ', '')
    out_file = os.path.join(out_dir, f'{stem}_pages_{safe_tag}.pdf')
    with open(out_file, 'wb') as f:
        writer.write(f)
    outputs.append(out_file)

print(json.dumps({'outputs': outputs, 'total': total}))
";

        try
        {
            Directory.CreateDirectory(outputDir);
            var args = new List<string> { "-c", script, inputPath, outputDir, pageRange ?? string.Empty };

            var (exitCode, stdout, stderr) = await RunProcessAsync(ResolvePythonPath(), args, ct).ConfigureAwait(false);
            if (exitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(stderr) ? $"pypdf çıkış kodu: {exitCode}" : stderr.Trim();
                return (false, new List<string>(), $"PDF bölme başarısız: {err}");
            }

            var outputs = new List<string>();
            try
            {
                using var doc = JsonDocument.Parse(stdout.Trim());
                if (doc.RootElement.TryGetProperty("outputs", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in arr.EnumerateArray())
                    {
                        var val = item.GetString();
                        if (!string.IsNullOrWhiteSpace(val))
                            outputs.Add(val);
                    }
                }
            }
            catch
            {
                // Ignore JSON parse error
            }

            return (true, outputs, $"{outputs.Count} PDF dosyası oluşturuldu.");
        }
        catch (OperationCanceledException)
        {
            return (false, new List<string>(), "PDF bölme iptal edildi.");
        }
        catch (Exception ex)
        {
            return (false, new List<string>(), $"PDF bölme hatası: {ex.Message}");
        }
    }

    /// <summary>
    /// Compresses PDF content streams and removes identical objects using Python pypdf.
    /// </summary>
    public async Task<(bool Ok, long BeforeBytes, long AfterBytes, string OutputPath, string Msg)> CompressPdfAsync(
        string inputPath,
        string outputPath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            return (false, 0, 0, string.Empty, "Girdi PDF dosyası bulunamadı.");

        if (string.IsNullOrWhiteSpace(outputPath))
            return (false, 0, 0, string.Empty, "Geçerli bir çıktı PDF yolu belirtilmelidir.");

        const string script = @"
import sys
from pypdf import PdfReader, PdfWriter

in_path = sys.argv[1]
out_path = sys.argv[2]

reader = PdfReader(in_path)
writer = PdfWriter()
for page in reader.pages:
    writer.add_page(page)

for page in writer.pages:
    page.compress_content_streams(level=9)

writer.compress_identical_objects(remove_identicals=True, remove_orphans=True)
with open(out_path, 'wb') as f:
    writer.write(f)
";

        try
        {
            var beforeBytes = new FileInfo(inputPath).Length;
            var outDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrWhiteSpace(outDir))
                Directory.CreateDirectory(outDir);

            var args = new List<string> { "-c", script, inputPath, outputPath };
            var (exitCode, _, stderr) = await RunProcessAsync(ResolvePythonPath(), args, ct).ConfigureAwait(false);
            if (exitCode != 0 || !File.Exists(outputPath))
            {
                var err = string.IsNullOrWhiteSpace(stderr) ? $"pypdf çıkış kodu: {exitCode}" : stderr.Trim();
                return (false, beforeBytes, 0, string.Empty, $"PDF sıkıştırma başarısız: {err}");
            }

            var afterBytes = new FileInfo(outputPath).Length;
            var savedPct = beforeBytes > 0 ? ((beforeBytes - afterBytes) / (double)beforeBytes) * 100.0 : 0.0;
            return (true, beforeBytes, afterBytes, outputPath,
                $"{FormatBytes(beforeBytes)} → {FormatBytes(afterBytes)} ({savedPct:+0.0;-0.0;0.0}% tasarruf)");
        }
        catch (OperationCanceledException)
        {
            return (false, 0, 0, string.Empty, "PDF sıkıştırma iptal edildi.");
        }
        catch (Exception ex)
        {
            return (false, 0, 0, string.Empty, $"PDF sıkıştırma hatası: {ex.Message}");
        }
    }

    /// <summary>
    /// Extracts all text from a PDF file using Python pypdf.
    /// </summary>
    public async Task<(bool Ok, string Text, int PageCount, string Msg)> ExtractPdfTextAsync(
        string inputPath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            return (false, string.Empty, 0, "Girdi PDF dosyası bulunamadı.");

        const string script = @"
import sys, json
from pypdf import PdfReader

in_path = sys.argv[1]
reader = PdfReader(in_path)
chunks = []
for i, page in enumerate(reader.pages, start=1):
    txt = page.extract_text() or ''
    chunks.append(f'--- Sayfa {i} ---\n{txt.strip()}')

print(json.dumps({'pages': len(reader.pages), 'text': '\n\n'.join(chunks)}, ensure_ascii=False))
";

        try
        {
            var args = new List<string> { "-c", script, inputPath };
            var (exitCode, stdout, stderr) = await RunProcessAsync(ResolvePythonPath(), args, ct).ConfigureAwait(false);
            if (exitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(stderr) ? $"pypdf çıkış kodu: {exitCode}" : stderr.Trim();
                return (false, string.Empty, 0, $"PDF metin çıkarma başarısız: {err}");
            }

            using var doc = JsonDocument.Parse(stdout.Trim());
            var pages = doc.RootElement.TryGetProperty("pages", out var pEl) ? pEl.GetInt32() : 0;
            var text = doc.RootElement.TryGetProperty("text", out var tEl) ? (tEl.GetString() ?? string.Empty) : string.Empty;

            return (true, text, pages, $"{pages} sayfadan {text.Length} karakter çıkarıldı.");
        }
        catch (OperationCanceledException)
        {
            return (false, string.Empty, 0, "PDF metin çıkarma iptal edildi.");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, 0, $"PDF metin çıkarma hatası: {ex.Message}");
        }
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";

        foreach (var arg in arguments)
            psi.ArgumentList.Add(arg);

        using var proc = new Process { StartInfo = psi };
        if (!proc.Start())
            return (-1, string.Empty, $"İşlem başlatılamadı: {fileName}");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(ProcessTimeoutMs);

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);

        try
        {
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKill(proc);
            throw;
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        return (proc.ExitCode, stdout, stderr);
    }

    private static void TryKill(Process proc)
    {
        try
        {
            if (!proc.HasExited)
                proc.Kill(entireProcessTree: true);
        }
        catch
        {
            // Ignore
        }
    }

    private static string GetUniquePath(string candidate)
    {
        if (!File.Exists(candidate))
            return candidate;

        var dir = Path.GetDirectoryName(candidate) ?? Environment.CurrentDirectory;
        var stem = Path.GetFileNameWithoutExtension(candidate);
        var ext = Path.GetExtension(candidate);

        for (int i = 2; i < 1000; i++)
        {
            var next = Path.Combine(dir, $"{stem}_{i}{ext}");
            if (!File.Exists(next))
                return next;
        }

        return Path.Combine(dir, $"{stem}_{Guid.NewGuid():N}{ext}");
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024 * 1024)
            return $"{bytes / (1024.0 * 1024.0):0.00} MB";
        if (bytes >= 1024)
            return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes} B";
    }
}
