using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CommunityToolkit.Aspire.LlamaCpp.Tests;

public class AddLlamaCppClientTests
{
    private const string ConnectionName = "LlamaCpp";
    private const string Endpoint = "http://localhost:8080";
    private const string Model = "chat";

    [Fact]
    public void AddChatClientRegistersResolvableChatClient()
    {
        var builder = CreateBuilder();
        builder.AddLlamaCppClient(ConnectionName, s => s.Model = Model).AddChatClient();

        using var host = builder.Build();

        Assert.NotNull(host.Services.GetRequiredService<IChatClient>());
    }

    [Fact]
    public void AddChatClientAppendsV1AndUsesServedModel()
    {
        var builder = CreateBuilder();
        builder.AddLlamaCppClient(ConnectionName, s =>
        {
            s.Model = Model;
            s.DisableTracing = true;
        }).AddChatClient();

        using var host = builder.Build();
        var metadata = host.Services.GetRequiredService<IChatClient>().GetService<ChatClientMetadata>();

        Assert.NotNull(metadata);
        Assert.Equal($"{Endpoint}/v1", metadata.ProviderUri!.AbsoluteUri.TrimEnd('/'));
        Assert.Equal(Model, metadata.DefaultModelId);
    }

    [Fact]
    public void AddChatClientModelIdOverridesSettings()
    {
        var builder = CreateBuilder(connectionString: $"{Endpoint};Model=from-connection");
        builder.AddLlamaCppClient(ConnectionName, s =>
        {
            s.Model = "from-settings";
            s.DisableTracing = true;
        }).AddChatClient("from-argument");

        using var host = builder.Build();
        var metadata = host.Services.GetRequiredService<IChatClient>().GetService<ChatClientMetadata>();

        Assert.Equal("from-argument", metadata?.DefaultModelId);
    }

    [Fact]
    public void AddChatClientWithoutModelThrowsOnResolve()
    {
        var builder = CreateBuilder();
        builder.AddLlamaCppClient(ConnectionName).AddChatClient();

        using var host = builder.Build();

        var exception = Assert.Throws<InvalidOperationException>(() => host.Services.GetRequiredService<IChatClient>());
        Assert.Contains("Model", exception.Message);
        Assert.Contains("connection string", exception.Message);
    }

    [Fact]
    public void AddChatClientWithoutApiKeyUsesPlaceholder()
    {
        var builder = CreateBuilder();
        var clientBuilder = builder.AddLlamaCppClient(ConnectionName, s => s.Model = Model);
        clientBuilder.AddChatClient();

        using var host = builder.Build();

        Assert.Null(clientBuilder.Settings.Key);
        Assert.Null(Record.Exception(() => host.Services.GetRequiredService<IChatClient>()));
    }

    [Fact]
    public void AddLlamaCppClientResolvesEndpointFromConnectionString()
    {
        var builder = CreateBuilder();
        var clientBuilder = builder.AddLlamaCppClient(ConnectionName);

        Assert.Equal(new Uri(Endpoint), clientBuilder.Settings.Endpoint);
        Assert.Equal(ConnectionName, clientBuilder.ConnectionName);
        Assert.Null(clientBuilder.ServiceKey);
    }

    [Fact]
    public void AddChatClientUsesModelFromConnectionString()
    {
        var builder = CreateBuilder(connectionString: $"{Endpoint};Model={Model}");
        builder.AddLlamaCppClient(ConnectionName, s => s.DisableTracing = true).AddChatClient();

        using var host = builder.Build();
        var metadata = host.Services.GetRequiredService<IChatClient>().GetService<ChatClientMetadata>();

        Assert.Equal(Model, metadata?.DefaultModelId);
    }

    [Fact]
    public void AddKeyedChatClientUsesModelFromConnectionString()
    {
        var builder = CreateBuilder(connectionString: $"{Endpoint};Model={Model}");
        builder.AddKeyedLlamaCppClient("chat", ConnectionName, s => s.DisableTracing = true).AddKeyedChatClient();

        using var host = builder.Build();
        var metadata = host.Services.GetRequiredKeyedService<IChatClient>("chat").GetService<ChatClientMetadata>();

        Assert.Equal(Model, metadata?.DefaultModelId);
    }

