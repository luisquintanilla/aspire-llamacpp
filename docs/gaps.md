# Gaps and open questions

These are known limitations, deviations from the plan, and questions for the CommunityToolkit/Aspire issue.

## Deviations from the plan

1. **`LlamaCppModelResource` doesn't implement `IResourceWithoutLifetime`.**
   - The plan copied vLLM's model resource shape, but Aspire's `WaitFor` skips resources that implement
     `IResourceWithoutLifetime`.
   - The router's `/health` is liveness only (spike S1/S2), so `WaitFor(model)` has to wait on the model's own health
     check, which reads `GET /models`.
   - The model therefore has a normal lifetime. Aspire's orchestrator propagates the server's state to
     `IResourceWithParent` children, so the model shows Running with its server. It is Healthy only once its own
     health check sees `loaded`.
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
- **Native executable (S7).** `AddLlamaCppLocal` is unit tested only. The model's cache path depends on the host's
  `LLAMA_CACHE` or `~/.cache/llama.cpp`.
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
