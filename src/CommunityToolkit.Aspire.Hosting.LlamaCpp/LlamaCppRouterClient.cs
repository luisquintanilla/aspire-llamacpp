using Aspire.Hosting.ApplicationModel;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CommunityToolkit.Aspire.Hosting.LlamaCpp;

/// <summary>
/// Minimal client for the llama.cpp router model management API (<c>/models</c>).
/// </summary>
internal static class LlamaCppRouterClient
{
    private static readonly HttpClient s_httpClient = new() { Timeout = TimeSpan.FromSeconds(30) };

    public static async Task<RouterModelStatus?> GetModelStatusAsync(LlamaCppModelResource model, CancellationToken cancellationToken)
    {
        using var request = await CreateRequestAsync(HttpMethod.Get, model.Parent, "/models", cancellationToken).ConfigureAwait(false);
        using var response = await s_httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var list = await response.Content.ReadFromJsonAsync<RouterModelList>(cancellationToken).ConfigureAwait(false);
        return list?.Data?.FirstOrDefault(m => string.Equals(m.Id, model.ServedModelName, StringComparison.Ordinal))?.Status;
    }

    public static Task<HttpResponseMessage> LoadAsync(LlamaCppModelResource model, CancellationToken cancellationToken) =>
        PostModelAsync(model, "/models/load", cancellationToken);

    public static Task<HttpResponseMessage> UnloadAsync(LlamaCppModelResource model, CancellationToken cancellationToken) =>
        PostModelAsync(model, "/models/unload", cancellationToken);

    private static async Task<HttpResponseMessage> PostModelAsync(LlamaCppModelResource model, string path, CancellationToken cancellationToken)
    {
        using var request = await CreateRequestAsync(HttpMethod.Post, model.Parent, path, cancellationToken).ConfigureAwait(false);
        request.Content = JsonContent.Create(new { model = model.ServedModelName });
        return await s_httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<HttpRequestMessage> CreateRequestAsync(HttpMethod method, ILlamaCppResource server, string path, CancellationToken cancellationToken)
    {
        var baseUri = new Uri(server.PrimaryEndpoint.Url);
        var request = new HttpRequestMessage(method, new Uri(baseUri, path));
        if (LlamaCppResourceExtensions.GetState(server).ApiKey is { } apiKey &&
            await apiKey.GetValueAsync(cancellationToken).ConfigureAwait(false) is { Length: > 0 } key)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        return request;
    }

    internal sealed class RouterModelList
    {
        [JsonPropertyName("data")]
        public List<RouterModel>? Data { get; set; }
    }

    internal sealed class RouterModel
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("status")]
        public RouterModelStatus? Status { get; set; }
    }

    internal sealed class RouterModelStatus
    {
        [JsonPropertyName("value")]
        public string? Value { get; set; }

        [JsonPropertyName("failed")]
        public bool Failed { get; set; }

        [JsonPropertyName("exit_code")]
        public int? ExitCode { get; set; }

        [JsonPropertyName("progress")]
        public JsonElement? Progress { get; set; }

        /// <summary>
        /// Gets the overall download progress (0-100) across all files, when the router reports it.
        /// </summary>
        public double? GetDownloadPercent()
        {
            if (Progress is not { ValueKind: JsonValueKind.Object } progress)
            {
                return null;
            }

            double done = 0, total = 0;
            foreach (var file in progress.EnumerateObject())
            {
                if (file.Value.ValueKind == JsonValueKind.Object &&
                    file.Value.TryGetProperty("done", out var d) && d.TryGetDouble(out var dv) &&
                    file.Value.TryGetProperty("total", out var t) && t.TryGetDouble(out var tv))
                {
                    done += dv;
                    total += tv;
                }
            }

            return total > 0 ? Math.Round(done * 100 / total, 1) : null;
        }
    }
}