    [Fact]
    public void AddKeyedChatClientModelIdOverridesSettingsAndConnectionString()
    {
        var builder = CreateBuilder(connectionString: $"{Endpoint};Model=from-connection");
        builder.AddKeyedLlamaCppClient("chat", ConnectionName, s =>
        {
            s.Model = "from-settings";
            s.DisableTracing = true;
        }).AddKeyedChatClient("from-argument");

        using var host = builder.Build();
        var metadata = host.Services.GetRequiredKeyedService<IChatClient>("chat").GetService<ChatClientMetadata>();

        Assert.Equal("from-argument", metadata?.DefaultModelId);
    }

    [Fact]
    public void ConfiguredModelOverridesConnectionStringForDefaultAndKeyedClients()
    {
        var builder = CreateBuilder(new Dictionary<string, string?>
        {
            ["Aspire:LlamaCpp:Model"] = "shared-model",
            [$"Aspire:LlamaCpp:{ConnectionName}:Model"] = "connection-model",
        }, connectionString: $"{Endpoint};Model=from-connection-string");

        var defaultClient = builder.AddLlamaCppClient(ConnectionName);
        var keyedClient = builder.AddKeyedLlamaCppClient("chat", ConnectionName);

        Assert.Equal("connection-model", defaultClient.Settings.Model);
        Assert.Equal("connection-model", keyedClient.Settings.Model);
    }

    [Fact]
    public void AddLlamaCppClientBindsSettingsFromConfiguration()
    {
        var builder = CreateBuilder(new Dictionary<string, string?>
        {
            ["Aspire:LlamaCpp:DisableTracing"] = "true",
            [$"Aspire:LlamaCpp:{ConnectionName}:Model"] = Model,
            [$"Aspire:LlamaCpp:{ConnectionName}:Key"] = "from-config",
        }, connectionString: $"{Endpoint};Model=from-connection");

        var clientBuilder = builder.AddLlamaCppClient(ConnectionName);

        Assert.Equal(Model, clientBuilder.Settings.Model);
        Assert.Equal("from-config", clientBuilder.Settings.Key);
        Assert.True(clientBuilder.Settings.DisableTracing);
        Assert.True(clientBuilder.DisableTracing);
    }

    [Fact]
    public void AddLlamaCppClientConfigureCallbackOverridesConfiguration()
    {
        var builder = CreateBuilder(new Dictionary<string, string?>
        {
            [$"Aspire:LlamaCpp:{ConnectionName}:Model"] = "from-config",
        }, connectionString: $"{Endpoint};Model=from-connection");

        var clientBuilder = builder.AddLlamaCppClient(ConnectionName, s => s.Model = "from-callback");

        Assert.Equal("from-callback", clientBuilder.Settings.Model);
    }

    [Fact]
    public void AddLlamaCppClientMissingEndpointThrows()
    {
        var builder = CreateBuilder(connectionString: null);

        var exception = Assert.Throws<InvalidOperationException>(() => builder.AddLlamaCppClient(ConnectionName));

        Assert.Contains(ConnectionName, exception.Message);
    }

    [Fact]
    public void AddLlamaCppClientRegistersHealthCheckByDefault()
    {
        var builder = CreateBuilder();
        builder.AddLlamaCppClient(ConnectionName, s => s.HealthCheckTimeout = 1500);

        using var host = builder.Build();

        var registration = Assert.Single(GetHealthCheckRegistrations(host), r => r.Name == "LlamaCpp");
        Assert.Equal(TimeSpan.FromMilliseconds(1500), registration.Timeout);
    }

    [Fact]
    public void AddLlamaCppClientDisableHealthChecksSkipsRegistration()
    {
        var builder = CreateBuilder();
        builder.AddLlamaCppClient(ConnectionName, s => s.DisableHealthChecks = true);

        using var host = builder.Build();

        Assert.DoesNotContain(GetHealthCheckRegistrations(host), r => r.Name == "LlamaCpp");
    }

    [Fact]
    public void AddKeyedLlamaCppClientRegistersKeyedChatClientAndHealthCheck()
    {
        var builder = CreateBuilder();
        builder.AddKeyedLlamaCppClient(ConnectionName, s => s.Model = Model).AddKeyedChatClient();

        using var host = builder.Build();

        Assert.NotNull(host.Services.GetRequiredKeyedService<IChatClient>(ConnectionName));
        Assert.Null(host.Services.GetService<IChatClient>());
        Assert.Contains(GetHealthCheckRegistrations(host), r => r.Name == $"LlamaCpp_{ConnectionName}");
    }

