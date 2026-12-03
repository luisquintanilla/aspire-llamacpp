# Gaps and open questions

These are known limitations, deviations from the plan, and questions for the CommunityToolkit/Aspire issue.

## Deviations from the plan

1. **`LlamaCppModelResource` doesn't implement `IResourceWithoutLifetime`.**
   - The plan copied vLLM's model resource shape, but Aspire's `WaitFor` skips resources that implement
     `IResourceWithoutLifetime`.
   - The router's `/health` is liveness only (spike S1/S2), so `WaitFor(model)` has to wait on the model's own health
     check, which reads `GET /models`.
   - The model therefore has a normal lifetime and shows Running with its server. It is Healthy only once its own
     health check sees `loaded`.
   - Aspire's orchestrator copies the parent's state to `IResourceWithParent` children only for **container** parents.
     Models of `AddLlamaCppLocal` copy their server's state themselves. Without this they stayed `Not Started` and
     `WaitFor(model)` hung (found in S10).
5. **`AddLlamaCppLocal` falls back to llama.app's `llama serve`** (S10). The resolution order is `WithExecutablePath`,
   then `llama-server` on `PATH`, then `llama` on `PATH`. This doesn't add a new public API.
2. **No single-model `-hf` fallback.** Spike S2b showed the router adds less than 1 s and about 7 MiB, so router mode is used
   for every topology.
3. **Samples use `AddDotnetProject(name, path)`.**
   - In Aspire 17, `AddProject<T>` is obsolete (CS0618) and `Aspire.AppHost.Sdk` is deprecated (ASPIRE012).
   - The Minimal sample uses the new pattern: `Microsoft.NET.Sdk`, `Aspire.Hosting.AppHost` and `Aspire.Hosting.Dotnet`.
   - AIChatWeb keeps the template's `AddProject<T>` so the Ollama→llama.cpp diff stays minimal, and builds with
     two warnings.
4. **No reranking API.** `WithReranking()` was optional in the plan. Use `WithModelOption("reranking", true)` until
   there's demand.

## Security

- **The router's management endpoints can't be disabled.**
  - Anyone who can reach the server can `POST /models` (download any Hugging Face repo into the cache) and
    `/models/load`, `/models/unload` (spike S6).
  - `WithApiKey` protects them (S5), and Aspire endpoints aren't external unless `WithExternalHttpEndpoints` is
    called.
  - Question for upstream llama.cpp: a `--no-models-management` flag.
  - Question for CTK: should `AddLlamaCpp` warn when published without an API key?
- `/health` is always public. That's expected and harmless.

## Untested

- `AddModelFromFile` at runtime. Its preset (`model = /mnt/models/<name>/<file>`) and read-only bind mount are unit
  tested. The spike run used a wrong path, so there's no runtime result yet.
- `AddModelFromUrl` at runtime.
- **Publish and ACA.**
  - The preset is delivered with `WithContainerFiles("/presets", …)`. Container files are applied in run mode; how they
    publish to ACA or Docker Compose wasn't checked.
  - `AddModelFromFile` bind mounts won't work in ACA.
  - Question for CTK: is `WithContainerFiles` acceptable in publish, or should the preset become
    `LLAMA_ARG_*`-only or an image layer?
- **GPU (S8).** Tag mapping and runtime args (`--gpus all`, `/dev/kfd`, `/dev/dri`) are unit tested only. CDI on Podman
  is not handled yet.
- **Native executable (S7).** Run end to end on Windows CPU only, through llama.app's `llama serve` (S10). macOS (Metal),
  Linux and a standalone `llama-server` install weren't run. The local E2E case is skipped in CI.
- **Concurrent large downloads into one shared volume (S4b)** were tested with tiny models only.

## Client

- **Non-keyed clients share one health check name (`LlamaCpp`).** With
  `AddLlamaCppClient("chat")` and `AddLlamaCppClient("embeddings")` in one app, only the first registers a health
  check. This matches the merged vLLM client (#2535's lessons cover keyed clients only).
  - Question for CTK: should non-keyed names include the connection name?
- The client builds an `OpenAIClient` and uses `Model=` from the connection string as the default model ID, which
  matches vLLM. Calls that pass a different model ID still work, because the router routes by the `model` field.

## Aspire 17

- The CTK repo is on 17.0.0, so the packages target `net10.0` only.
- `AddProject<T>` and `Aspire.AppHost.Sdk` deprecations affect every sample and template, not only this integration.

## llama.app (S10)

- **The `llama` name is generic.** Other tools also install a `llama` command (for example Meta's `llama-stack` CLI).
  The fallback only runs when `llama-server` isn't on `PATH`, and a wrong `llama` fails to start with a visible error
  in its logs. `WithExecutablePath` avoids the lookup entirely.
  - Question for CTK: should the fallback check `llama version` before using it?
- **Local models use the shared Hugging Face hub cache** (`~/.cache/huggingface/hub` unless `LLAMA_CACHE` or `HF_*`
  is set). That's good for reuse with llama.app and `huggingface_hub`, but the router then lists every cached model in
  `/models`, not only the preset models.
  - Question for CTK: should `AddLlamaCppLocal` offer `WithCacheDirectory(path)` (sets `LLAMA_CACHE`) for isolation?
- **Attach to a running llama.app server (port 9931) isn't supported.** That instance has no lifecycle or config
  ownership, has LRU eviction against the user's models, has no API key, reflects any CORS origin, and is one shared
  global port. If needed, model it as a connection-string-only resource rather than a mode of `AddLlamaCppLocal`.
  - Question for CTK: is a Foundry-Local-style attach worth it, given these risks?
- **Windows GPU builds** (the CUDA, ROCm and Vulkan variants picked by the llama.app installer) weren't tested. This
  machine has no NVIDIA GPU.