using System.IO;
using RustCommandCenter.Services;
using Xunit;

namespace RustCommandCenter.Tests;

public sealed class NetDevToolsServiceTests : IDisposable
{
    private readonly string _tempDir;

    public NetDevToolsServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "RustCommandCenterNetDevTests_" + Guid.NewGuid().ToString("N"));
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
    public void ParseAndSaveEnvFile_DetectsSecretsAndHandlesProfiles()
    {
        var service = new NetDevToolsService();
        var envPath = Path.Combine(_tempDir, ".env");
        var prodPath = Path.Combine(_tempDir, ".env.prod");

        File.WriteAllText(envPath, """
            # Comment line
            APP_NAME=RustCommandCenter
            export API_KEY="sk-live-secret-123"
            DB_PASSWORD='super_secret_password'
            DATABASE_URL=postgres://user:pass@localhost/db
            LOG_LEVEL=info
            """);

        File.WriteAllText(prodPath, "APP_NAME=RustCommandCenterProd\n");

        var entries = service.ParseEnvFile(envPath);
        Assert.Equal(5, entries.Count);

        var appName = Assert.Single(entries, e => e.Key == "APP_NAME");
        Assert.Equal("RustCommandCenter", appName.Value);
        Assert.False(appName.IsSecret);

        var apiKey = Assert.Single(entries, e => e.Key == "API_KEY");
        Assert.Equal("sk-live-secret-123", apiKey.Value);
        Assert.True(apiKey.IsSecret);

        var dbPass = Assert.Single(entries, e => e.Key == "DB_PASSWORD");
        Assert.Equal("super_secret_password", dbPass.Value);
        Assert.True(dbPass.IsSecret);

        var dbUrl = Assert.Single(entries, e => e.Key == "DATABASE_URL");
        Assert.True(dbUrl.IsSecret);

        var logLevel = Assert.Single(entries, e => e.Key == "LOG_LEVEL");
        Assert.False(logLevel.IsSecret);

        // Save round-trip with space quoting
        var savedPath = Path.Combine(_tempDir, ".env.saved");
        service.SaveEnvFile(savedPath, new[]
        {
            new EnvEntry { Key = "GREETING", Value = "hello world", IsSecret = false },
            new EnvEntry { Key = "AUTH_TOKEN", Value = "tok_999", IsSecret = true }
        });
        var reloaded = service.ParseEnvFile(savedPath);
        Assert.Equal(2, reloaded.Count);
        Assert.Equal("hello world", reloaded[0].Value);
        Assert.True(reloaded[1].IsSecret);

        // Profile discovery & switching
        var profiles = service.FindEnvProfiles(_tempDir);
        Assert.Contains(".env", profiles);
        Assert.Contains(".env.prod", profiles);

        service.SwitchEnvProfile(_tempDir, ".env.prod");
        var switched = service.ParseEnvFile(envPath);
        Assert.Single(switched);
        Assert.Equal("RustCommandCenterProd", switched[0].Value);
    }

    [Fact]
    public void BuildSshCommand_FormatsDefaultCustomPortAndLocalForward()
    {
        var service = new NetDevToolsService();

        var simple = service.BuildSshCommand(new SshProfile
        {
            Name = "Default",
            Host = "192.168.1.50",
            Port = 22,
            User = "harun"
        });
        Assert.Equal("ssh harun@192.168.1.50", simple);

        var full = service.BuildSshCommand(new SshProfile
        {
            Name = "Prod Tunnel",
            Host = "prod.example.com",
            Port = 2222,
            User = "deploy",
            LocalForward = "8080:127.0.0.1:80"
        });
        Assert.Equal("ssh -p 2222 -L 8080:127.0.0.1:80 deploy@prod.example.com", full);

        var noHost = service.BuildSshCommand(new SshProfile { Host = "   " });
        Assert.Equal(string.Empty, noHost);
    }
}
