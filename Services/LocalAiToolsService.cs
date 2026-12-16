using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace RustCommandCenter.Services;

public sealed class LocalAiEndpointInfo
{
    public bool IsAvailable { get; set; }
    public string Provider { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public List<string> AvailableModels { get; set; } = new();
}

public sealed class AiBenchmarkResult
{
    public bool Ok { get; set; }
    public string Error { get; set; } = string.Empty;
    public string Provider { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public double TtftMs { get; set; }
    public double TokensPerSec { get; set; }
    public double TotalTimeMs { get; set; }
    public int GeneratedTokens { get; set; }
    public double VramBeforeMb { get; set; }
    public double VramPeakMb { get; set; }
}

public sealed class LocalAiToolsService
{
    private const string LmStudioBaseUrl = "http://127.0.0.1:1234";
    private const string OllamaBaseUrl = "http://127.0.0.1:11434";
    private const int ProbeTimeoutMs = 1500;
    private const int MaxClipboardChars = 12_000;

    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = TimeSpan.FromMinutes(3)
    };

    /// <summary>
    /// Auto-detects an active local OpenAI-compatible LM Studio (1234) or Ollama (11434) server.
    /// </summary>
    public async Task<LocalAiEndpointInfo> DetectLocalEndpointAsync(CancellationToken ct = default)
    {
        var lmStudio = await ProbeOpenAiModelsAsync("LM Studio", LmStudioBaseUrl, ct).ConfigureAwait(false);
        if (lmStudio.IsAvailable)
            return lmStudio;

        var ollamaTags = await ProbeOllamaTagsAsync(ct).ConfigureAwait(false);
        if (ollamaTags.IsAvailable)
            return ollamaTags;

        var ollamaOpenAi = await ProbeOpenAiModelsAsync("Ollama", OllamaBaseUrl, ct).ConfigureAwait(false);
        if (ollamaOpenAi.IsAvailable)
            return ollamaOpenAi;

        return new LocalAiEndpointInfo { IsAvailable = false };
    }

    /// <summary>
    /// Generates a single safe Windows PowerShell / Rust CLI (fd, rg, dust, ouch) command from natural language.
    /// </summary>
    public async Task<(bool Ok, string Command, string Explanation, string Error)> GenerateShellCommandAsync(
        string naturalLanguagePrompt,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(naturalLanguagePrompt))
            return (false, string.Empty, string.Empty, "Komut açıklaması boş olamaz.");

        var endpoint = await DetectLocalEndpointAsync(ct).ConfigureAwait(false);
        if (!endpoint.IsAvailable)
            return (false, string.Empty, string.Empty, "Aktif yerel AI sunucusu bulunamadı (LM Studio :1234 veya Ollama :11434).");

        const string systemPrompt =
            "You are a Windows PowerShell and Rust CLI assistant (tools installed: fd, rg, dust, ouch, bat, eza, zoxide, sd, tokei). " +
            "Return ONLY a JSON object with keys \"command\" and \"explanation\" (Turkish explanation, concise). " +
            "The \"command\" must be a SINGLE safe, non-destructive Windows PowerShell or Rust CLI command. " +
            "Never include destructive commands like rm -rf, format, del /s /q, or registry deletion. " +
            "Do not wrap the JSON in markdown fences.";

        var (ok, raw, error) = await SendChatCompletionAsync(
            endpoint,
            systemPrompt,
            naturalLanguagePrompt.Trim(),
            maxTokens: 256,
            temperature: 0.15,
            ct).ConfigureAwait(false);

        if (!ok)
            return (false, string.Empty, string.Empty, error);

        var (command, explanation) = ParseCommandResponse(raw);
        if (string.IsNullOrWhiteSpace(command))
            return (false, string.Empty, string.Empty, "Model geçerli bir komut üretemedi.");

        return (true, command, explanation, string.Empty);
    }

