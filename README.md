# aspire-llamacpp

[![ci](https://github.com/luisquintanilla/aspire-llamacpp/actions/workflows/ci.yml/badge.svg)](https://github.com/luisquintanilla/aspire-llamacpp/actions/workflows/ci.yml)

> Proposal: [CommunityToolkit/Aspire#2741](https://github.com/CommunityToolkit/Aspire/issues/2741)

A prototype of [llama.cpp](https://github.com/ggml-org/llama.cpp) (`llama-server` in router mode) as an
[Aspire](https://aspire.dev) hosting and client integration, built to be proposed to
[CommunityToolkit/Aspire](https://github.com/CommunityToolkit/Aspire).
- Package IDs, namespaces and types match the intended CTK code.
- Nothing is published to NuGet. Use a `ProjectReference`.

| Package | Purpose |
|---|---|
| [`CommunityToolkit.Aspire.Hosting.LlamaCpp`](src/CommunityToolkit.Aspire.Hosting.LlamaCpp) | `AddLlamaCpp` (container), `AddLlamaCppLocal` (native `llama-server` or llama.app's `llama serve`), and `AddModel` / `AddEmbeddingModel` child resources |
| [`CommunityToolkit.Aspire.LlamaCpp`](src/CommunityToolkit.Aspire.LlamaCpp) | `AddLlamaCppClient(...).AddChatClient()` / `.AddEmbeddingGenerator()` (Microsoft.Extensions.AI) |

## Quickstart (CPU, Docker)

Prerequisites: the .NET 10 SDK and Docker or Podman. Clone the repo, then run:

```bash
dotnet run --project samples/Minimal/Minimal.AppHost
```

The AppHost starts one llama.cpp router with a 135M chat model and a MiniLM embedding model. The client runs once and
exits. The code is in [`samples/Minimal`](samples/Minimal):

```csharp
// AppHost
var llamacpp = builder.AddLlamaCpp("llamacpp").WithDataVolume();
var chat = llamacpp.AddModel("chat", "bartowski/SmolLM2-135M-Instruct-GGUF:Q4_K_M");
var embed = llamacpp.AddEmbeddingModel("embed", "second-state/All-MiniLM-L6-v2-Embedding-GGUF:Q8_0");

builder.AddDotnetProject("client", "../Minimal.Client/Minimal.Client.csproj")
    .WithReference(chat).WaitFor(chat)
    .WithReference(embed).WaitFor(embed);

// Client
builder.AddLlamaCppClient("chat").AddChatClient();
builder.AddLlamaCppClient("embed").AddEmbeddingGenerator();
```

- Apps reference the **model**. The connection string is `Endpoint=…;Model=chat`, so you can regroup models into one
  server or one per server, switch to GPU, or switch to a native executable without changing the app.
- The dashboard shows each model's load status. Each model has **Load model** and **Unload model** commands, and the
  server links to llama.cpp's built-in **Chat UI**.

### Ollama to llama.cpp in an AI Chat Web app

[`samples/AIChatWeb`](samples/AIChatWeb) is the `dotnet new aichatweb --provider ollama --aspire` template. It's
committed unchanged first, then swapped to llama.cpp in one commit. The swap changes the model setup in the AppHost
and the client registration:

```diff
-var ollama = builder.AddOllama("ollama").WithDataVolume();
-var chat = ollama.AddModel("chat", "llama3.2");
-var embeddings = ollama.AddModel("embeddings", "all-minilm");
+var llamacpp = builder.AddLlamaCpp("llamacpp").WithDataVolume();
+var chat = llamacpp.AddModel("chat", "bartowski/Llama-3.2-3B-Instruct-GGUF:Q4_K_M");
+var embeddings = llamacpp.AddEmbeddingModel("embeddings", "second-state/All-MiniLM-L6-v2-Embedding-GGUF:Q8_0");
```

```diff
-builder.AddOllamaApiClient("chat").AddChatClient()…
+builder.AddLlamaCppClient("chat").AddChatClient()…
```

## GPU

```csharp
builder.AddLlamaCpp("llamacpp")
    .WithGPUSupport(LlamaCppGpuBackend.Cuda)      // Cuda, Cuda13, Rocm, Vulkan, Intel
    .WithServerOption("n-gpu-layers", 999);
```

`WithGPUSupport` switches to the matching pinned image (`server-cuda-b<build>`, …) and adds `--gpus all`, or the
`/dev/kfd` and `/dev/dri` devices.

## Native `llama-server` or llama.app (Metal, Vulkan, CUDA builds)

```csharp
var llama = builder.AddLlamaCppLocal("llamacpp");   // llama-server, then llama.app's `llama serve`, from PATH
var chat = llama.AddModel("chat", "bartowski/Llama-3.2-3B-Instruct-GGUF:Q4_K_M");
```

On Windows, `irm https://llama.app/install.ps1 | iex` installs the `llama` CLI, which is enough. To run the Minimal sample
against it, use `dotnet run --project samples/Minimal/Minimal.AppHost -- --LlamaCpp:Local=true`. See
[spike S10](docs/spikes.md#s10-llamaapp-on-windows).

## Security

> [!WARNING]
> The llama.cpp router has model management endpoints: `POST /models` downloads any Hugging Face repo, and
> `/models/load` and `/models/unload` change what's loaded. llama.cpp can't turn them off. Use
> `.WithApiKey(builder.AddParameter("llama-key", secret: true))` outside local development, and don't expose the
> endpoint to untrusted networks.

## Docs

- [docs/design.md](docs/design.md): the API, router mode, health and lifecycle, and a comparison with Ollama and vLLM.
- [docs/spikes.md](docs/spikes.md): spike results against the real image, including `/health` semantics, router
  overhead, the shared cache and management endpoints.
- [docs/gaps.md](docs/gaps.md): deviations from the plan, untested areas and open questions.

## Build and test

```bash
dotnet build aspire-llamacpp.slnx
dotnet test --project tests/CommunityToolkit.Aspire.Hosting.LlamaCpp.Tests
dotnet test --project tests/CommunityToolkit.Aspire.LlamaCpp.Tests
dotnet test --project tests/CommunityToolkit.Aspire.Hosting.LlamaCpp.EndToEndTests   # needs Docker; skipped otherwise
```

CI runs all of these on `ubuntu-latest`, including the end-to-end test: real CPU inference with tiny public GGUFs and
no secrets.

## License

[MIT](LICENSE)
