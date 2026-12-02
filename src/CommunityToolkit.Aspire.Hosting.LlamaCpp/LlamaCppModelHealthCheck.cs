using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CommunityToolkit.Aspire.Hosting.LlamaCpp;

/// <summary>
/// Reports a llama.cpp model as healthy once the router lists it as <c>loaded</c>.
/// </summary>
/// <remarks>
/// While the model downloads, loads, or fails, the description explains why, including download progress and exit codes.
/// </remarks>
internal sealed class LlamaCppModelHealthCheck(LlamaCppModelResource model) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var status = await LlamaCppRouterClient.GetModelStatusAsync(model, cancellationToken).ConfigureAwait(false);
            return Evaluate(model.ServedModelName, status);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return HealthCheckResult.Unhealthy($"Unable to query the llama.cpp router for model '{model.ServedModelName}': {ex.Message}", ex);
        }
    }

    internal static HealthCheckResult Evaluate(string servedModelName, LlamaCppRouterClient.RouterModelStatus? status)
    {
        if (status is null)
        {
            return HealthCheckResult.Unhealthy($"Model '{servedModelName}' isn't listed by the llama.cpp router yet.");
        }

        if (status.Failed)
        {
            return HealthCheckResult.Unhealthy($"Model '{servedModelName}' failed to load (exit code {status.ExitCode?.ToString() ?? "unknown"}). Check the server logs.");
        }

        return status.Value switch
        {
            "loaded" => HealthCheckResult.Healthy($"Model '{servedModelName}' is loaded."),
            "downloading" when status.GetDownloadPercent() is { } percent =>
                HealthCheckResult.Unhealthy($"Model '{servedModelName}' is downloading ({percent}%)."),
            { } value => HealthCheckResult.Unhealthy($"Model '{servedModelName}' is {value}."),
            null => HealthCheckResult.Unhealthy($"Model '{servedModelName}' has an unknown status."),
        };
    }
}
