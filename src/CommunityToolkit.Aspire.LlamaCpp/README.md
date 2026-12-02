# CommunityToolkit.Aspire.LlamaCpp

An Aspire client integration for llama.cpp. It registers a Microsoft.Extensions.AI `IChatClient` or
`IEmbeddingGenerator<string, Embedding<float>>`, backed by llama-server's OpenAI-compatible API.

## Usage

In the AppHost, reference a model resource:

```csharp
builder.AddDotnetProject("api", "../Api/Api.csproj").WithReference(chat).WaitFor(chat);
```

In the app:

```csharp
builder.AddLlamaCppClient("chat").AddChatClient();
builder.AddLlamaCppClient("embeddings").AddEmbeddingGenerator();

// keyed
builder.AddKeyedLlamaCppClient("chat").AddKeyedChatClient();
```

- The model name comes from the connection string (`Model=`). Pass `AddChatClient("other-alias")` to override it.
- Tracing comes from `Microsoft.Extensions.AI` OpenTelemetry. A health check calls `GET /health`.

## Configuration

These sources are applied in order, and later ones win:

1. `Aspire:LlamaCpp` configuration
2. `Aspire:LlamaCpp:<connectionName>` configuration
3. `ConnectionStrings:<connectionName>`
4. The `configureSettings` delegate

```json
{
  "ConnectionStrings": { "chat": "Endpoint=http://localhost:8080;Model=chat" },
  "Aspire": { "LlamaCpp": { "chat": { "DisableTracing": false, "HealthCheckTimeout": 5000 } } }
}
```

Settings: `Endpoint`, `Model`, `Key`, `DisableHealthChecks`, `HealthCheckTimeout`, `DisableTracing` and
`EnableSensitiveTelemetryData`.