    /// <summary>
    /// Runs a quick local AI action on clipboard text: "explain_error", "summarize", or "translate_tr".
    /// </summary>
    public async Task<(bool Ok, string Response, string Error)> RunClipboardAiActionAsync(
        string text,
        string actionType,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            return (false, string.Empty, "İşlenecek pano metni boş.");

        var endpoint = await DetectLocalEndpointAsync(ct).ConfigureAwait(false);
        if (!endpoint.IsAvailable)
            return (false, string.Empty, "Aktif yerel AI sunucusu bulunamadı (LM Studio :1234 veya Ollama :11434).");

        var clipped = text.Length > MaxClipboardChars
            ? text[..MaxClipboardChars] + "\n...[kısaltıldı]"
            : text;

        var systemPrompt = (actionType ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "explain_error" =>
                "Sen kıdemli bir yazılım mühendisisin. Verilen hata mesajını veya stack trace'i Türkçe olarak kısa ve net açıkla, kök nedeni ve uygulanabilir çözüm adımlarını madde madde yaz.",
            "summarize" =>
                "Verilen metni Türkçe olarak özlü, maddeli ve anlaşılır biçimde özetle. Gereksiz tekrar ekleme.",
            "translate_tr" =>
                "Verilen metni doğal, akıcı ve teknik doğruluğu koruyarak Türkçeye çevir. Kod bloklarını ve teknik terimleri bozmadan koru.",
            _ =>
                "Verilen metni Türkçe olarak analiz et ve yardımcı bir yanıt üret."
        };

        return await SendChatCompletionAsync(
            endpoint,
            systemPrompt,
            clipped,
            maxTokens: 700,
            temperature: 0.25,
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Benchmarks the active local LLM via streaming /v1/chat/completions while monitoring GPU VRAM.
    /// </summary>
    public async Task<AiBenchmarkResult> RunModelBenchmarkAsync(
        SystemMonitorService monitor,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(monitor);

        var endpoint = await DetectLocalEndpointAsync(ct).ConfigureAwait(false);
        if (!endpoint.IsAvailable)
        {
            return new AiBenchmarkResult
            {
                Ok = false,
                Error = "Aktif yerel AI sunucusu bulunamadı (LM Studio :1234 veya Ollama :11434)."
            };
        }

        double vramBefore = 0;
        double vramPeak = 0;

        try
        {
            var initialSnap = await monitor.CollectAsync(ct).ConfigureAwait(false);
            vramBefore = initialSnap.Gpu.VramUsedMb;
            vramPeak = vramBefore;
        }
        catch
        {
            // Continue benchmark even if GPU telemetry is unavailable
        }

        using var vramCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var vramTask = Task.Run(async () =>
        {
            while (!vramCts.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(250, vramCts.Token).ConfigureAwait(false);
                    var snap = await monitor.CollectAsync(vramCts.Token).ConfigureAwait(false);
                    if (snap.Gpu.VramUsedMb > vramPeak)
                        vramPeak = snap.Gpu.VramUsedMb;
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Ignore transient telemetry errors
                }
            }
        }, CancellationToken.None);

        try
        {
            var payload = new
            {
                model = endpoint.ModelName,
                stream = true,
                temperature = 0.2,
                max_tokens = 160,
                messages = new[]
                {
                    new { role = "system", content = "You are a concise technical assistant." },
                    new { role = "user", content = "Explain in one clear technical paragraph how Rust ownership and borrowing prevent data races at compile time." }
                }
            };

            var url = $"{endpoint.BaseUrl.TrimEnd('/')}/v1/chat/completions";
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };

            var sw = Stopwatch.StartNew();
            using var resp = await SharedHttpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                return new AiBenchmarkResult
                {
                    Ok = false,
                    Provider = endpoint.Provider,
                    ModelName = endpoint.ModelName,
                    VramBeforeMb = vramBefore,
                    VramPeakMb = vramPeak,
                    Error = $"HTTP {(int)resp.StatusCode}: {Truncate(body, 220)}"
                };
            }

            double? ttftMs = null;
            int chunkCount = 0;
            int? reportedCompletionTokens = null;
            var fullText = new StringBuilder();

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);

            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                    break;

