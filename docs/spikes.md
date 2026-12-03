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
| S7 | Native server on Windows or macOS (`AddLlamaCppLocal`) | 🟡 Windows CPU via the llama.app `llama` CLI (S10). macOS and native `llama-server` not run. |
| S8 | GPU images (CUDA, ROCm, Vulkan, Intel) | ⏭️ Not run. |
| S9 | Azure Container Apps with serverless GPU | ⏭️ Not run. |
| S10 | llama.app (`llama serve`) on Windows as an `AddLlamaCppLocal` source | ✅ Same flags and router API. `AddLlamaCppLocal` falls back to it. Attach mode not recommended. |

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

- **S7** (`AddLlamaCppLocal`): run on Windows CPU through the llama.app CLI only (S10). macOS (Metal) and a
  standalone `llama-server` install were not run.
- **S8** (GPU): there are no GPU runners. The tag mapping and the `--gpus all`, `/dev/dri` and `/dev/kfd` runtime
  args are covered by unit tests only.
- **S9** (ACA serverless GPU): costs money and needs a subscription. It is documented as guidance only.

## S10: llama.app on Windows

[llama.app](https://llama.app) ([ggml-org/Llama-Windows](https://github.com/ggml-org/Llama-Windows)) ships a single
`llama.exe` CLI (`llama serve`, `llama cli`, `llama download`, `llama update`). The MSIX tray app runs `llama serve` on
`localhost:9931`. Run locally on Windows 11 x64, CPU only (AVX-512, no CUDA toolkit), not in CI.

**Install.** `irm https://llama.app/install.ps1 | iex` probes CUDA, ROCm, Vulkan and then CPU, downloads the matching
build from the `ggml-org/install.sh` Hugging Face bucket, and moves it to `%LOCALAPPDATA%\Microsoft\WindowsApps\llama.exe`.
That directory is user-scoped and already on `PATH`, so no admin rights or PATH changes are needed. The result here was
`version: 1.1.0-dev (build 12826, commit 8e23278c7)`, CPU variant. There's no `llama-server.exe`; only `llama.exe`.
The tray app (`HuggingFaceInc.LlamaApp` 0.14.1.0) was already installed on this machine and was left untouched.

**Flags.** `llama serve --help` accepts everything `AddLlamaCppLocal` generates: `--host`, `--port`, `--models-preset`,
`--api-key`, `--no-ui`, `--models-max`, plus the `LLAMA_ARG_*` and `LLAMA_API_KEY` environment variables. The only
difference is the default port (9931 instead of 8080), which doesn't matter because the integration always passes `--port`.

**Router behavior.** Run manually with the S3 preset (chat and embeddings), `--api-key` and `--no-ui`:

| Check | Result |
|---|---|
| `GET /health` during load | 200 immediately (liveness only, same as S1/S2). |
| `GET /models` | `loading`, then both models `loaded` about 2.7 s after start, including the first download. |
| Auth | `/models` 401 without the key, `/health` 200. Same as S5. |
| Chat and embeddings | Both work. Embeddings have 384 dimensions. |
| `POST /models/unload`, `/models/load` | `{"success":true}`; status moves `loaded` → `unloaded` → `loaded`. |
| `GET /` with `--no-ui` | 404. |

Each model runs as a child `llama.exe serve --host 127.0.0.1 --port <random> --alias <name> ...`, the same as
`llama-server` children.

**`AddLlamaCppLocal` resolution (API change).** The command is resolved when the app starts:
1. `WithExecutablePath(path)`. If its file name is `llama` (or `llama.exe`), `serve` is prepended.
2. `llama-server` from `PATH`.
3. `llama` from `PATH`, run as `llama serve`.
4. Otherwise `llama-server` (fails to start, as before).

Unit tests cover the order, the `PATH`/`PATHEXT` lookup and the `serve` argument. The end-to-end test now has a
`local` case that runs the Minimal sample with `--LlamaCpp:Local=true`. On this machine, with only `llama.exe`
installed, it passed: the router started as `llama serve`, both models became Healthy, and the client project
completed one chat request and one embedding request. The case is skipped when neither command is on `PATH`, so CI
skips it. The container case passed in the same run, on Docker Desktop 29.10.1 (WSL2) with `server-b12921`.

**Bug found and fixed.** Before this run, `AddLlamaCppLocal` model resources stayed `Not Started` forever, so
`WaitFor(model)` hung. Aspire's `ApplicationOrchestrator` only propagates state to child resources when the parent is a
**container**. Model resources of a local server now copy their parent's state themselves.

**Cache.** Since ggml-org/llama.cpp#20775 (March 2026; the pinned container includes it), `-hf` downloads use the
standard Hugging Face hub cache (`models--<org>--<repo>/blobs|snapshots|refs`). The directory is chosen in this order:
`LLAMA_CACHE`, `HF_HUB_CACHE`, `HUGGINGFACE_HUB_CACHE`, `HF_HOME/hub`, `XDG_CACHE_HOME/huggingface/hub`, then
`~/.cache/huggingface/hub`. The old `~/.cache/llama.cpp` default no longer applies. It affects the integration as follows:
- **Container:** no change. `LLAMA_CACHE=/models` is set explicitly, so `WithDataVolume` keeps working, with the hub
  layout inside the volume (S4).
- **Local:** `LLAMA_CACHE` isn't set, so models go to `~/.cache/huggingface/hub`. That cache is shared with llama.app,
  `llama download`, other llama.cpp tools and Python `huggingface_hub`. After the local E2E, SmolLM2 and MiniLM sat next to
  models the tray app had downloaded earlier.
- **Side effect:** the router lists **every** model it finds in the hub cache in `/models` (as `unloaded`), not only
  the preset models. Here that included four of the tray app's models. They aren't loaded and don't count toward
  `--models-max`, and the model health check only looks up its own alias. `--help` has no flag to turn this off.

**Attach to a running llama.app (Foundry Local analog). Recorded, not implemented.** The tray instance on this
machine was probed read-only. It runs `llama serve --host 127.0.0.1 --port 9931 --models-dir ~\.llama\models
--models-preset ~\.llama\model-context-presets.ini`, and its `/models` lists the user's own models. Risks of attaching
to it:
- **No lifecycle ownership:** Aspire can't start, stop or restart it. The user can quit the tray app at any time.
- **No configuration ownership:** its models, aliases and presets belong to the user. Our `AddModel` presets can't
  be applied, so the model would have to call `/models/load` at runtime, and the user can unload or change models
  from the tray UI.
- **LRU eviction:** with `--models-max`, loading our model can evict the user's models, and theirs can evict ours.
- **No API key:** `/models` and `/v1/*` answered 200 without a key, and CORS reflected an arbitrary `Origin`. Any local
  process or web page can drive it. Aspire can't add a key.
- **Fixed shared port:** 9931 is a single global instance. Two AppHosts, or an AppHost and the user, share one router.

Recommendation: keep `AddLlamaCppLocal` owning its own `llama serve` process on a random port (implemented above). It
reuses the llama.app binary and the shared HF cache, so there's no second download, without those risks. If attach
is wanted later, it fits better as a connection-string-only resource (`AddConnectionString`, or an
`AddLlamaCppExternal(url)` with no `AddModel` presets), not as a mode of `AddLlamaCppLocal`.