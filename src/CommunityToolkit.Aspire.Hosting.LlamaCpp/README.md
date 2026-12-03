# CommunityToolkit.Aspire.Hosting.LlamaCpp

An Aspire hosting integration for [llama.cpp](https://github.com/ggml-org/llama.cpp)'s `llama-server`. It runs in
**router mode**: one server hosts any number of GGUF models, and each model is a child resource that apps reference.

## Usage

```csharp
var llamacpp = builder.AddLlamaCpp("llamacpp")   // ghcr.io/ggml-org/llama.cpp:server-b<build>
    .WithDataVolume();                           // persist the model cache (LLAMA_CACHE=/models)

var chat = llamacpp.AddModel("chat", "bartowski/Llama-3.2-3B-Instruct-GGUF:Q4_K_M")
    .WithContextSize(8192);
var embeddings = llamacpp.AddEmbeddingModel("embeddings", "second-state/All-MiniLM-L6-v2-Embedding-GGUF:Q8_0");

builder.AddDotnetProject("api", "../Api/Api.csproj")
    .WithReference(chat).WaitFor(chat)
    .WithReference(embeddings).WaitFor(embeddings);
```

- Consumers reference the **model**, not the server. The connection string is
  `Endpoint=http://…;Model=chat[;Key=…]`.
- Each model becomes a section of a generated `--models-preset` INI file and is loaded on startup.
- A model is Healthy only when the router reports it as `loaded`.
- The dashboard has **Load model** and **Unload model** commands, plus a **Chat UI** link to llama.cpp's built-in web UI.

### Topology

Pick one of these in the AppHost. Consumers don't change.

```csharp
// one server, many models
var llama = builder.AddLlamaCpp("llama").WithDataVolume("llama-cache");
var chat = llama.AddModel("chat", "…");
var embed = llama.AddEmbeddingModel("embed", "…");

// one server per model, sharing a cache volume
var chat = builder.AddLlamaCpp("llama-chat").WithDataVolume("llama-cache").AddModel("chat", "…");
var embed = builder.AddLlamaCpp("llama-embed").WithDataVolume("llama-cache").AddEmbeddingModel("embed", "…");
```

### Model sources

| Method | Preset key |
|---|---|
| `AddModel(name, "org/repo[:quant]")` | `hf-repo` (pulls the mmproj file for vision models) |
| `AddEmbeddingModel(name, "org/repo[:quant]")` | `hf-repo`, `embeddings = true` |
| `AddModelFromFile(name, hostPath)` | `model`. The container bind-mounts the file's directory read-only. |
| `AddModelFromUrl(name, url)` | `model-url` |

Use `AsEmbeddingModel()`, `WithServedModelName(alias)`, `WithContextSize(n)` and `WithModelOption(key, value)` for
per-model options. Use `WithServerOption(key, value)` for options that apply to every model (the `[*]` section).

### Server options

| Method | Effect |
|---|---|
| `WithGPUSupport(LlamaCppGpuBackend.Cuda \| Cuda13 \| Rocm \| Vulkan \| Intel)` | Switches to the matching `server-<backend>-b<build>` image and adds `--gpus all`, `/dev/kfd` or `/dev/dri` |
| `WithHuggingFaceToken(param)` | Sets `HF_TOKEN` for gated or private repos |
| `WithApiKey(param)` | Sets `LLAMA_API_KEY` and adds `Key=` to the connection string |
| `WithWebUI(false)` | Passes `--no-ui` |
| `WithHostPort(port)` | Sets a fixed host port |

### Native executable

```csharp
var llama = builder.AddLlamaCppLocal("llama");   // llama-server, or llama.app's `llama serve`, from PATH
var chat = llama.AddModel("chat", "…");
```

- Use this for Metal on macOS, or for a native CUDA or Vulkan build.
- The command is resolved at startup: `WithExecutablePath(path)`, then `llama-server` on `PATH`
  (`brew`/`winget install llama.cpp`), then `llama` on `PATH` run as `llama serve`
  ([llama.app](https://llama.app) on Windows).
- Models download to the Hugging Face hub cache (`~/.cache/huggingface/hub`, or `LLAMA_CACHE`/`HF_HOME` if set), so
  they're shared with llama.app and other llama.cpp tools.
- The executable resource is excluded from the publish manifest.

## Security

The router exposes model management endpoints: `POST /models` downloads any Hugging Face repo, and there are also
`/models/load` and `/models/unload`. llama.cpp has no flag to turn them off.
- Use `WithApiKey` for anything beyond local development.
- Don't make the endpoint external unless you need to.
- `/health` is always public.
