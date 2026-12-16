using System.IO;
using System.Text.RegularExpressions;
using RustCommandCenter.Services;
using Xunit;

namespace RustCommandCenter.Tests;

public sealed class MicroToolsServiceTests : IDisposable
{
    private readonly string _tempDir;

    public MicroToolsServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "RustCommandCenterMicroToolsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Ignore temp cleanup errors
        }
    }

    [Fact]
    public void GeneratePassword_RespectsLengthAndEnabledCharsets()
    {
        var full = MicroToolsService.GeneratePassword(24, upper: true, lower: true, digits: true, symbols: true);
        Assert.Equal(24, full.Length);
        Assert.Contains(full, char.IsUpper);
        Assert.Contains(full, char.IsLower);
        Assert.Contains(full, char.IsDigit);
        Assert.Contains(full, c => !char.IsLetterOrDigit(c));

        var digitsOnly = MicroToolsService.GeneratePassword(16, upper: false, lower: false, digits: true, symbols: false);
        Assert.Equal(16, digitsOnly.Length);
        Assert.All(digitsOnly, c => Assert.True(char.IsDigit(c)));

        var fallbackLower = MicroToolsService.GeneratePassword(12, upper: false, lower: false, digits: false, symbols: false);
        Assert.Equal(12, fallbackLower.Length);
        Assert.All(fallbackLower, c => Assert.True(char.IsLower(c)));

        Assert.Equal(string.Empty, MicroToolsService.GeneratePassword(0));
        Assert.Equal(string.Empty, MicroToolsService.GeneratePassword(-5));
    }

    [Fact]
    public void GenerateUuid_ReturnsValidUniqueUuidV4()
    {
        var uuid1 = MicroToolsService.GenerateUuid();
        var uuid2 = MicroToolsService.GenerateUuid();

        Assert.NotEqual(uuid1, uuid2);
        Assert.True(Guid.TryParse(uuid1, out _));
        Assert.Matches(
            new Regex("^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$", RegexOptions.IgnoreCase),
            uuid1);
    }

    [Fact]
    public void FormatJson_SupportsPrettyMinifyAndInvalidErrors()
    {
        var compactInput = "{\"app\":\"RustCommandCenter\",\"version\":6,\"tags\":[\"fast\",\"catppuccin\"]}";

        var pretty = MicroToolsService.FormatJson(compactInput, indented: true);
        Assert.True(pretty.Ok);
        Assert.Empty(pretty.Error);
        Assert.Contains(Environment.NewLine, pretty.Output);
        Assert.Contains("\"app\": \"RustCommandCenter\"", pretty.Output);

        var minified = MicroToolsService.FormatJson(pretty.Output, indented: false);
        Assert.True(minified.Ok);
        Assert.Empty(minified.Error);
        Assert.DoesNotContain("\n", minified.Output);
        Assert.Equal(compactInput, minified.Output);

        var invalid = MicroToolsService.FormatJson("{ invalid json }");
        Assert.False(invalid.Ok);
        Assert.Empty(invalid.Output);
        Assert.False(string.IsNullOrWhiteSpace(invalid.Error));

        var empty = MicroToolsService.FormatJson("   ");
        Assert.False(empty.Ok);
        Assert.False(string.IsNullOrWhiteSpace(empty.Error));
    }

    [Fact]
    public void Base64_And_Url_RoundTripAndErrors()
    {
        const string sample = "Rust Command Center v6.0 — Türkçe & Özel: a=1&b=2/test?q=şğüöç";

        var b64 = MicroToolsService.Base64Encode(sample);
        Assert.False(string.IsNullOrWhiteSpace(b64));
        var decodedB64 = MicroToolsService.Base64Decode(b64);
        Assert.True(decodedB64.Ok);
        Assert.Equal(sample, decodedB64.Output);

        var invalidB64 = MicroToolsService.Base64Decode("!!!not-valid-base64!!!");
        Assert.False(invalidB64.Ok);
        Assert.False(string.IsNullOrWhiteSpace(invalidB64.Error));

        var emptyB64 = MicroToolsService.Base64Decode("   ");
        Assert.False(emptyB64.Ok);
        Assert.Equal(string.Empty, MicroToolsService.Base64Encode(string.Empty));

        var urlEncoded = MicroToolsService.UrlEncode(sample);
        Assert.DoesNotContain(" ", urlEncoded);
        Assert.Equal(sample, MicroToolsService.UrlDecode(urlEncoded));
        Assert.Equal(string.Empty, MicroToolsService.UrlEncode(string.Empty));
        Assert.Equal(string.Empty, MicroToolsService.UrlDecode(string.Empty));
    }

    [Fact]
    public async Task ComputeTextAndFileHashes_AndCompareHash_MatchKnownVectors()
    {
        const string text = "hello";
        const string expectedSha256 = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824";
        const string expectedSha1 = "aaf4c61ddcc5e8a2dabede0f3b482cd9aea9434d";
        const string expectedMd5 = "5d41402abc4b2a76b9719d911017c592";

        var textHashes = MicroToolsService.ComputeTextHashes(text);
        Assert.Equal(expectedSha256, textHashes.Sha256);
        Assert.Equal(expectedSha1, textHashes.Sha1);
        Assert.Equal(expectedMd5, textHashes.Md5);

        var filePath = Path.Combine(_tempDir, "sample.txt");
        await File.WriteAllTextAsync(filePath, text);
        var fileHashes = await MicroToolsService.ComputeFileHashesAsync(filePath);
        Assert.Equal(expectedSha256, fileHashes.Sha256);
        Assert.Equal(expectedSha1, fileHashes.Sha1);
        Assert.Equal(expectedMd5, fileHashes.Md5);

        Assert.True(MicroToolsService.CompareHash(fileHashes.Sha256, "  " + expectedSha256.ToUpperInvariant() + "  "));
        Assert.False(MicroToolsService.CompareHash(fileHashes.Sha256, expectedMd5));
        Assert.False(MicroToolsService.CompareHash(fileHashes.Sha256, ""));
        Assert.False(MicroToolsService.CompareHash("", expectedSha256));

        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            MicroToolsService.ComputeFileHashesAsync(Path.Combine(_tempDir, "missing.bin")));
    }

    [Fact]
    public void ConvertTimestamp_HandlesUnixSecondsMillisecondsIsoAndInvalid()
    {
        var fromSeconds = MicroToolsService.ConvertTimestamp("1700000000");
        Assert.True(fromSeconds.Ok);
        Assert.Contains("2023-11-14T22:13:20Z", fromSeconds.Result);
        Assert.Contains("(sn)", fromSeconds.Result);

        var fromMillis = MicroToolsService.ConvertTimestamp("1700000000000");
        Assert.True(fromMillis.Ok);
        Assert.Contains("2023-11-14T22:13:20Z", fromMillis.Result);
        Assert.Contains("(ms)", fromMillis.Result);

        var fromIso = MicroToolsService.ConvertTimestamp("2023-11-14T22:13:20Z");
        Assert.True(fromIso.Ok);
        Assert.Contains("1700000000", fromIso.Result);
        Assert.Contains("1700000000000", fromIso.Result);

        var invalid = MicroToolsService.ConvertTimestamp("not-a-timestamp");
        Assert.False(invalid.Ok);
        Assert.False(string.IsNullOrWhiteSpace(invalid.Error));

        var empty = MicroToolsService.ConvertTimestamp("   ");
        Assert.False(empty.Ok);
    }

    [Fact]
    public void ConvertHexColor_HandlesSixCharThreeCharAndInvalid()
    {
        var mochaBlue = MicroToolsService.ConvertHexColor("#89B4FA");
        Assert.True(mochaBlue.Ok);
        Assert.Equal(137, mochaBlue.R);
        Assert.Equal(180, mochaBlue.G);
        Assert.Equal(250, mochaBlue.B);
        Assert.Equal("rgb(137, 180, 250)", mochaBlue.CssRgb);
        Assert.Equal("hsl(217, 92%, 76%)", mochaBlue.CssHsl);

        var shorthand = MicroToolsService.ConvertHexColor("F0A");
        Assert.True(shorthand.Ok);
        Assert.Equal(255, shorthand.R);
        Assert.Equal(0, shorthand.G);
        Assert.Equal(170, shorthand.B);
        Assert.Equal("rgb(255, 0, 170)", shorthand.CssRgb);
        Assert.Equal("hsl(320, 100%, 50%)", shorthand.CssHsl);

        var black = MicroToolsService.ConvertHexColor("#000000");
        Assert.True(black.Ok);
        Assert.Equal("rgb(0, 0, 0)", black.CssRgb);
        Assert.Equal("hsl(0, 0%, 0%)", black.CssHsl);

        var invalid = MicroToolsService.ConvertHexColor("#ZZZZZZ");
        Assert.False(invalid.Ok);
        Assert.False(string.IsNullOrWhiteSpace(invalid.Error));

        var empty = MicroToolsService.ConvertHexColor("");
        Assert.False(empty.Ok);
    }

    [Fact]
    public void DecodeJwt_DecodesHeaderPayloadAndChecksExpiry()
    {
        static string ToBase64Url(string text) =>
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text))
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');

        var header = ToBase64Url("{\"alg\":\"HS256\",\"typ\":\"JWT\"}");

        // Expired token (exp in the past)
        var pastExp = DateTimeOffset.UtcNow.AddHours(-2).ToUnixTimeSeconds();
        var expiredPayload = ToBase64Url($"{{\"sub\":\"user1\",\"exp\":{pastExp}}}");
        var expiredRes = MicroToolsService.DecodeJwt($"Bearer {header}.{expiredPayload}.sig");
        Assert.True(expiredRes.Ok);
        Assert.True(expiredRes.IsExpired);
        Assert.Contains("HS256", expiredRes.HeaderJson);
        Assert.Contains("user1", expiredRes.PayloadJson);
        Assert.Contains("Süresi dolmuş", expiredRes.ExpiryStatus);

        // Valid future token (exp in the future)
        var futureExp = DateTimeOffset.UtcNow.AddHours(3).ToUnixTimeSeconds();
        var validPayload = ToBase64Url($"{{\"sub\":\"user2\",\"exp\":{futureExp}}}");
        var validRes = MicroToolsService.DecodeJwt($"{header}.{validPayload}.sig");
        Assert.True(validRes.Ok);
        Assert.False(validRes.IsExpired);
        Assert.Contains("Geçerli", validRes.ExpiryStatus);

        // No exp claim
        var noExpPayload = ToBase64Url("{\"sub\":\"user3\"}");
        var noExpRes = MicroToolsService.DecodeJwt($"{header}.{noExpPayload}.sig");
        Assert.True(noExpRes.Ok);
        Assert.False(noExpRes.IsExpired);
        Assert.Contains("exp", noExpRes.ExpiryStatus);

        // Invalid token
        var invalidRes = MicroToolsService.DecodeJwt("not-a-jwt");
        Assert.False(invalidRes.Ok);
        Assert.False(string.IsNullOrWhiteSpace(invalidRes.Error));
    }

    [Fact]
    public void EvaluateRegex_ReturnsMatchesGroupsAndHandlesErrors()
    {
        var result = MicroToolsService.EvaluateRegex(
            @"(?<key>[a-z]+)=(\d+)",
            "Alpha=10 beta=20 GAMMA=30",
            ignoreCase: true);

        Assert.True(result.Ok);
        Assert.Equal(3, result.MatchCount);
        Assert.Equal(3, result.MatchDetails.Count);
        Assert.Contains("key=\"Alpha\"", result.MatchDetails[0]);
        Assert.Contains("G1=\"10\"", result.MatchDetails[0]);
        Assert.Contains("key=\"GAMMA\"", result.MatchDetails[2]);

        var caseSensitive = MicroToolsService.EvaluateRegex(
            @"(?<key>[a-z]+)=(\d+)",
            "Alpha=10 beta=20",
            ignoreCase: false);
        Assert.True(caseSensitive.Ok);
        Assert.Equal(2, caseSensitive.MatchCount); // "lpha=10" and "beta=20"

        var invalid = MicroToolsService.EvaluateRegex("[unclosed", "test", ignoreCase: false);
        Assert.False(invalid.Ok);
        Assert.False(string.IsNullOrWhiteSpace(invalid.Error));

        var empty = MicroToolsService.EvaluateRegex("", "test", ignoreCase: false);
        Assert.False(empty.Ok);
    }

    [Fact]
    public void ExplainCron_ReturnsTurkishDescriptionAndFiveNextRuns()
    {
        var result = MicroToolsService.ExplainCron("*/15 * * * *");
        Assert.True(result.Ok);
        Assert.False(string.IsNullOrWhiteSpace(result.TurkishDescription));
        Assert.Equal(5, result.Next5Runs.Count);

        for (var i = 1; i < result.Next5Runs.Count; i++)
        {
            Assert.True(result.Next5Runs[i] > result.Next5Runs[i - 1]);
            Assert.Equal(TimeSpan.FromMinutes(15), result.Next5Runs[i] - result.Next5Runs[i - 1]);
        }

        var daily = MicroToolsService.ExplainCron("30 9 * * 1-5");
        Assert.True(daily.Ok);
        Assert.False(string.IsNullOrWhiteSpace(daily.TurkishDescription));
        Assert.Equal(5, daily.Next5Runs.Count);
        Assert.All(daily.Next5Runs, dt =>
        {
            Assert.Equal(9, dt.Hour);
            Assert.Equal(30, dt.Minute);
            Assert.InRange((int)dt.DayOfWeek, 1, 5);
        });

        var invalid = MicroToolsService.ExplainCron("* * *");
        Assert.False(invalid.Ok);
        Assert.False(string.IsNullOrWhiteSpace(invalid.Error));
    }

    [Fact]
    public void XmlJsonYamlAndSqlConverters_WorkCleanly()
    {
        // XML -> JSON -> XML
        var xmlInput = "<app><name>RustCommandCenter</name><version>7.0</version></app>";
        var xmlToJson = MicroToolsService.XmlToJson(xmlInput);
        Assert.True(xmlToJson.Ok);
        Assert.Contains("RustCommandCenter", xmlToJson.Output);
        Assert.Contains("7.0", xmlToJson.Output);

        var jsonToXml = MicroToolsService.JsonToXml(xmlToJson.Output);
        Assert.True(jsonToXml.Ok);
        Assert.Contains("<name>RustCommandCenter</name>", jsonToXml.Output);
        Assert.Contains("<version>7.0</version>", jsonToXml.Output);

        Assert.False(MicroToolsService.XmlToJson("<broken>").Ok);
        Assert.False(MicroToolsService.JsonToXml("{bad}").Ok);

        // YAML -> JSON -> YAML
        var yamlInput = "app: RustCommandCenter\nversion: 7\nenabled: true\ntags:\n  - fast\n  - native\n";
        var yamlToJson = MicroToolsService.YamlToJson(yamlInput);
        Assert.True(yamlToJson.Ok);
        Assert.Contains("\"app\": \"RustCommandCenter\"", yamlToJson.Output);
        Assert.Contains("\"fast\"", yamlToJson.Output);

        var jsonToYaml = MicroToolsService.JsonToYaml(yamlToJson.Output);
        Assert.True(jsonToYaml.Ok);
        Assert.Contains("app: RustCommandCenter", jsonToYaml.Output);
        Assert.Contains("- fast", jsonToYaml.Output);

        // SQL Format
        var sql = MicroToolsService.FormatSql("select id, name from users where active = 1 and role = 'admin' order by name;");
        Assert.True(sql.Ok);
        Assert.Contains("SELECT", sql.Output);
        Assert.Contains("FROM", sql.Output);
        Assert.Contains("WHERE", sql.Output);
        Assert.Contains("ORDER BY", sql.Output);
        Assert.Contains(Environment.NewLine, sql.Output);

        Assert.False(MicroToolsService.FormatSql("   ").Ok);
    }
}