                var trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed) || !trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    continue;

                var data = trimmed[5..].Trim();
                if (data == "[DONE]")
                    break;

                try
                {
                    using var doc = JsonDocument.Parse(data);
                    var root = doc.RootElement;

                    if (root.TryGetProperty("usage", out var usageEl) &&
                        usageEl.ValueKind == JsonValueKind.Object &&
                        usageEl.TryGetProperty("completion_tokens", out var ctEl) &&
                        ctEl.TryGetInt32(out var ctVal) &&
                        ctVal > 0)
                    {
                        reportedCompletionTokens = ctVal;
                    }

                    if (root.TryGetProperty("choices", out var choices) &&
                        choices.ValueKind == JsonValueKind.Array &&
                        choices.GetArrayLength() > 0)
                    {
                        var choice = choices[0];
                        if (choice.TryGetProperty("delta", out var delta) &&
                            delta.TryGetProperty("content", out var contentEl) &&
                            contentEl.ValueKind == JsonValueKind.String)
                        {
                            var piece = contentEl.GetString();
                            if (!string.IsNullOrEmpty(piece))
                            {
                                ttftMs ??= sw.Elapsed.TotalMilliseconds;
                                chunkCount++;
                                fullText.Append(piece);
                            }
                        }
                    }
                }
                catch
                {
                    // Skip malformed SSE chunks
                }
            }

            sw.Stop();

            vramCts.Cancel();
            try
            {
                await vramTask.ConfigureAwait(false);
            }
            catch
            {
                // Ignore cancellation
            }

            // Final VRAM sample
            try
            {
                var endSnap = await monitor.CollectAsync(CancellationToken.None).ConfigureAwait(false);
                if (endSnap.Gpu.VramUsedMb > vramPeak)
                    vramPeak = endSnap.Gpu.VramUsedMb;
            }
            catch
            {
                // Ignore
            }

            var totalMs = sw.Elapsed.TotalMilliseconds;
            var actualTtft = ttftMs ?? totalMs;
            var generatedTokens = reportedCompletionTokens
                ?? (chunkCount > 0 ? chunkCount : Math.Max(0, fullText.Length / 4));

            var genSeconds = Math.Max(0.001, (totalMs - actualTtft) / 1000.0);
            var tps = generatedTokens > 1
                ? generatedTokens / genSeconds
                : generatedTokens / Math.Max(0.001, totalMs / 1000.0);

            return new AiBenchmarkResult
            {
                Ok = generatedTokens > 0,
                Error = generatedTokens > 0 ? string.Empty : "Model çıktı üretmedi.",
                Provider = endpoint.Provider,
                ModelName = endpoint.ModelName,
                TtftMs = Math.Round(actualTtft, 1),
                TokensPerSec = Math.Round(tps, 2),
                TotalTimeMs = Math.Round(totalMs, 1),
                GeneratedTokens = generatedTokens,
                VramBeforeMb = Math.Round(vramBefore, 1),
                VramPeakMb = Math.Round(vramPeak, 1)
            };
        }
        catch (OperationCanceledException)
        {
            vramCts.Cancel();
            return new AiBenchmarkResult
            {
                Ok = false,
                Provider = endpoint.Provider,
                ModelName = endpoint.ModelName,
                VramBeforeMb = vramBefore,
                VramPeakMb = vramPeak,
                Error = "Benchmark iptal edildi."
            };
        }
        catch (Exception ex)
        {
            vramCts.Cancel();
            return new AiBenchmarkResult
            {
                Ok = false,
                Provider = endpoint.Provider,
                ModelName = endpoint.ModelName,
                VramBeforeMb = vramBefore,
                VramPeakMb = vramPeak,
                Error = $"Benchmark hatası: {ex.Message}"
            };
        }
    }

    private static async Task<LocalAiEndpointInfo> ProbeOpenAiModelsAsync(
        string provider,
        string baseUrl,
        CancellationToken ct)
    {
        try
        {
            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            probeCts.CancelAfter(ProbeTimeoutMs);

            using var resp = await SharedHttpClient.GetAsync($"{baseUrl}/v1/models", probeCts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return new LocalAiEndpointInfo { IsAvailable = false };

            var json = await resp.Content.ReadAsStringAsync(probeCts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);

            var models = new List<string>();
            if (doc.RootElement.TryGetProperty("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in dataEl.EnumerateArray())
                {
                    if (item.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                    {
                        var id = idEl.GetString();
                        if (!string.IsNullOrWhiteSpace(id))
                            models.Add(id);
                    }
                }
            }

            if (models.Count == 0)
                return new LocalAiEndpointInfo { IsAvailable = false };

            return new LocalAiEndpointInfo
            {
                IsAvailable = true,
                Provider = provider,
                BaseUrl = baseUrl,
                ModelName = models[0],
                AvailableModels = models
            };
        }
        catch
        {
            return new LocalAiEndpointInfo { IsAvailable = false };
        }
    }

    private static async Task<LocalAiEndpointInfo> ProbeOllamaTagsAsync(CancellationToken ct)
    {
        try
        {
            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            probeCts.CancelAfter(ProbeTimeoutMs);

            using var resp = await SharedHttpClient.GetAsync($"{OllamaBaseUrl}/api/tags", probeCts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return new LocalAiEndpointInfo { IsAvailable = false };

            var json = await resp.Content.ReadAsStringAsync(probeCts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);

            var models = new List<string>();
            if (doc.RootElement.TryGetProperty("models", out var modelsEl) && modelsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in modelsEl.EnumerateArray())
                {
                    if (item.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                    {
                        var name = nameEl.GetString();
                        if (!string.IsNullOrWhiteSpace(name))
                            models.Add(name);
                    }
                }
            }

            if (models.Count == 0)
                return new LocalAiEndpointInfo { IsAvailable = false };

            return new LocalAiEndpointInfo
            {
                IsAvailable = true,
                Provider = "Ollama",
                BaseUrl = OllamaBaseUrl,
                ModelName = models[0],
                AvailableModels = models
            };
        }
        catch
        {
            return new LocalAiEndpointInfo { IsAvailable = false };
        }
    }

    private static async Task<(bool Ok, string Content, string Error)> SendChatCompletionAsync(
        LocalAiEndpointInfo endpoint,
        string systemPrompt,
        string userPrompt,
        int maxTokens,
        double temperature,
        CancellationToken ct)
    {
        try
        {
            var payload = new
            {
                model = endpoint.ModelName,
                stream = false,
                temperature,
                max_tokens = maxTokens,
                messages = new[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userPrompt }
                }
            };

            var url = $"{endpoint.BaseUrl.TrimEnd('/')}/v1/chat/completions";
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };

            using var resp = await SharedHttpClient.SendAsync(req, ct).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (!resp.IsSuccessStatusCode)
                return (false, string.Empty, $"HTTP {(int)resp.StatusCode}: {Truncate(body, 220)}");

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0)
            {
                var first = choices[0];
                if (first.TryGetProperty("message", out var msg) &&
                    msg.TryGetProperty("content", out var contentEl) &&
                    contentEl.ValueKind == JsonValueKind.String)
                {
                    var text = contentEl.GetString()?.Trim() ?? string.Empty;
                    return (true, text, string.Empty);
                }
            }

            return (false, string.Empty, "Yerel AI yanıtında içerik bulunamadı.");
        }
        catch (OperationCanceledException)
        {
            return (false, string.Empty, "Yerel AI isteği iptal edildi.");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"Yerel AI bağlantı hatası: {ex.Message}");
        }
    }

    private static (string Command, string Explanation) ParseCommandResponse(string raw)
    {
        var cleaned = StripMarkdownFences(raw);

        // Try extracting JSON object if wrapped in prose
        var startIdx = cleaned.IndexOf('{');
        var endIdx = cleaned.LastIndexOf('}');
        if (startIdx >= 0 && endIdx > startIdx)
        {
            var jsonSlice = cleaned[startIdx..(endIdx + 1)];
            try
            {
                using var doc = JsonDocument.Parse(jsonSlice);
                var cmd = doc.RootElement.TryGetProperty("command", out var cEl) ? cEl.GetString()?.Trim() ?? string.Empty : string.Empty;
                var exp = doc.RootElement.TryGetProperty("explanation", out var eEl) ? eEl.GetString()?.Trim() ?? string.Empty : string.Empty;
                if (!string.IsNullOrWhiteSpace(cmd))
                    return (cmd, exp);
            }
            catch
            {
                // Fall back to line parsing
            }
        }

        // Fallback: take the first non-empty line as the command
        var lines = cleaned.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
            return (string.Empty, string.Empty);

        var firstLine = lines[0].Trim().Trim('`');
        var rest = lines.Length > 1 ? string.Join(" ", lines.Skip(1)).Trim() : string.Empty;
        return (firstLine, rest);
    }

    private static string StripMarkdownFences(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
            return trimmed;

        var firstNewline = trimmed.IndexOf('\n');
        if (firstNewline >= 0)
            trimmed = trimmed[(firstNewline + 1)..];

        var lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
        if (lastFence >= 0)
            trimmed = trimmed[..lastFence];

        return trimmed.Trim();
    }

    private static string Truncate(string s, int maxLen)
        => s.Length <= maxLen ? s : s[..maxLen] + "...";
}
