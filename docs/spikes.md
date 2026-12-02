# Spikes

These spikes check the llama.cpp facts the integration relies on. Results come from the
[`spikes` workflow](../.github/workflows/spikes.yml) (`scripts/spikes/run-spikes.sh`). Re-run it with
`gh workflow run spikes` to check a newer image.

**Environment**
- Image: `ghcr.io/ggml-org/llama.cpp:server-b12921`, digest
  `sha256:7749304db2a3d77d469eaebd7c7d094a54e132ad3e060955531bca4cdcba0373`.
- Runner: GitHub-hosted `ubuntu-latest`, 4 vCPU, 16 GB RAM, CPU only.
- Models:
  - Chat: `bartowski/SmolLM2-135M-Instruct-GGUF:Q4_K_M`
  - Embeddings: `second-state/All-MiniLM-L6-v2-Embedding-GGUF:Q8_0`
- Timings are from tiny models on a shared runner. Treat them as relative, not absolute.

| Spike | Question | Result |
|---|---|---|
| S0 | Is there an immutable image tag to pin? | ✅ `server-b<build>` (for example `server-b12921`) exists for every backend variant. |
| S1/S2 | Router with `hf-repo` presets: what does `/health` mean? | ✅ Works. ⚠️ `/health` is liveness only. |
| S2b | Router overhead vs a single-model `-hf` server | ✅ Small. No hybrid mode. |
| S3 | Chat and embeddings on one router | ✅ Both work. |
| S4 | Warm restart re-uses the cache | ✅ No downloads. |
| S4b | Two servers sharing one empty cache volume | ✅ No conflicts (tiny models). |
| S5 | API key coverage | ✅ Everything except `/health` needs the key. |
| S6 | Management endpoints | ⚠️ They can't be disabled. |
| S7 | Native `llama-server` on Windows or macOS (`AddLlamaCppLocal`) | ⏭️ Not run. |
| S8 | GPU images (CUDA, ROCm, Vulkan, Intel) | ⏭️ Not run. |
| S9 | Azure Container Apps with serverless GPU | ⏭️ Not run. |

## S0: immutable tag

- `server-b<N>` tags are immutable build tags, published for `server`, `server-cuda`, `server-cuda13`, `server-rocm`,
  `server-vulkan` and `server-intel`.
- The integration pins `b12921` in `LlamaCppContainerImageTags`. Bump it deliberately, the same way the other CTK
  integrations bump their tags.

## S1/S2: router cold start and `/health` semantics

Cold start: two `load-on-startup` models, empty cache.

```text
325 ms: health=000 chat=absent  embed=absent
600 ms: health=200 chat=loading embed=loading
878 ms: health=200 chat=loading embed=loaded
1149 ms: health=200 chat=loaded embed=loaded
```

- The router's `/health` returns **200 before any model is loaded**, so it is liveness only.
  - This is why each model resource has its own health check, which reads `GET /models` and waits for `status.value == "loaded"`.
  - Consumers `WaitFor(model)`, not `WaitFor(server)`.
- A bad `hf-repo` leaves `/health` at 200. The model's entry shows
  `{"value":"unloaded","failed":true,"exit_code":1}`, and the model health check reports it as failed.
- Each model runs as a child `llama-server` process with its own port. `GET /models` includes the child's argv and its
  rendered preset section, which is useful for debugging.
- Memory after loading both tiny models was 159 MiB.
- `LLAMA_ARG_MODELS_MAX` must be at least the number of `load-on-startup` models. With two models and a limit of 1,
  the router exits with `number of models to load on startup (2) exceeds models_max (1)`. The integration sets it to
  the model count.

## S2b: router vs single-model server

Single model, warm cache, three runs.

| | Router (one preset section) | Direct `-hf` |
|---|---|---|
| Ready | 727 / 949 / 1136 ms | 363 / 363 / 366 ms |
| Memory | about 131 MiB | about 124.6 MiB |
| Processes | 2 | 1 |

The router adds less than 1 s of startup and about 7 MiB. That's not enough to justify a second code path, so the
integration always uses router mode, even with one model.