    [Fact]
    public void AddKeyedLlamaCppClientWithServiceKeyUsesServiceKey()
    {
        var builder = CreateBuilder();
        var clientBuilder = builder.AddKeyedLlamaCppClient("chat", ConnectionName, s => s.Model = Model);
        clientBuilder.AddKeyedChatClient();

        using var host = builder.Build();

        Assert.Equal("chat", clientBuilder.ServiceKey);
        Assert.NotNull(host.Services.GetRequiredKeyedService<IChatClient>("chat"));
    }

    [Fact]
    public async Task KeyedLlamaCppClientsWithSameConnectionNameRegisterIndependentHealthChecks()
    {
        var builder = CreateBuilder();
        builder.AddKeyedLlamaCppClient("first", ConnectionName, s => s.Endpoint = new Uri("http://first"));
        builder.AddKeyedLlamaCppClient("second", ConnectionName, s => s.Endpoint = new Uri("http://second"));
        ConfigureHealthCheckHandler(builder);

        using var host = builder.Build();

        var report = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, report.Entries.Count);
        Assert.Equal(HealthStatus.Healthy, report.Entries["LlamaCpp_first"].Status);
        Assert.Equal(HealthStatus.Unhealthy, report.Entries["LlamaCpp_second"].Status);
    }

    [Theory]
    [InlineData("same", "SAME")]
    [InlineData("1", 1)]
    public async Task DistinctServiceKeysWithCollidingNamesHaveIndependentHealthChecks(object firstKey, object secondKey)
    {
        var builder = CreateBuilder();
        builder.AddKeyedLlamaCppClient(firstKey, ConnectionName, s => s.Endpoint = new Uri("http://first"));
        builder.AddKeyedLlamaCppClient(secondKey, ConnectionName, s => s.Endpoint = new Uri("http://second"));
        builder.AddKeyedLlamaCppClient(firstKey, ConnectionName, s => s.Endpoint = new Uri("http://first"));
        ConfigureHealthCheckHandler(builder);

        using var host = builder.Build();

        var report = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, report.Entries.Count);
        Assert.Single(report.Entries.Values, entry => entry.Status == HealthStatus.Healthy);
        Assert.Single(report.Entries.Values, entry => entry.Status == HealthStatus.Unhealthy);
    }

    [Fact]
    public async Task ServiceKeyMatchingGeneratedSuffixHasIndependentHealthCheck()
    {
        var builder = CreateBuilder();
        builder.AddKeyedLlamaCppClient("first", ConnectionName, s => s.Endpoint = new Uri("http://first"));
        builder.AddKeyedLlamaCppClient("FIRST", ConnectionName, s => s.Endpoint = new Uri("http://second"));
        builder.AddKeyedLlamaCppClient("FIRST_2", ConnectionName, s => s.Endpoint = new Uri("http://third"));
        ConfigureHealthCheckHandler(builder);

        using var host = builder.Build();

        var report = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);
        Assert.Equal(3, report.Entries.Count);
        Assert.Equal(2, report.Entries.Values.Count(entry => entry.Status == HealthStatus.Healthy));
        Assert.Single(report.Entries.Values, entry => entry.Status == HealthStatus.Unhealthy);
    }

    [Fact]
    public void AddKeyedChatClientOnNonKeyedClientThrows()
    {
        var builder = CreateBuilder();
        var clientBuilder = builder.AddLlamaCppClient(ConnectionName, s => s.Model = Model);

        Assert.Throws<InvalidOperationException>(() => clientBuilder.AddKeyedChatClient());
    }

    private static HostApplicationBuilder CreateBuilder(
        Dictionary<string, string?>? config = null,
        string? connectionString = Endpoint)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());

        var values = new Dictionary<string, string?>(config ?? []);
        if (connectionString is not null)
        {
            values[$"ConnectionStrings:{ConnectionName}"] = $"Endpoint={connectionString}";
        }

        builder.Configuration.AddInMemoryCollection(values);
        return builder;
    }

    [Fact]
    public void AddEmbeddingGeneratorUsesModelFromConnectionString()
    {
        var builder = CreateBuilder(connectionString: $"{Endpoint};Model=embed");
        builder.AddLlamaCppClient(ConnectionName).AddEmbeddingGenerator();

        using var host = builder.Build();
        var metadata = host.Services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>()
            .GetService<EmbeddingGeneratorMetadata>();

        Assert.NotNull(metadata);
        Assert.Equal($"{Endpoint}/v1", metadata.ProviderUri!.AbsoluteUri.TrimEnd('/'));
        Assert.Equal("embed", metadata.DefaultModelId);
    }

    [Fact]
    public void AddKeyedEmbeddingGeneratorModelIdOverridesConnectionString()
    {
        var builder = CreateBuilder(connectionString: $"{Endpoint};Model=from-connection");
        builder.AddKeyedLlamaCppClient("embed", ConnectionName).AddKeyedEmbeddingGenerator("from-argument");

        using var host = builder.Build();
        var metadata = host.Services.GetRequiredKeyedService<IEmbeddingGenerator<string, Embedding<float>>>("embed")
            .GetService<EmbeddingGeneratorMetadata>();

        Assert.Equal("from-argument", metadata?.DefaultModelId);
        Assert.Null(host.Services.GetService<IEmbeddingGenerator<string, Embedding<float>>>());
    }

    [Fact]
    public void AddEmbeddingGeneratorWithoutModelThrowsOnResolve()
    {
        var builder = CreateBuilder();
        builder.AddLlamaCppClient(ConnectionName).AddEmbeddingGenerator();

        using var host = builder.Build();

        var exception = Assert.Throws<InvalidOperationException>(() => host.Services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>());
        Assert.Contains("Model", exception.Message);
    }

    [Fact]
    public void ChatAndEmbeddingFromSameServerUseTheirOwnModels()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:chat"] = $"Endpoint={Endpoint};Model=chat",
            ["ConnectionStrings:embed"] = $"Endpoint={Endpoint};Model=embed",
        });
        builder.AddLlamaCppClient("chat").AddChatClient();
        builder.AddLlamaCppClient("embed").AddEmbeddingGenerator();

        using var host = builder.Build();

        Assert.Equal("chat", host.Services.GetRequiredService<IChatClient>().GetService<ChatClientMetadata>()?.DefaultModelId);
        Assert.Equal("embed", host.Services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>().GetService<EmbeddingGeneratorMetadata>()?.DefaultModelId);
        // Parity with vLLM: non-keyed clients share the "LlamaCpp" health check name (first registration wins).
        Assert.Single(GetHealthCheckRegistrations(host), r => r.Name == "LlamaCpp");
    }

    [Fact]
    public void ConnectionStringKeyIsParsed()
    {
        var builder = CreateBuilder(connectionString: $"{Endpoint};Key=s3cret;Model=chat");

        var clientBuilder = builder.AddLlamaCppClient(ConnectionName);

        Assert.Equal("s3cret", clientBuilder.Settings.Key);
        Assert.Equal("chat", clientBuilder.Settings.Model);
        Assert.Equal(new Uri(Endpoint), clientBuilder.Settings.Endpoint);
    }

    [Fact]
    public void BareUrlConnectionStringIsAccepted()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration[$"ConnectionStrings:{ConnectionName}"] = Endpoint;

        Assert.Equal(new Uri(Endpoint), builder.AddLlamaCppClient(ConnectionName).Settings.Endpoint);
    }

    private static ICollection<HealthCheckRegistration> GetHealthCheckRegistrations(IHost host) =>
        host.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;

    private static void ConfigureHealthCheckHandler(HostApplicationBuilder builder) =>
        builder.Services.AddHttpClient($"{ConnectionName}_llamacpp_healthcheck")
            .ConfigurePrimaryHttpMessageHandler(() => new HealthCheckHandler());

    private sealed class HealthCheckHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var statusCode = request.RequestUri?.AbsoluteUri switch
            {
                "http://first/health" => HttpStatusCode.OK,
                "http://second/health" => HttpStatusCode.ServiceUnavailable,
                "http://third/health" => HttpStatusCode.OK,
                _ => throw new InvalidOperationException($"Unexpected health check URI: {request.RequestUri}"),
            };

            return Task.FromResult(new HttpResponseMessage(statusCode));
        }
    }
}
