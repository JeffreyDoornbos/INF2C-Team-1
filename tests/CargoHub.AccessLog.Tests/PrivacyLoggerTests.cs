using CargoHub.Api.AccessLogging;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace CargoHub.AccessLog.Tests;

public sealed class PrivacyLoggerTests
{
    [Theory]
    [InlineData("API_KEY=FAKE_KEY_123")]
    [InlineData("Bearer FAKE_TOKEN_456")]
    [InlineData("password=FAKE_PASSWORD_789")]
    [InlineData("person@example.invalid")]
    [InlineData("Street 42, fictional-person")]
    [InlineData("secret\r\nFORGED_LOG_LINE")]
    public void FreeTextExceptionsScopesAndCategories_AreNeverRendered(string secret)
    {
        using var output = new StringWriter();
        using var provider = new PrivacyConsoleLoggerProvider(output);
        var logger = provider.CreateLogger(secret);
        using var scope = logger.BeginScope(secret);
        logger.Log(LogLevel.Error, new EventId(17, secret), secret, new Exception(secret),
            (_, _) => throw new InvalidOperationException("Formatter must never run"));
        var text = output.ToString();
        Assert.DoesNotContain(secret, text);
        var row = JsonDocument.Parse(text).RootElement;
        Assert.Equal(17, row.GetProperty("event_id").GetInt32());
        Assert.Equal("Error", row.GetProperty("level").GetString());
        Assert.Equal(4, row.EnumerateObject().Count());
        Assert.Single(text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void StorageFailure_PreservesSafeOperationalCode()
    {
        using var output = new StringWriter();
        using var provider = new PrivacyConsoleLoggerProvider(output);
        provider.CreateLogger("test").LogCritical(new EventId(7401, "unsafe"), new Exception("secret"), "secret");
        Assert.Equal("access_log_write_failed", JsonDocument.Parse(output.ToString()).RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain("secret", output.ToString());
    }
}
