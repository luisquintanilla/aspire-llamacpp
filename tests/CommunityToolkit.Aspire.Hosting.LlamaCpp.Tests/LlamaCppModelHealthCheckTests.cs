using Microsoft.Extensions.Diagnostics.HealthChecks;
using System.Text.Json;

namespace CommunityToolkit.Aspire.Hosting.LlamaCpp.Tests;

public class LlamaCppModelHealthCheckTests
{
    [Theory]
    [InlineData("""{"value":"loaded"}""", HealthStatus.Healthy, "is loaded")]
    [InlineData("""{"value":"loading"}""", HealthStatus.Unhealthy, "is loading")]
    [InlineData("""{"value":"unloaded","failed":true,"exit_code":1}""", HealthStatus.Unhealthy, "exit code 1")]
    [InlineData("""{"value":"downloading","progress":{"a.gguf":{"done":25,"total":100},"b.gguf":{"done":25,"total":100}}}""", HealthStatus.Unhealthy, "downloading (25%)")]
    [InlineData("""{"value":"downloading"}""", HealthStatus.Unhealthy, "is downloading")]
    public void EvaluateMapsRouterStatus(string statusJson, HealthStatus expected, string expectedDescription)
    {
        var status = JsonSerializer.Deserialize<LlamaCppRouterClient.RouterModelStatus>(statusJson);

        var result = LlamaCppModelHealthCheck.Evaluate("chat", status);

        Assert.Equal(expected, result.Status);
        Assert.Contains(expectedDescription, result.Description);
    }

    [Fact]
    public void EvaluateReportsMissingModel()
    {
        var result = LlamaCppModelHealthCheck.Evaluate("chat", null);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Contains("isn't listed", result.Description);
    }
}
