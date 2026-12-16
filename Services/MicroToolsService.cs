using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace RustCommandCenter.Services;

public static class MicroToolsService
{
    private const string UpperChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string LowerChars = "abcdefghijklmnopqrstuvwxyz";
    private const string DigitChars = "0123456789";
    private const string SymbolChars = "!@#$%^&*()-_=+[]{};:,.<>?";

    private static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string GeneratePassword(
        int length = 20,
        bool upper = true,
        bool lower = true,
        bool digits = true,
        bool symbols = true)
    {
        if (length <= 0)
            return string.Empty;

        var sets = new List<string>(4);
        if (upper) sets.Add(UpperChars);
        if (lower) sets.Add(LowerChars);
        if (digits) sets.Add(DigitChars);
        if (symbols) sets.Add(SymbolChars);

        if (sets.Count == 0)
            sets.Add(LowerChars);

        var combinedPool = string.Concat(sets);
        var result = new char[length];
        var index = 0;

        // Guarantee at least one character from each enabled set when length allows
        if (length >= sets.Count)
        {
            foreach (var set in sets)
            {
                result[index++] = set[RandomNumberGenerator.GetInt32(set.Length)];
            }
        }

        while (index < length)
        {
            result[index++] = combinedPool[RandomNumberGenerator.GetInt32(combinedPool.Length)];
        }

        // Cryptographic Fisher-Yates shuffle
        for (var i = result.Length - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (result[i], result[j]) = (result[j], result[i]);
        }

        return new string(result);
    }

    public static string GenerateUuid() => Guid.NewGuid().ToString();