## S3: chat and embeddings on one router

| Request | Result |
|---|---|
| `POST /v1/chat/completions` (model `chat`) | 200 |
| `POST /v1/embeddings` (model `embed`) | 200, 384 dimensions |
| Embeddings sent to the chat model | 501 `This server does not support embeddings. Start it with --embeddings` |
| Unknown model | 400 `model 'nope' not found` |

- `GET /v1/models` returns `["chat","embed"]`, the preset section names. That is why the section name is the alias
  that flows in the connection string as `Model=`.
- An embedding model needs `embeddings = true` in its own section. `AddEmbeddingModel` sets this.

## S4: warm restart

- A new container on the same cache volume loaded both models in 684 ms, with no download lines in the log.
- `LLAMA_CACHE` uses the Hugging Face hub layout (`models--<org>--<repo>`, plus `.locks`).

## S4b: shared cache volume

Two routers were started at the same moment on one **empty** named volume, in two cases: the same model, and different
models. All four servers started and served requests, with no lock, etag or partial-file errors in the logs.

This supports both topologies in the README: one server with many models, or one server per model sharing a
`WithDataVolume(name)`. This was tested with tiny models only. A large model downloaded concurrently by two servers
was not tested.

## S5: API key (`LLAMA_API_KEY`)

| Route | No key | With key |
|---|---|---|
| `GET /health` | 200 | 200 |
| `GET /models` | 401 | 200 |
| `GET /v1/models` | 401 | 200 |
| `GET /props` | 401 | 200 |
| `POST /v1/chat/completions` | 401 | 200 |
| `POST /v1/embeddings` | 401 | 200 |
| `POST /models/unload` | 401 | 200 |
| `GET /` (web UI) | 415 | 415 |

- `/models` needs the key, so the model health check and the dashboard commands send `Authorization: Bearer <key>`
  when `WithApiKey` is used.
- `GET /` returns 415 with `curl` because no `Accept: text/html` header is sent. A browser gets the UI.

## S6: management endpoints

| Call | Result |
|---|---|
| `POST /models/unload` | 200. The model shows `unloaded` and `/health` stays 200. |
| `POST /models/load` | 200. Reloading from the cache took 270 ms. |
| `POST /models` (download) | Accepted. It failed with 400 only because the test repo doesn't exist. |
| `DELETE /models?model=chat` | 500 `not removable (not from cache)` for preset models. |
| `GET /models/sse` | No output in a 2 s sample. |

- `--help` lists no flag that disables the management routes.
- Related flags: `--models-autoload/--no-models-autoload`, `--models-memory-margin` and `--sleep-idle-seconds`.
- Anyone who can reach the router can download arbitrary Hugging Face models into the cache, or unload models. The
  integration documents this, recommends `WithApiKey`, and does not expose the server externally by default. See
  [gaps.md](gaps.md).
- Dashboard **Load model** and **Unload model** commands use `/models/load` and `/models/unload`. A "delete from
  cache" command was not added, because preset models aren't removable.
- Child processes log `LLAMA_ARG_HOST/PORT environment variable is set, but will be overwritten`. This is harmless:
  the router sets the child ports itself.

## Extras

- Lowercase quant tags (`:q4_k_m`) work.
- `LLAMA_ARG_UI=false` and `--no-ui` both make `GET /` return 404. `WithWebUI(false)` uses `--no-ui`.
- `model = <file>` sections (`AddModelFromFile`) are **not verified**. The harness pointed the section at a cache
  directory instead of a `.gguf` file, so the child exited with code 1. The unit tests cover the generated preset and
  bind mount, but there's no runtime result yet.

## Not run

- **S7** (`AddLlamaCppLocal` on Windows and macOS): needs a native `llama-server` install. The executable resource
  is covered by unit tests only.
- **S8** (GPU): there are no GPU runners. The tag mapping and the `--gpus all`, `/dev/dri` and `/dev/kfd` runtime
  args are covered by unit tests only.
- **S9** (ACA serverless GPU): costs money and needs a subscription. It is documented as guidance only.
