using Aspire.Hosting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using System.Data.Common;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;

namespace CommunityToolkit.Aspire.Hosting.LlamaCpp.EndToEndTests;

/// <summary>
/// Runs the Minimal sample with tiny GGUF models against the real CPU llama.cpp container (requires Docker), or against
/// a native server (requires <c>llama-server</c> or the llama.app <c>llama</c> CLI on PATH). Skipped when unavailable.
/// </summary>
public class MinimalAppHostTests
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(15);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RouterServesChatAndEmbeddingModelsToReferencingProject(bool local)
    {
        if (local)
        {
            Assert.SkipUnless(IsOnPath("llama-server") || IsOnPath("llama"), "llama-server or the llama CLI must be on PATH for the local end-to-end test.");
        }
        else
        {
            Assert.SkipUnless(IsDockerAvailable(), "Docker is required for end-to-end tests.");
        }

        var cancellationToken = TestContext.Current.CancellationToken;
        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.Minimal_AppHost>([$"--LlamaCpp:Local={local}"], cancellationToken);
        await using var app = await appHost.BuildAsync(cancellationToken);
        var notifications = app.Services.GetRequiredService<ResourceNotificationService>();

        await app.StartAsync(cancellationToken);

        await notifications.WaitForResourceHealthyAsync("llamacpp", cancellationToken).WaitAsync(StartupTimeout, cancellationToken);
        var chat = await notifications.WaitForResourceHealthyAsync("chat", cancellationToken).WaitAsync(StartupTimeout, cancellationToken);
        var embed = await notifications.WaitForResourceHealthyAsync("embed", cancellationToken).WaitAsync(StartupTimeout, cancellationToken);
        Assert.Equal(HealthStatus.Healthy, chat.Snapshot.HealthStatus);
        Assert.Equal(HealthStatus.Healthy, embed.Snapshot.HealthStatus);

        // The client project runs one chat completion and one embedding through the client integration.
        await notifications.WaitForResourceAsync("client", KnownResourceStates.TerminalStates, cancellationToken)
            .WaitAsync(TimeSpan.FromMinutes(5), cancellationToken);
        Assert.True(notifications.TryGetCurrentState("client", out var client));
        Assert.Equal(KnownResourceStates.Finished, client.Snapshot.State?.Text);
        Assert.Equal(0, client.Snapshot.ExitCode);

        var connection = new DbConnectionStringBuilder
        {
            ConnectionString = await app.GetConnectionStringAsync("embed", cancellationToken),
        };
        Assert.Equal("embed", connection["Model"]);

        using var http = app.CreateHttpClient("llamacpp");

        using var models = JsonDocument.Parse(await http.GetStringAsync("/models", cancellationToken));
        var statuses = models.RootElement.GetProperty("data").EnumerateArray()
            .ToDictionary(m => m.GetProperty("id").GetString()!, m => m.GetProperty("status").GetProperty("value").GetString());
        Assert.Equal("loaded", statuses["chat"]);
        Assert.Equal("loaded", statuses["embed"]);

        using var embeddingResponse = await http.PostAsJsonAsync("/v1/embeddings", new { model = "embed", input = "hello" }, cancellationToken);
        embeddingResponse.EnsureSuccessStatusCode();
        using var embedding = JsonDocument.Parse(await embeddingResponse.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal(384, embedding.RootElement.GetProperty("data")[0].GetProperty("embedding").GetArrayLength());
    }

    private static bool IsOnPath(string name)
    {
        var extensions = OperatingSystem.IsWindows() ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE").Split(';') : [""];
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(dir => extensions.Any(ext => File.Exists(Path.Combine(dir, name + ext))));
    }

    private static bool IsDockerAvailable()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("docker", "info")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });

            if (process is null)
            {
                return false;
            }

            process.WaitForExit(TimeSpan.FromSeconds(30));
            return process.HasExited && process.ExitCode == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
