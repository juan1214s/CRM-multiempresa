using Crm.Infrastructure;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Crm.Tests;

public class AwsSecretsConfigurationTests
{
    [Fact]
    public void DbSecret_BuildsNpgsqlConnectionStringWithRequiredTls()
    {
        var options = new AwsConfigurationOptions { DbSecretId = "crm/prod/db-app" };
        var secrets = new Dictionary<string, string>
        {
            ["crm/prod/db-app"] = """
                {"host":"rds.internal","port":5433,"dbname":"crm","username":"crm_app","password":"super-secret-password"}
                """
        };

        var config = new ConfigurationBuilder()
            .Add(new AwsSecretsConfigurationSource(options, id => secrets[id]))
            .Build();

        var parsed = new NpgsqlConnectionStringBuilder(config.GetConnectionString("Crm"));
        Assert.Equal("rds.internal", parsed.Host);
        Assert.Equal(5433, parsed.Port);
        Assert.Equal("crm", parsed.Database);
        Assert.Equal("crm_app", parsed.Username);
        Assert.Equal("super-secret-password", parsed.Password);
        Assert.Equal(SslMode.Require, parsed.SslMode);
    }

    [Fact]
    public void DbSecret_AppliesDbHostOverrideForRdsProxy()
    {
        var options = new AwsConfigurationOptions
        {
            DbSecretId = "crm/prod/db-app",
            DbHostOverride = "proxy.rds.internal"
        };
        var secrets = new Dictionary<string, string>
        {
            ["crm/prod/db-app"] = """
                {"host":"rds-direct.internal","dbname":"crm","username":"crm_app","password":"pwd"}
                """
        };

        var config = new ConfigurationBuilder()
            .Add(new AwsSecretsConfigurationSource(options, id => secrets[id]))
            .Build();

        var parsed = new NpgsqlConnectionStringBuilder(config.GetConnectionString("Crm"));
        Assert.Equal("proxy.rds.internal", parsed.Host);
        Assert.Equal(5432, parsed.Port);
        Assert.Equal(SslMode.Require, parsed.SslMode);
    }

    [Fact]
    public void DbSecret_MissingRequiredField_ThrowsWithoutLeakingPassword()
    {
        var options = new AwsConfigurationOptions { DbSecretId = "crm/prod/db-app" };
        var secrets = new Dictionary<string, string>
        {
            ["crm/prod/db-app"] = """{"host":"rds.internal","username":"crm_app","password":"do-not-leak-password"}"""
        };

        var ex = Assert.Throws<InvalidOperationException>(() =>
            new ConfigurationBuilder()
                .Add(new AwsSecretsConfigurationSource(options, id => secrets[id]))
                .Build());

        Assert.Contains("dbname", ex.Message);
        Assert.DoesNotContain("do-not-leak-password", ex.Message);
    }

    [Theory]
    [InlineData("secreto-plano", "secreto-plano")]
    [InlineData("""{"secret":"secreto-json"}""", "secreto-json")]
    public void OriginVerifySecret_SupportsPlainTextAndJsonObject(string raw, string expected)
    {
        var options = new AwsConfigurationOptions { OriginVerifySecretId = "crm/prod/origin-verify" };
        var secrets = new Dictionary<string, string> { ["crm/prod/origin-verify"] = raw };

        var config = new ConfigurationBuilder()
            .Add(new AwsSecretsConfigurationSource(options, id => secrets[id]))
            .Build();

        Assert.Equal(expected, config["OriginVerify:Secret"]);
    }

    [Fact]
    public void AdminKeySecret_LoadsIntoAdminKey()
    {
        var options = new AwsConfigurationOptions { AdminKeySecretId = "crm/prod/admin-key" };
        var secrets = new Dictionary<string, string> { ["crm/prod/admin-key"] = """{"value":"admin-secret-123"}""" };

        var config = new ConfigurationBuilder()
            .Add(new AwsSecretsConfigurationSource(options, id => secrets[id]))
            .Build();

        Assert.Equal("admin-secret-123", config["Admin:Key"]);
    }

    [Fact]
    public void AddAwsConfiguration_WithoutAwsSettings_DoesNotAddAwsSources()
    {
        var builder = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Crm"] = "local-cs" });
        var initialCount = builder.Sources.Count;

        builder.AddAwsConfiguration();
        var config = builder.Build();

        Assert.Equal(initialCount, builder.Sources.Count);
        Assert.Equal("local-cs", config.GetConnectionString("Crm"));
    }
}
