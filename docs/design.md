# Design

This is a prototype of a llama.cpp hosting and client integration for
[CommunityToolkit/Aspire](https://github.com/CommunityToolkit/Aspire).
- Package IDs, namespaces and type names match the intended CTK code, so `src/` can move across unchanged.
- The structure follows the merged vLLM integration (CommunityToolkit/Aspire#2535) and the Ollama integration's
  `IOllamaResource` pattern.

## Goals

- Use **llama.cpp directly**, not through Ollama, LM Studio or Docker Model Runner. That means GGUF from Hugging
  Face, the pinned upstream image, and every `llama-server` option.
- Make **models first-class child resources**. The connection string carries the model identity, so an app references
  `chat` and never needs a model name in code.
- Let **switching topology or backend** (CPU or GPU, container or native, one server or many) change only the AppHost.
- Keep the **API at parity** with the Ollama and vLLM integrations: `AddModel`, `WithDataVolume`, `WithGPUSupport`,
  `WithHuggingFaceToken`, `[AspireExport]` on everything, and a client builder with `AddChatClient` and `AddEmbeddingGenerator`.

## Router mode

`llama-server --models-preset <ini>` runs a router. Each `[section]` in the INI is a model alias. The router starts
one child `llama-server` process per model and routes OpenAI requests by their `model` field.

```mermaid
flowchart LR
  subgraph AppHost
    S[LlamaCppResource / LlamaCppExecutableResource] --> M1[LlamaCppModelResource chat]
    S --> M2[LlamaCppModelResource embed]
  end
  M1 -- "Endpoint=…;Model=chat" --> API[api project]
  M2 -- "Endpoint=…;Model=embed" --> API
  subgraph container [llama-server router :8080]
    R[router] --> C1[child: chat]
    R --> C2[child: embed --embeddings]
  end
  S -. "/presets/models.ini (WithContainerFiles)" .-> R
```

**Why the router, even with one model?**
- It's the only way to serve chat and embeddings from one server (S3). Embeddings need `--embeddings` per model.
- Spike S2b measured the overhead of one model behind the router against a direct `-hf` server: under 1 s at startup
  and about 7 MiB. That's not worth a second code path.
- It enables dashboard load and unload, and a per-model health status, through `/models`.

## Preset generation

The preset file is generated when the resource starts, from the model children. Every option is a dictionary entry,
so calling a setter again replaces the value and never duplicates argv (a #2535 lesson).

```ini
version = 1

[*]
n-gpu-layers = 999

[chat]
hf-repo = bartowski/Llama-3.2-3B-Instruct-GGUF:Q4_K_M
ctx-size = 8192
load-on-startup = true

[embed]
hf-repo = second-state/All-MiniLM-L6-v2-Embedding-GGUF:Q8_0
embeddings = true
load-on-startup = true
```

- **Container:** the file is written with `WithContainerFiles("/presets", …)` and passed as
  `--models-preset /presets/models.ini`. The server also gets:
  - `LLAMA_ARG_HOST=0.0.0.0` and `LLAMA_ARG_PORT=8080`
  - `LLAMA_CACHE=/models`
  - `LLAMA_ARG_MODELS_MAX` set to the model count, because the router exits if there are more `load-on-startup`
    models than this limit (spike extras)
- **Executable:** the file is written to a per-run temp directory. The server gets `--host 127.0.0.1 --port <allocated>`.
- Having zero models throws at start. Duplicate aliases throw when the model is added.
- Keys and values are validated so they can't inject INI lines.

## Health and lifecycle

| Resource | Health check | Notes |
|---|---|---|
| Server | `GET /health` | Liveness only. It's 200 before models load (S1/S2). |
| Model | `GET /models`, its entry's `status.value == "loaded"` | Reports downloading, loading, unloaded, sleeping and failed (with exit code) as Unhealthy with a description. Sends `Bearer` when `WithApiKey` is used. |

- Consumers use `WaitFor(model)`.
- The model resource does **not** implement `IResourceWithoutLifetime`, because `WaitFor` skips those resources. Aspire
  propagates the server's state to `IResourceWithParent` children, and the model's health check then decides
  readiness.
- Dashboard commands on each model: **Load model** (`POST /models/load`) and **Unload model** (`POST /models/unload`).

## Connection strings

| Resource | Connection string | Properties |
|---|---|---|
| Server | `Endpoint=http://host:port[;Key=…]` | `Host`, `Port`, `Uri`, `Key` |
| Model | `{server};Model={alias}` | `Model`, plus the server's properties |

The client (`CommunityToolkit.Aspire.LlamaCpp`) parses `Endpoint`, `Model` and `Key`. It also accepts a bare URL.
It creates an `OpenAIClient` with base address `{Endpoint}/v1` and registers an `IChatClient` or an
`IEmbeddingGenerator`.

## Comparison

| | Ollama (CTK) | vLLM (CTK #2535) | llama.cpp (this repo) |
|---|---|---|---|
| Model format | Ollama registry | HF safetensors | GGUF (HF, file or URL) |
| Models per server | many | one | many (router) |
| Model resource | child | child | child |
| Model health | `/api/tags` + pull | `/v1/models` | `/models` status (loading, downloading, failed) |
| CPU | yes | no (GPU) | yes |
| GPU API | `WithGPUSupport(Nvidia\|AMD)` | `WithGPUSupport()` | `WithGPUSupport(Cuda\|Cuda13\|Rocm\|Vulkan\|Intel)` |
| Native host process | no | no | `AddLlamaCppLocal` (`llama-server` or llama.app `llama serve`) |
| Client | OllamaSharp | OpenAI | OpenAI |

## Publish

- The container publishes normally. GPU runtime args apply in run mode only.
- Azure Container Apps serverless GPU needs a workload profile. That's a deployment concern; this integration has no
  API for it.
- `AddLlamaCppLocal` is excluded from the manifest.
- See [gaps.md](gaps.md) for open publish questions.
