using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CommunityToolkit.Aspire.LlamaCpp;

/// <summary>
/// A health check that probes the llama.cpp <c>/health</c> endpoint, which returns 200 once the server is ready.
/// </summary>
/// <param name="httpClient">The HTTP client used to probe the server.</param>
/// <param name="endpoint">The base endpoint of the llama.cpp server.</param>
internal sealed class LlamaCppHealthCheck(HttpClient httpClient, Uri endpoint) : IHealthCheck
{
    private readonly Uri _healthUri = new(new Uri(endpoint.AbsoluteUri.TrimEnd('/') + "/"), "health");

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await httpClient.GetAsync(_healthUri, cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode
                ? HealthCheckResult.Healthy()
                : new HealthCheckResult(context.Registration.FailureStatus, $"llama.cpp '/health' returned status code {(int)response.StatusCode}.");
        }
        catch (Exception ex)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "The llama.cpp '/health' request failed.", ex);
        }
    }
}