    public static (bool Ok, string Output, string Error) FormatJson(string input, bool indented = true)
    {
        if (string.IsNullOrWhiteSpace(input))
            return (false, string.Empty, "JSON girdisi boş olamaz.");

        try
        {
            using var doc = JsonDocument.Parse(input);
            var options = indented ? IndentedJsonOptions : CompactJsonOptions;
            var formatted = JsonSerializer.Serialize(doc.RootElement, options);
            return (true, formatted, string.Empty);
        }
        catch (JsonException ex)
        {
            return (false, string.Empty, $"Geçersiz JSON: {ex.Message}");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"JSON biçimlendirme hatası: {ex.Message}");
        }
    }

    public static string Base64Encode(string input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        return Convert.ToBase64String(Encoding.UTF8.GetBytes(input));
    }

    public static (bool Ok, string Output, string Error) Base64Decode(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return (false, string.Empty, "Base64 girdisi boş olamaz.");

        try
        {
            var bytes = Convert.FromBase64String(input.Trim());
            return (true, Encoding.UTF8.GetString(bytes), string.Empty);
        }
        catch (FormatException ex)
        {
            return (false, string.Empty, $"Geçersiz Base64 verisi: {ex.Message}");
        }
    }

    public static string UrlEncode(string input) =>
        string.IsNullOrEmpty(input) ? string.Empty : Uri.EscapeDataString(input);

    public static string UrlDecode(string input) =>
        string.IsNullOrEmpty(input) ? string.Empty : Uri.UnescapeDataString(input);

    public static async Task<(string Sha256, string Sha1, string Md5)> ComputeFileHashesAsync(
        string filePath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("Dosya yolu boş olamaz.", nameof(filePath));

        if (!File.Exists(filePath))
            throw new FileNotFoundException("Dosya bulunamadı.", filePath);

        using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);

        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            bufferSize: 81920,
            useAsync: true);

        var buffer = new byte[81920];
        int bytesRead;
        while ((bytesRead = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
        {
            sha256.AppendData(buffer, 0, bytesRead);
            sha1.AppendData(buffer, 0, bytesRead);
            md5.AppendData(buffer, 0, bytesRead);
        }

        return (
            Convert.ToHexStringLower(sha256.GetHashAndReset()),
            Convert.ToHexStringLower(sha1.GetHashAndReset()),
            Convert.ToHexStringLower(md5.GetHashAndReset()));
    }

    public static (string Sha256, string Sha1, string Md5) ComputeTextHashes(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
        return (
            Convert.ToHexStringLower(SHA256.HashData(bytes)),
            Convert.ToHexStringLower(SHA1.HashData(bytes)),
            Convert.ToHexStringLower(MD5.HashData(bytes)));
    }

    public static bool CompareHash(string computed, string expected)
    {
        if (string.IsNullOrWhiteSpace(computed) || string.IsNullOrWhiteSpace(expected))
            return false;

        return string.Equals(computed.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static (bool Ok, string Result, string Error) ConvertTimestamp(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return (false, string.Empty, "Zaman damgası veya tarih girdisi boş olamaz.");

        var trimmed = input.Trim();

        if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numericValue))
        {
            try
            {
                var isMilliseconds = Math.Abs(numericValue) >= 100_000_000_000L;
                var utc = isMilliseconds
                    ? DateTimeOffset.FromUnixTimeMilliseconds(numericValue)
                    : DateTimeOffset.FromUnixTimeSeconds(numericValue);
                var local = utc.ToLocalTime();

                var unit = isMilliseconds ? "ms" : "sn";
                var formatted =
                    $"Yerel: {local:yyyy-MM-dd HH:mm:ss zzz} | UTC: {utc:yyyy-MM-ddTHH:mm:ssZ} ({unit})";
                return (true, formatted, string.Empty);
            }
            catch (ArgumentOutOfRangeException)
            {
                return (false, string.Empty, "Unix zaman damgası geçerli tarih aralığının dışında.");
            }
        }

        if (DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed) ||
            DateTimeOffset.TryParse(trimmed, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out parsed))
        {
            var seconds = parsed.ToUnixTimeSeconds();
            var milliseconds = parsed.ToUnixTimeMilliseconds();
            var utcIso = parsed.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            return (true, $"Unix (sn): {seconds} | Unix (ms): {milliseconds} | UTC: {utcIso}", string.Empty);
        }

        return (false, string.Empty, "Geçersiz zaman damgası veya tarih biçimi. Örnek: 1700000000 veya 2026-01-15 14:30:00");
    }

    public static (bool Ok, int R, int G, int B, string CssRgb, string CssHsl, string Error) ConvertHexColor(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return (false, 0, 0, 0, string.Empty, string.Empty, "HEX renk kodu boş olamaz.");

        var clean = hex.Trim();
        if (clean.StartsWith('#'))
            clean = clean[1..];

        if (clean.Length == 3)
        {
            clean = string.Create(6, clean, static (span, src) =>
            {
                span[0] = src[0];
                span[1] = src[0];
                span[2] = src[1];
                span[3] = src[1];
                span[4] = src[2];
                span[5] = src[2];
            });
        }

        if (clean.Length != 6 ||
            !byte.TryParse(clean.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) ||
            !byte.TryParse(clean.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) ||
            !byte.TryParse(clean.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            return (false, 0, 0, 0, string.Empty, string.Empty, "Geçersiz HEX renk kodu. Örnek: #89B4FA veya #F0A");
        }

        var (h, s, l) = RgbToHsl(r, g, b);
        var cssRgb = $"rgb({r}, {g}, {b})";
        var cssHsl = $"hsl({h}, {s}%, {l}%)";

        return (true, r, g, b, cssRgb, cssHsl, string.Empty);
    }

    private static (int H, int S, int L) RgbToHsl(int r, int g, int b)
    {
        var rf = r / 255d;
        var gf = g / 255d;
        var bf = b / 255d;

        var max = Math.Max(rf, Math.Max(gf, bf));
        var min = Math.Min(rf, Math.Min(gf, bf));
        var delta = max - min;

        var l = (max + min) / 2d;
        double h = 0d;
        double s = 0d;

        if (delta > 0d)
        {
            s = delta / (1d - Math.Abs(2d * l - 1d));

            if (Math.Abs(max - rf) < 1e-9)
                h = 60d * (((gf - bf) / delta) % 6d);
            else if (Math.Abs(max - gf) < 1e-9)
                h = 60d * (((bf - rf) / delta) + 2d);
            else
                h = 60d * (((rf - gf) / delta) + 4d);

            if (h < 0d)
                h += 360d;
        }

        return (
            (int)Math.Round(h, MidpointRounding.AwayFromZero) % 360,
            (int)Math.Round(s * 100d, MidpointRounding.AwayFromZero),
            (int)Math.Round(l * 100d, MidpointRounding.AwayFromZero));
    }

    // -------------------------------------------------------------------------
    // v7.0 Developer Micro-Tools
    // -------------------------------------------------------------------------

    public static (bool Ok, string HeaderJson, string PayloadJson, string ExpiryStatus, bool IsExpired, string Error) DecodeJwt(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return (false, string.Empty, string.Empty, string.Empty, false, "JWT token boş olamaz.");

        var trimmed = token.Trim();
        if (trimmed.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[7..].Trim();

        var parts = trimmed.Split('.');
        if (parts.Length < 2 || parts.Length > 3)
            return (false, string.Empty, string.Empty, string.Empty, false, "Geçersiz JWT biçimi. 'header.payload.signature' bekleniyor.");

        try
        {
            var headerRaw = DecodeBase64Url(parts[0]);
            var payloadRaw = DecodeBase64Url(parts[1]);

            using var headerDoc = JsonDocument.Parse(headerRaw);
            using var payloadDoc = JsonDocument.Parse(payloadRaw);

            var headerJson = JsonSerializer.Serialize(headerDoc.RootElement, IndentedJsonOptions);
            var payloadJson = JsonSerializer.Serialize(payloadDoc.RootElement, IndentedJsonOptions);

            var isExpired = false;
            var expiryStatus = "Son kullanma tarihi (exp) belirtilmemiş";

            if (payloadDoc.RootElement.ValueKind == JsonValueKind.Object &&
                payloadDoc.RootElement.TryGetProperty("exp", out var expProp) &&
                expProp.ValueKind == JsonValueKind.Number &&
                expProp.TryGetInt64(out var expUnix))
            {
                var expUtc = DateTimeOffset.FromUnixTimeSeconds(expUnix);
                var expLocal = expUtc.ToLocalTime();
                var now = DateTimeOffset.UtcNow;

                if (expUtc <= now)
                {
                    isExpired = true;
                    var ago = now - expUtc;
                    expiryStatus = $"Süresi dolmuş ({expLocal:yyyy-MM-dd HH:mm:ss} — {FormatTurkishDuration(ago)} önce)";
                }
                else
                {
                    var remaining = expUtc - now;
                    expiryStatus = $"Geçerli ({expLocal:yyyy-MM-dd HH:mm:ss} — {FormatTurkishDuration(remaining)} kaldı)";
                }
            }

            return (true, headerJson, payloadJson, expiryStatus, isExpired, string.Empty);
        }
        catch (FormatException ex)
        {
            return (false, string.Empty, string.Empty, string.Empty, false, $"Geçersiz Base64Url kodlaması: {ex.Message}");
        }
        catch (JsonException ex)
        {
            return (false, string.Empty, string.Empty, string.Empty, false, $"JWT JSON ayrıştırma hatası: {ex.Message}");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, string.Empty, string.Empty, false, $"JWT çözümleme hatası: {ex.Message}");
        }
    }

    public static (bool Ok, int MatchCount, List<string> MatchDetails, string Error) EvaluateRegex(
        string pattern,
        string input,
        bool ignoreCase)
    {
        if (string.IsNullOrEmpty(pattern))
            return (false, 0, new List<string>(), "Regex deseni boş olamaz.");

        var text = input ?? string.Empty;
        var options = RegexOptions.Multiline;
        if (ignoreCase)
            options |= RegexOptions.IgnoreCase;

        try
        {
            var regex = new Regex(pattern, options, TimeSpan.FromSeconds(2));
            var matches = regex.Matches(text);
            var details = new List<string>(matches.Count);

            for (var i = 0; i < matches.Count; i++)
            {
                var m = matches[i];
                var sb = new StringBuilder();
                sb.Append($"#{i + 1} [konum {m.Index}, uzunluk {m.Length}]: \"{m.Value}\"");

                if (m.Groups.Count > 1)
                {
                    var groupParts = new List<string>();
                    for (var g = 1; g < m.Groups.Count; g++)
                    {
                        var grp = m.Groups[g];
                        var name = regex.GroupNameFromNumber(g);
                        var label = string.Equals(name, g.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                            ? $"G{g}"
                            : name;
                        groupParts.Add($"{label}=\"{grp.Value}\"");
                    }

                    sb.Append(" | Gruplar: ");
                    sb.Append(string.Join(", ", groupParts));
                }

                details.Add(sb.ToString());
            }

            return (true, matches.Count, details, string.Empty);
        }
        catch (RegexMatchTimeoutException)
        {
            return (false, 0, new List<string>(), "Regex değerlendirmesi zaman aşımına uğradı (2 sn).");
        }
        catch (ArgumentException ex)
        {
            return (false, 0, new List<string>(), $"Geçersiz Regex deseni: {ex.Message}");
        }
    }

    public static (bool Ok, string TurkishDescription, List<DateTime> Next5Runs, string Error) ExplainCron(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
            return (false, string.Empty, new List<DateTime>(), "Cron ifadesi boş olamaz.");

        var fields = expression.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 5)
            return (false, string.Empty, new List<DateTime>(), "Standart 5 alanlı cron ifadesi bekleniyor: dakika saat gün ay haftanın_günü");

        if (!TryParseCronField(fields[0], 0, 59, false, out var minutes, out var err) ||
            !TryParseCronField(fields[1], 0, 23, false, out var hours, out err) ||
            !TryParseCronField(fields[2], 1, 31, false, out var daysOfMonth, out err) ||
            !TryParseCronField(fields[3], 1, 12, false, out var months, out err) ||
            !TryParseCronField(fields[4], 0, 7, true, out var daysOfWeek, out err))
        {
            return (false, string.Empty, new List<DateTime>(), err);
        }

        var domWildcard = fields[2] == "*";
        var dowWildcard = fields[4] == "*";

        var description = BuildTurkishCronDescription(fields[0], fields[1], fields[2], fields[3], fields[4]);
        var nextRuns = ComputeNextCronRuns(minutes, hours, daysOfMonth, months, daysOfWeek, domWildcard, dowWildcard, 5);

        return (true, description, nextRuns, string.Empty);
    }

    public static (bool Ok, string Output, string Error) XmlToJson(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
            return (false, string.Empty, "XML girdisi boş olamaz.");

        try
        {
            var doc = XDocument.Parse(xml, LoadOptions.None);
            if (doc.Root is null)
                return (false, string.Empty, "XML kök elemanı bulunamadı.");

            var rootObj = new Dictionary<string, object?>
            {
                [doc.Root.Name.LocalName] = ConvertXElementToObject(doc.Root)
            };

            var json = JsonSerializer.Serialize(rootObj, IndentedJsonOptions);
            return (true, json, string.Empty);
        }
        catch (XmlException ex)
        {
            return (false, string.Empty, $"Geçersiz XML: {ex.Message}");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"XML -> JSON dönüştürme hatası: {ex.Message}");
        }
    }

    public static (bool Ok, string Output, string Error) JsonToXml(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return (false, string.Empty, "JSON girdisi boş olamaz.");

        try
        {
            using var doc = JsonDocument.Parse(json);
            XElement root;

            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                var props = doc.RootElement.EnumerateObject().ToList();
                if (props.Count == 1 && props[0].Value.ValueKind != JsonValueKind.Array)
                {
                    root = ConvertJsonToXElement(SanitizeXmlName(props[0].Name), props[0].Value);
                }
                else
                {
                    root = ConvertJsonToXElement("root", doc.RootElement);
                }
            }
            else
            {
                root = ConvertJsonToXElement("root", doc.RootElement);
            }

            var xdoc = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
            var sb = new StringBuilder();
            var settings = new XmlWriterSettings
            {
                Indent = true,
                IndentChars = "  ",
                OmitXmlDeclaration = false
            };

            using (var writer = XmlWriter.Create(sb, settings))
            {
                xdoc.Save(writer);
            }

            return (true, sb.ToString(), string.Empty);
        }
        catch (JsonException ex)
        {
            return (false, string.Empty, $"Geçersiz JSON: {ex.Message}");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"JSON -> XML dönüştürme hatası: {ex.Message}");
        }
    }

    public static (bool Ok, string Output, string Error) YamlToJson(string yaml)
    {
        if (string.IsNullOrWhiteSpace(yaml))
            return (false, string.Empty, "YAML girdisi boş olamaz.");

        try
        {
            var rawLines = yaml.Replace("\r\n", "\n").Split('\n');
            var lines = new List<(int Indent, string Content)>();

            foreach (var raw in rawLines)
            {
                var stripped = StripYamlComment(raw);
                if (string.IsNullOrWhiteSpace(stripped))
                    continue;

                var trimmed = stripped.Trim();
                if (trimmed is "---" or "...")
                    continue;

                var indent = 0;
                while (indent < stripped.Length && stripped[indent] == ' ')
                    indent++;

                lines.Add((indent, stripped[indent..].TrimEnd()));
            }

            if (lines.Count == 0)
                return (true, "{}", string.Empty);

            var index = 0;
            var parsed = ParseYamlNode(lines, ref index, lines[0].Indent);
            var json = JsonSerializer.Serialize(parsed, IndentedJsonOptions);
            return (true, json, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"YAML -> JSON dönüştürme hatası: {ex.Message}");
        }
    }

    public static (bool Ok, string Output, string Error) JsonToYaml(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return (false, string.Empty, "JSON girdisi boş olamaz.");

        try
        {
            using var doc = JsonDocument.Parse(json);
            var sb = new StringBuilder();
            WriteJsonElementAsYaml(doc.RootElement, sb, 0, isListItem: false);
            return (true, sb.ToString().TrimEnd(), string.Empty);
        }
        catch (JsonException ex)
        {
            return (false, string.Empty, $"Geçersiz JSON: {ex.Message}");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"JSON -> YAML dönüştürme hatası: {ex.Message}");
        }
    }

    public static (bool Ok, string Output, string Error) FormatSql(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
            return (false, string.Empty, "SQL girdisi boş olamaz.");

        try
        {
            var tokens = TokenizeSql(sql);
            var sb = new StringBuilder();
            var indentLevel = 0;
            var needSpace = false;

            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token.Kind == SqlTokenKind.Comment)
                {
                    if (sb.Length > 0 && sb[^1] != '\n')
                        sb.AppendLine();
                    AppendSqlIndent(sb, indentLevel);
                    sb.AppendLine(token.Text);
                    needSpace = false;
                    continue;
                }

                if (token.Kind == SqlTokenKind.Word)
                {
                    var upper = token.Text.ToUpperInvariant();

                    // Check two-word major clauses (e.g., LEFT JOIN, GROUP BY, ORDER BY, INSERT INTO, DELETE FROM, UNION ALL)
                    if (i + 1 < tokens.Count && tokens[i + 1].Kind == SqlTokenKind.Word)
                    {
                        var pair = $"{upper} {tokens[i + 1].Text.ToUpperInvariant()}";
                        if (SqlTwoWordClauses.Contains(pair))
                        {
                            if (sb.Length > 0)
                                sb.AppendLine();
                            AppendSqlIndent(sb, indentLevel);
                            sb.Append(pair);
                            needSpace = true;
                            i++;
                            continue;
                        }
                    }

                    if (SqlMajorClauses.Contains(upper))
                    {
                        if (sb.Length > 0)
                            sb.AppendLine();
                        AppendSqlIndent(sb, indentLevel);
                        sb.Append(upper);
                        needSpace = true;
                        continue;
                    }

                    if (upper is "AND" or "OR")
                    {
                        sb.AppendLine();
                        AppendSqlIndent(sb, indentLevel + 1);
                        sb.Append(upper);
                        needSpace = true;
                        continue;
                    }

                    if (needSpace)
                        sb.Append(' ');

                    sb.Append(SqlUppercaseKeywords.Contains(upper) ? upper : token.Text);
                    needSpace = true;
                    continue;
                }

                if (token.Kind == SqlTokenKind.Symbol)
                {
                    switch (token.Text)
                    {
                        case ",":
                            sb.AppendLine(",");
                            AppendSqlIndent(sb, indentLevel + 1);
                            needSpace = false;
                            break;
                        case "(":
                            if (needSpace)
                                sb.Append(' ');
                            sb.Append('(');
                            indentLevel++;
                            needSpace = false;
                            break;
                        case ")":
                            indentLevel = Math.Max(0, indentLevel - 1);
                            sb.Append(')');
                            needSpace = true;
                            break;
                        case ";":
                            sb.AppendLine(";");
                            needSpace = false;
                            break;
                        case ".":
                            sb.Append('.');
                            needSpace = false;
                            break;
                        default:
                            if (needSpace)
                                sb.Append(' ');
                            sb.Append(token.Text);
                            needSpace = true;
                            break;
                    }

                    continue;
                }

                // String literal or number
                if (needSpace)
                    sb.Append(' ');
                sb.Append(token.Text);
                needSpace = true;
            }

            return (true, sb.ToString().Trim(), string.Empty);
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"SQL biçimlendirme hatası: {ex.Message}");
        }
    }

    // --- JWT Helpers ---

    private static string DecodeBase64Url(string segment)
    {
        var padded = segment.Replace('-', '+').Replace('_', '/');
        var mod = padded.Length % 4;
        if (mod == 2) padded += "==";
        else if (mod == 3) padded += "=";
        else if (mod != 0) throw new FormatException("Base64Url uzunluğu geçersiz.");

        return Encoding.UTF8.GetString(Convert.FromBase64String(padded));
    }

    private static string FormatTurkishDuration(TimeSpan span)
    {
        if (span.TotalDays >= 1)
            return $"{(int)span.TotalDays} gün {span.Hours} saat";
        if (span.TotalHours >= 1)
            return $"{(int)span.TotalHours} saat {span.Minutes} dk";
        if (span.TotalMinutes >= 1)
            return $"{(int)span.TotalMinutes} dk {span.Seconds} sn";
        return $"{Math.Max(0, (int)span.TotalSeconds)} sn";
    }

    // --- Cron Helpers ---

    private static readonly string[] TurkishDays =
    [
        "Pazar", "Pazartesi", "Salı", "Çarşamba", "Perşembe", "Cuma", "Cumartesi"
    ];

    private static readonly string[] TurkishMonths =
    [
        "", "Ocak", "Şubat", "Mart", "Nisan", "Mayıs", "Haziran",
        "Temmuz", "Ağustos", "Eylül", "Ekim", "Kasım", "Aralık"
    ];

    private static bool TryParseCronField(
        string field,
        int min,
        int max,
        bool isDayOfWeek,
        out HashSet<int> values,
        out string error)
    {
        values = new HashSet<int>();
        error = string.Empty;

        foreach (var part in field.Split(',', StringSplitOptions.TrimEntries))
        {
            if (string.IsNullOrEmpty(part))
            {
                error = $"Geçersiz cron alanı: '{field}'";
                return false;
            }

            var stepParts = part.Split('/');
            if (stepParts.Length > 2)
            {
                error = $"Geçersiz adım ifadesi: '{part}'";
                return false;
            }

            var step = 1;
            if (stepParts.Length == 2)
            {
                if (!int.TryParse(stepParts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out step) || step <= 0)
                {
                    error = $"Geçersiz adım değeri: '{part}'";
                    return false;
                }
            }

            int start;
            int end;
            var rangeSpec = stepParts[0];

            if (rangeSpec == "*")
            {
                start = min;
                end = isDayOfWeek ? 6 : max;
            }
            else if (rangeSpec.Contains('-'))
            {
                var bounds = rangeSpec.Split('-');
                if (bounds.Length != 2 ||
                    !int.TryParse(bounds[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out start) ||
                    !int.TryParse(bounds[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out end))
                {
                    error = $"Geçersiz aralık: '{part}'";
                    return false;
                }

                if (start < min || end > max || start > end)
                {
                    error = $"Aralık sınır dışında ({min}-{max}): '{part}'";
                    return false;
                }
            }
            else
            {
                if (!int.TryParse(rangeSpec, NumberStyles.Integer, CultureInfo.InvariantCulture, out start))
                {
                    error = $"Geçersiz sayısal değer: '{part}'";
                    return false;
                }

                if (start < min || start > max)
                {
                    error = $"Değer sınır dışında ({min}-{max}): '{part}'";
                    return false;
                }

                end = stepParts.Length == 2 ? (isDayOfWeek ? 6 : max) : start;
            }

            for (var v = start; v <= end; v += step)
            {
                values.Add(isDayOfWeek && v == 7 ? 0 : v);
            }
        }

        if (values.Count == 0)
        {
            error = $"Boş cron alanı: '{field}'";
            return false;
        }

        return true;
    }

    private static string BuildTurkishCronDescription(string min, string hour, string dom, string month, string dow)
    {
        var parts = new List<string>();

        if (min == "*" && hour == "*")
        {
            parts.Add("Her dakika");
        }
        else if (min.StartsWith("*/", StringComparison.Ordinal) && hour == "*")
        {
            parts.Add($"Her {min[2..]} dakikada bir");
        }
        else if (min == "0" && hour.StartsWith("*/", StringComparison.Ordinal))
        {
            parts.Add($"Her {hour[2..]} saatte bir");
        }
        else if (int.TryParse(min, out var m) && int.TryParse(hour, out var h))
        {
            parts.Add($"Saat {h:D2}:{m:D2}'de");
        }
        else
        {
            parts.Add($"Dakika [{min}], Saat [{hour}]");
        }

        if (dom != "*")
        {
            parts.Add(dom.StartsWith("*/", StringComparison.Ordinal)
                ? $"her {dom[2..]} günde bir"
                : $"ayın {dom}. günü");
        }

        if (month != "*")
        {
            parts.Add(int.TryParse(month, out var mo) && mo is >= 1 and <= 12
                ? $"{TurkishMonths[mo]} ayında"
                : $"{month}. ayda");
        }

        if (dow != "*")
        {
            parts.Add(FormatTurkishDow(dow));
        }
        else if (dom == "*" && month == "*" && !(min == "*" && hour == "*") && !min.StartsWith("*/", StringComparison.Ordinal))
        {
            parts.Insert(0, "Her gün");
        }

        return string.Join(", ", parts);
    }

    private static string FormatTurkishDow(string dow)
    {
        if (dow == "1-5")
            return "Hafta içi (Pazartesi-Cuma)";
        if (dow is "0,6" or "6,0" or "6,7" or "7,6")
            return "Hafta sonu (Cumartesi-Pazar)";
        if (int.TryParse(dow, out var d))
        {
            var idx = d == 7 ? 0 : d;
            if (idx is >= 0 and <= 6)
                return $"{TurkishDays[idx]} günleri";
        }

        return $"Haftanın günü [{dow}]";
    }

    private static List<DateTime> ComputeNextCronRuns(
        HashSet<int> minutes,
        HashSet<int> hours,
        HashSet<int> daysOfMonth,
        HashSet<int> months,
        HashSet<int> daysOfWeek,
        bool domWildcard,
        bool dowWildcard,
        int count)
    {
        var results = new List<DateTime>(count);
        var now = DateTime.Now;
        var cursor = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, now.Kind).AddMinutes(1);
        var limit = cursor.AddYears(4);

        while (results.Count < count && cursor <= limit)
        {
            if (!months.Contains(cursor.Month))
            {
                cursor = new DateTime(cursor.Year, cursor.Month, 1, 0, 0, 0, cursor.Kind).AddMonths(1);
                continue;
            }

            var domMatch = daysOfMonth.Contains(cursor.Day);
            var dowMatch = daysOfWeek.Contains((int)cursor.DayOfWeek);
            var dayMatches = (domWildcard, dowWildcard) switch
            {
                (true, true) => true,
                (false, true) => domMatch,
                (true, false) => dowMatch,
                (false, false) => domMatch || dowMatch
            };

            if (!dayMatches)
            {
                cursor = cursor.Date.AddDays(1);
                continue;
            }

            if (!hours.Contains(cursor.Hour))
            {
                cursor = new DateTime(cursor.Year, cursor.Month, cursor.Day, cursor.Hour, 0, 0, cursor.Kind).AddHours(1);
                continue;
            }

            if (!minutes.Contains(cursor.Minute))
            {
                cursor = cursor.AddMinutes(1);
                continue;
            }

            results.Add(cursor);
            cursor = cursor.AddMinutes(1);
        }

        return results;
    }

    // --- XML <-> JSON Helpers ---

    private static object? ConvertXElementToObject(XElement element)
    {
        var hasAttributes = element.HasAttributes;
        var childElements = element.Elements().ToList();

        if (!hasAttributes && childElements.Count == 0)
            return element.Value;

        var dict = new Dictionary<string, object?>();

        foreach (var attr in element.Attributes())
        {
            dict[$"@{attr.Name.LocalName}"] = attr.Value;
        }

        if (childElements.Count == 0)
        {
            if (!string.IsNullOrEmpty(element.Value))
                dict["#text"] = element.Value;
            return dict;
        }

        foreach (var group in childElements.GroupBy(e => e.Name.LocalName))
        {
            var items = group.Select(ConvertXElementToObject).ToList();
            dict[group.Key] = items.Count == 1 ? items[0] : items;
        }

        return dict;
    }

    private static XElement ConvertJsonToXElement(string name, JsonElement element)
    {
        var xElement = new XElement(name);

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    if (prop.Name.StartsWith('@') && prop.Name.Length > 1)
                    {
                        var attrName = SanitizeXmlName(prop.Name[1..]);
                        xElement.SetAttributeValue(attrName, JsonScalarToString(prop.Value));
                    }
                    else if (prop.Name == "#text")
                    {
                        xElement.Value = JsonScalarToString(prop.Value);
                    }
                    else if (prop.Value.ValueKind == JsonValueKind.Array)
                    {
                        var childName = SanitizeXmlName(prop.Name);
                        foreach (var item in prop.Value.EnumerateArray())
                        {
                            xElement.Add(ConvertJsonToXElement(childName, item));
                        }
                    }
                    else
                    {
                        xElement.Add(ConvertJsonToXElement(SanitizeXmlName(prop.Name), prop.Value));
                    }
                }
                break;

            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    xElement.Add(ConvertJsonToXElement("item", item));
                }
                break;

            default:
                xElement.Value = JsonScalarToString(element);
                break;
        }

        return xElement;
    }

    private static string JsonScalarToString(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString() ?? string.Empty,
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => string.Empty,
        _ => element.GetRawText()
    };

    private static string SanitizeXmlName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "item";

        var sb = new StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            var ch = raw[i];
            if (i == 0 && !(char.IsLetter(ch) || ch == '_'))
                sb.Append('_');

            if (char.IsLetterOrDigit(ch) || ch is '_' or '-' or '.')
                sb.Append(ch);
            else
                sb.Append('_');
        }

        return sb.Length > 0 ? sb.ToString() : "item";
    }

    // --- YAML <-> JSON Helpers ---

    private static string StripYamlComment(string line)
    {
        var inSingle = false;
        var inDouble = false;

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '\'' && !inDouble)
                inSingle = !inSingle;
            else if (ch == '"' && !inSingle && (i == 0 || line[i - 1] != '\\'))
                inDouble = !inDouble;
            else if (ch == '#' && !inSingle && !inDouble && (i == 0 || char.IsWhiteSpace(line[i - 1])))
                return line[..i];
        }

        return line;
    }

    private static object? ParseYamlNode(List<(int Indent, string Content)> lines, ref int index, int expectedIndent)
    {
        if (index >= lines.Count)
            return null;

        var current = lines[index];
        if (current.Content.StartsWith("- ", StringComparison.Ordinal) || current.Content == "-")
        {
            return ParseYamlSequence(lines, ref index, expectedIndent);
        }

        if (FindYamlKeySeparator(current.Content) > 0)
        {
            return ParseYamlMapping(lines, ref index, expectedIndent);
        }

        index++;
        return ParseYamlScalar(current.Content);
    }

    private static List<object?> ParseYamlSequence(List<(int Indent, string Content)> lines, ref int index, int baseIndent)
    {
        var list = new List<object?>();

        while (index < lines.Count)
        {
            var (indent, content) = lines[index];
            if (indent < baseIndent)
                break;

            if (indent > baseIndent)
                break;

            if (!(content.StartsWith("- ", StringComparison.Ordinal) || content == "-"))
                break;

            var rest = content.Length > 2 ? content[2..].TrimStart() : string.Empty;
            index++;

            if (string.IsNullOrEmpty(rest))
            {
                if (index < lines.Count && lines[index].Indent > baseIndent)
                {
                    list.Add(ParseYamlNode(lines, ref index, lines[index].Indent));
                }
                else
                {
                    list.Add(null);
                }
            }
            else if (FindYamlKeySeparator(rest) > 0)
            {
                var itemMap = new Dictionary<string, object?>();
                AddYamlKeyValue(itemMap, rest, lines, ref index, baseIndent + 2);

                while (index < lines.Count && lines[index].Indent > baseIndent)
                {
                    var childIndent = lines[index].Indent;
                    var childContent = lines[index].Content;
                    if (FindYamlKeySeparator(childContent) <= 0)
                        break;

                    index++;
                    AddYamlKeyValue(itemMap, childContent, lines, ref index, childIndent);
                }

                list.Add(itemMap);
            }
            else
            {
                list.Add(ParseYamlScalar(rest));
            }
        }

        return list;
    }

    private static Dictionary<string, object?> ParseYamlMapping(List<(int Indent, string Content)> lines, ref int index, int baseIndent)
    {
        var map = new Dictionary<string, object?>();

        while (index < lines.Count)
        {
            var (indent, content) = lines[index];
            if (indent < baseIndent)
                break;

            if (indent > baseIndent)
                break;

            if (content.StartsWith("- ", StringComparison.Ordinal) || content == "-")
                break;

            if (FindYamlKeySeparator(content) <= 0)
                break;

            index++;
            AddYamlKeyValue(map, content, lines, ref index, baseIndent);
        }

        return map;
    }

    private static void AddYamlKeyValue(
        Dictionary<string, object?> map,
        string content,
        List<(int Indent, string Content)> lines,
        ref int index,
        int parentIndent)
    {
        var colonIndex = FindYamlKeySeparator(content);
        if (colonIndex <= 0)
            return;

        var key = UnquoteYamlString(content[..colonIndex].Trim());
        var valuePart = content[(colonIndex + 1)..].Trim();

        if (string.IsNullOrEmpty(valuePart))
        {
            if (index < lines.Count && lines[index].Indent > parentIndent)
            {
                map[key] = ParseYamlNode(lines, ref index, lines[index].Indent);
            }
            else if (index < lines.Count &&
                     lines[index].Indent == parentIndent &&
                     (lines[index].Content.StartsWith("- ", StringComparison.Ordinal) || lines[index].Content == "-"))
            {
                map[key] = ParseYamlSequence(lines, ref index, parentIndent);
            }
            else
            {
                map[key] = null;
            }
        }
        else
        {
            map[key] = ParseYamlScalar(valuePart);
        }
    }

    private static int FindYamlKeySeparator(string content)
    {
        var inSingle = false;
        var inDouble = false;

        for (var i = 0; i < content.Length; i++)
        {
            var ch = content[i];
            if (ch == '\'' && !inDouble)
                inSingle = !inSingle;
            else if (ch == '"' && !inSingle && (i == 0 || content[i - 1] != '\\'))
                inDouble = !inDouble;
            else if (ch == ':' && !inSingle && !inDouble)
            {
                if (i == content.Length - 1 || char.IsWhiteSpace(content[i + 1]))
                    return i;
            }
        }

        return -1;
    }

    private static object? ParseYamlScalar(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0 || trimmed is "null" or "~" or "NULL" or "Null")
            return null;

        if ((trimmed.StartsWith('"') && trimmed.EndsWith('"') && trimmed.Length >= 2) ||
            (trimmed.StartsWith('\'') && trimmed.EndsWith('\'') && trimmed.Length >= 2))
        {
            return UnquoteYamlString(trimmed);
        }

        if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
        {
            var inner = trimmed[1..^1].Trim();
            if (string.IsNullOrEmpty(inner))
                return new List<object?>();

            return SplitInlineYamlItems(inner).Select(ParseYamlScalar).ToList();
        }

        if (trimmed.StartsWith('{') && trimmed.EndsWith('}'))
        {
            var inner = trimmed[1..^1].Trim();
            var dict = new Dictionary<string, object?>();
            if (string.IsNullOrEmpty(inner))
                return dict;

            foreach (var entry in SplitInlineYamlItems(inner))
            {
                var sep = FindYamlKeySeparator(entry);
                if (sep > 0)
                {
                    var k = UnquoteYamlString(entry[..sep].Trim());
                    var v = ParseYamlScalar(entry[(sep + 1)..].Trim());
                    dict[k] = v;
                }
            }

            return dict;
        }

        if (trimmed.Equals("true", StringComparison.OrdinalIgnoreCase))
            return true;
        if (trimmed.Equals("false", StringComparison.OrdinalIgnoreCase))
            return false;

        if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intVal))
            return intVal;
        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var dblVal))
            return dblVal;

        return trimmed;
    }

    private static List<string> SplitInlineYamlItems(string input)
    {
        var items = new List<string>();
        var sb = new StringBuilder();
        var depth = 0;
        var inSingle = false;
        var inDouble = false;

        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (ch == '\'' && !inDouble) inSingle = !inSingle;
            else if (ch == '"' && !inSingle && (i == 0 || input[i - 1] != '\\')) inDouble = !inDouble;
            else if (!inSingle && !inDouble)
            {
                if (ch is '[' or '{') depth++;
                else if (ch is ']' or '}') depth--;
                else if (ch == ',' && depth == 0)
                {
                    items.Add(sb.ToString().Trim());
                    sb.Clear();
                    continue;
                }
            }

            sb.Append(ch);
        }

        if (sb.Length > 0)
            items.Add(sb.ToString().Trim());

        return items;
    }

    private static string UnquoteYamlString(string value)
    {
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            return value[1..^1]
                .Replace("\\n", "\n", StringComparison.Ordinal)
                .Replace("\\r", "\r", StringComparison.Ordinal)
                .Replace("\\t", "\t", StringComparison.Ordinal)
                .Replace("\\\"", "\"", StringComparison.Ordinal)
                .Replace("\\\\", "\\", StringComparison.Ordinal);
        }

        if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'')
        {
            return value[1..^1].Replace("''", "'", StringComparison.Ordinal);
        }

        return value;
    }

    private static void WriteJsonElementAsYaml(JsonElement element, StringBuilder sb, int indent, bool isListItem)
    {
        var pad = new string(' ', indent);

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
            {
                var props = element.EnumerateObject().ToList();
                if (props.Count == 0)
                {
                    sb.AppendLine("{}");
                    return;
                }

                for (var i = 0; i < props.Count; i++)
                {
                    var prop = props[i];
                    if (i > 0 || !isListItem)
                        sb.Append(pad);

                    sb.Append(FormatYamlKey(prop.Name));
                    sb.Append(':');

                    if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                    {
                        var isEmptyCollection =
                            (prop.Value.ValueKind == JsonValueKind.Object && !prop.Value.EnumerateObject().Any()) ||
                            (prop.Value.ValueKind == JsonValueKind.Array && !prop.Value.EnumerateArray().Any());

                        if (isEmptyCollection)
                        {
                            sb.Append(' ');
                            sb.AppendLine(prop.Value.ValueKind == JsonValueKind.Object ? "{}" : "[]");
                        }
                        else
                        {
                            sb.AppendLine();
                            WriteJsonElementAsYaml(prop.Value, sb, indent + 2, isListItem: false);
                        }
                    }
                    else
                    {
                        sb.Append(' ');
                        sb.AppendLine(FormatYamlScalar(prop.Value));
                    }
                }
                break;
            }

            case JsonValueKind.Array:
            {
                var items = element.EnumerateArray().ToList();
                if (items.Count == 0)
                {
                    sb.AppendLine("[]");
                    return;
                }

                foreach (var item in items)
                {
                    sb.Append(pad);
                    sb.Append("- ");

                    if (item.ValueKind == JsonValueKind.Object)
                    {
                        if (!item.EnumerateObject().Any())
                        {
                            sb.AppendLine("{}");
                        }
                        else
                        {
                            WriteJsonElementAsYaml(item, sb, indent + 2, isListItem: true);
                        }
                    }
                    else if (item.ValueKind == JsonValueKind.Array)
                    {
                        if (!item.EnumerateArray().Any())
                        {
                            sb.AppendLine("[]");
                        }
                        else
                        {
                            sb.AppendLine();
                            WriteJsonElementAsYaml(item, sb, indent + 2, isListItem: false);
                        }
                    }
                    else
                    {
                        sb.AppendLine(FormatYamlScalar(item));
                    }
                }
                break;
            }

            default:
                sb.AppendLine(FormatYamlScalar(element));
                break;
        }
    }

    private static string FormatYamlKey(string key)
    {
        if (string.IsNullOrEmpty(key) ||
            key.Any(c => c is ':' or '#' or '\n' or '\r' || char.IsWhiteSpace(c)))
        {
            return $"\"{key.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
        }

        return key;
    }

    private static string FormatYamlScalar(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => FormatYamlString(element.GetString() ?? string.Empty),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => "null",
        _ => element.GetRawText()
    };

    private static string FormatYamlString(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "\"\"";

        var needsQuotes =
            value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("false", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("null", StringComparison.OrdinalIgnoreCase) ||
            value == "~" ||
            char.IsWhiteSpace(value[0]) ||
            char.IsWhiteSpace(value[^1]) ||
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ||
            value.Any(c => c is ':' or '#' or '"' or '\'' or '\n' or '\r' or '[' or ']' or '{' or '}' or ',');

        if (!needsQuotes)
            return value;

        return "\"" + value
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\r", "\\r")
            .Replace("\n", "\\n") + "\"";
    }

    // --- SQL Formatter Helpers ---

    private enum SqlTokenKind
    {
        Word,
        Literal,
        Symbol,
        Comment
    }

    private readonly record struct SqlToken(SqlTokenKind Kind, string Text);

    private static readonly HashSet<string> SqlTwoWordClauses = new(StringComparer.OrdinalIgnoreCase)
    {
        "INNER JOIN", "LEFT JOIN", "RIGHT JOIN", "FULL JOIN", "CROSS JOIN",
        "GROUP BY", "ORDER BY", "INSERT INTO", "DELETE FROM", "UNION ALL",
        "LEFT OUTER", "RIGHT OUTER", "FULL OUTER"
    };

    private static readonly HashSet<string> SqlMajorClauses = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "FROM", "WHERE", "JOIN", "ON", "HAVING", "LIMIT", "OFFSET",
        "UNION", "VALUES", "UPDATE", "SET", "WITH", "RETURNING"
    };

    private static readonly HashSet<string> SqlUppercaseKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "FROM", "WHERE", "AND", "OR", "NOT", "IN", "IS", "NULL", "AS",
        "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "OUTER", "CROSS", "ON",
        "GROUP", "BY", "ORDER", "ASC", "DESC", "HAVING", "LIMIT", "OFFSET",
        "DISTINCT", "COUNT", "SUM", "AVG", "MIN", "MAX", "CASE", "WHEN", "THEN", "ELSE", "END",
        "INSERT", "INTO", "VALUES", "UPDATE", "SET", "DELETE", "CREATE", "TABLE", "ALTER", "DROP",
        "UNION", "ALL", "EXISTS", "BETWEEN", "LIKE", "ILIKE", "CAST", "WITH", "RETURNING", "TOP"
    };

    private static List<SqlToken> TokenizeSql(string sql)
    {
        var tokens = new List<SqlToken>();
        var i = 0;

        while (i < sql.Length)
        {
            var ch = sql[i];
            if (char.IsWhiteSpace(ch))
            {
                i++;
                continue;
            }

            // Line comment --
            if (ch == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                var start = i;
                while (i < sql.Length && sql[i] != '\n')
                    i++;
                tokens.Add(new SqlToken(SqlTokenKind.Comment, sql[start..i].TrimEnd()));
                continue;
            }

            // Block comment /* ... */
            if (ch == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                var start = i;
                i += 2;
                while (i + 1 < sql.Length && !(sql[i] == '*' && sql[i + 1] == '/'))
                    i++;
                i = Math.Min(sql.Length, i + 2);
                tokens.Add(new SqlToken(SqlTokenKind.Comment, sql[start..i]));
                continue;
            }

            // Single or double quoted literal
            if (ch is '\'' or '"')
            {
                var quote = ch;
                var start = i++;
                while (i < sql.Length)
                {
                    if (sql[i] == quote)
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == quote)
                        {
                            i += 2;
                            continue;
                        }

                        i++;
                        break;
                    }

                    i++;
                }

                tokens.Add(new SqlToken(SqlTokenKind.Literal, sql[start..i]));
                continue;
            }

            // Identifier / keyword
            if (char.IsLetter(ch) || ch == '_')
            {
                var start = i++;
                while (i < sql.Length && (char.IsLetterOrDigit(sql[i]) || sql[i] is '_' or '$'))
                    i++;
                tokens.Add(new SqlToken(SqlTokenKind.Word, sql[start..i]));
                continue;
            }

            // Numeric literal
            if (char.IsDigit(ch))
            {
                var start = i++;
                while (i < sql.Length && (char.IsDigit(sql[i]) || sql[i] == '.'))
                    i++;
                tokens.Add(new SqlToken(SqlTokenKind.Literal, sql[start..i]));
                continue;
            }

            // Multi-char operators
            if (i + 1 < sql.Length)
            {
                var two = sql.Substring(i, 2);
                if (two is "<>" or "!=" or "<=" or ">=" or "||" or "::")
                {
                    tokens.Add(new SqlToken(SqlTokenKind.Symbol, two));
                    i += 2;
                    continue;
                }
            }

            tokens.Add(new SqlToken(SqlTokenKind.Symbol, ch.ToString()));
            i++;
        }

        return tokens;
    }

    private static void AppendSqlIndent(StringBuilder sb, int level)
    {
        for (var i = 0; i < level; i++)
            sb.Append("  ");
    }
}
