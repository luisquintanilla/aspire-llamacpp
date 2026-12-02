#!/usr/bin/env bash
# Container spikes for llama.cpp router mode (see docs/spikes.md).
# Requires: docker, curl, jq. Runs on CPU with tiny ungated GGUF models. No tokens needed.
set -uo pipefail

IMAGE="${LLAMA_IMAGE:-ghcr.io/ggml-org/llama.cpp:server-b12921}"
CHAT_REPO="${CHAT_REPO:-bartowski/SmolLM2-135M-Instruct-GGUF:Q4_K_M}"
EMBED_REPO="${EMBED_REPO:-second-state/All-MiniLM-L6-v2-Embedding-GGUF:Q8_0}"
OUT="${OUT:-spike-logs}"
TIMEOUT="${TIMEOUT:-600}"
mkdir -p "$OUT"
WORK="$(mktemp -d)"
SUMMARY="$OUT/summary.md"
: > "$SUMMARY"

log() { echo "[$(date +%H:%M:%S)] $*" | tee -a "$OUT/run.log"; }
md() { echo "$*" >> "$SUMMARY"; }
now_ms() { date +%s%3N; }
probe() { curl -s -o /dev/null -w '%{http_code}' "$@"; }
J='Content-Type: application/json'

cleanup_container() { docker rm -f "$1" >/dev/null 2>&1 || true; }

write_preset() { # file, then "alias|key=value;key=value" specs
  local file="$1"; shift
  { echo "version = 1"; echo
    for spec in "$@"; do
      local alias="${spec%%|*}" kvs="${spec#*|}"
      echo "[$alias]"
      IFS=';' read -ra pairs <<< "$kvs"
      for kv in "${pairs[@]}"; do echo "${kv%%=*} = ${kv#*=}"; done
      echo
    done; } > "$file"
}

mem_mib() { docker stats --no-stream --format '{{.MemUsage}}' "$1" 2>/dev/null | awk '{print $1}'; }

# Poll /health and /models until every alias is loaded (router) or /health is 200 (single).
# Writes a timeline of state changes and echoes "health200_ms ready_ms".
poll_ready() {
  local port="$1" mode="$2" timeline="$3" start="$4"; shift 4
  local aliases=("$@") h200="" ready="" last=""
  : > "$timeline"
  while true; do
    local t=$(( $(now_ms) - start ))
    (( t > TIMEOUT * 1000 )) && { echo "${h200:-none} timeout"; return 1; }
    local code; code=$(probe "http://localhost:$port/health" || true)
    [[ -z "$h200" && "$code" == "200" ]] && h200=$t
    local state="health=$code"
    if [[ "$mode" == "router" ]]; then
      local models; models=$(curl -s "http://localhost:$port/models" 2>/dev/null || true)
      local all_loaded=1 failed=0
      for a in "${aliases[@]}"; do
        local s; s=$(echo "$models" | jq -r --arg a "$a" '.data[]? | select(.id==$a) | (.status.value // "?") + (if .status.failed then "(failed exit=\(.status.exit_code))" else "" end) + (if .status.progress then " progress=" + (.status.progress|tostring) else "" end)' 2>/dev/null)
        state="$state $a=${s:-absent}"
        [[ "$s" == "loaded" ]] || all_loaded=0
        [[ "$s" == *failed* ]] && failed=1
      done
      (( all_loaded )) && ready=$t
    else
      [[ "$code" == "200" ]] && ready=$t
    fi
    [[ "$state" != "$last" ]] && { echo "$t ms: $state" >> "$timeline"; last="$state"; }
    (( ${failed:-0} )) && { echo "${h200:-none} failed"; return 1; }
    [[ -n "$ready" ]] && { echo "${h200:-none} $ready"; return 0; }
    sleep 0.25
  done
}

run_router() { # name port volume preset_file [extra docker args...]
  local name="$1" port="$2" vol="$3" preset="$4"; shift 4
  cleanup_container "$name"
  docker run -d --name "$name" -p "$port:8080" \
    -v "$vol:/models" -e LLAMA_CACHE=/models \
    -v "$(dirname "$preset"):/presets:ro" \
    "$@" "$IMAGE" --models-preset "/presets/$(basename "$preset")" >/dev/null
}

log "Image: $IMAGE"
docker pull -q "$IMAGE" >/dev/null
md "# llama.cpp router spike results"
md ""
md "- Image: \`$IMAGE\` (\`$(docker image inspect --format '{{index .RepoDigests 0}}' "$IMAGE")\`)"
md "- Runner: \`$(uname -srm)\`, $(nproc) vCPU, $(free -m | awk '/Mem:/{print $2}') MiB RAM"
md "- Chat model: \`$CHAT_REPO\`; embedding model: \`$EMBED_REPO\`"
md ""

# ---------------------------------------------------------------- help (S6 flags)
docker run --rm "$IMAGE" --help > "$OUT/help.txt" 2>&1 || true
md "## Router-related flags in --help"
md '```'
grep -iE -- '--(models|no-models|api-key|ui|webui|sleep|props|slots|metrics|endpoint)' "$OUT/help.txt" | sed 's/^ *//' | cut -c1-200 >> "$SUMMARY" || true
md '```'

# ---------------------------------------------------------------- S1/S2/S3 (cold)
log "S1/S2/S3"
mkdir -p "$WORK/s1"
write_preset "$WORK/s1/models.ini" \
  "chat|hf-repo=$CHAT_REPO;load-on-startup=true;c=2048" \
  "embed|hf-repo=$EMBED_REPO;load-on-startup=true;embeddings=true"
cp "$WORK/s1/models.ini" "$OUT/s1-models.ini"
docker volume rm -f llama-s1 >/dev/null 2>&1; docker volume create llama-s1 >/dev/null
start=$(now_ms)
run_router s1 18080 llama-s1 "$WORK/s1/models.ini" -e LLAMA_ARG_MODELS_MAX=2
read -r h200 ready < <(poll_ready 18080 router "$OUT/s1-timeline.txt" "$start" chat embed)
docker logs s1 > "$OUT/s1-container.log" 2>&1
md "## S1/S2 cold start (router, 2 models, empty cache)"
md "- /health first 200 at: ${h200} ms; both models loaded at: ${ready} ms"
md "- Container memory after load: $(mem_mib s1)"
md "- Timeline (state changes):"
md '```'; cat "$OUT/s1-timeline.txt" >> "$SUMMARY"; md '```'
md "- GET /models after load:"
md '```json'; curl -s localhost:18080/models | jq '.' >> "$SUMMARY" 2>&1; md '```'

md "## S3 chat + embeddings on one router"
chat=$(curl -s -w '\nHTTP %{http_code}' localhost:18080/v1/chat/completions -H "$J" \
  -d '{"model":"chat","messages":[{"role":"user","content":"Say hello in one word."}],"max_tokens":16}')
emb=$(curl -s -w '\nHTTP %{http_code}' localhost:18080/v1/embeddings -H "$J" -d '{"model":"embed","input":"hello world"}')
md "- chat: \`$(echo "$chat" | tail -1)\` content=\`$(echo "$chat" | head -n -1 | jq -c '.choices[0].message.content' 2>/dev/null)\`"
md "- embeddings: \`$(echo "$emb" | tail -1)\` dims=\`$(echo "$emb" | head -n -1 | jq '.data[0].embedding | length' 2>/dev/null)\`"
wrong=$(curl -s -w '\nHTTP %{http_code}' localhost:18080/v1/embeddings -H "$J" -d '{"model":"chat","input":"x"}')
md "- embeddings against chat model: \`$(echo "$wrong" | tail -1)\` \`$(echo "$wrong" | head -n -1 | cut -c1-200)\`"
unknown=$(curl -s -w '\nHTTP %{http_code}' localhost:18080/v1/chat/completions -H "$J" -d '{"model":"nope","messages":[{"role":"user","content":"x"}]}')
md "- unknown model: \`$(echo "$unknown" | tail -1)\` \`$(echo "$unknown" | head -n -1 | cut -c1-200)\`"
md "- GET /v1/models ids: \`$(curl -s localhost:18080/v1/models | jq -c '[.data[].id]')\`"

# ---------------------------------------------------------------- S6 management endpoints
log "S6"
md "## S6 management endpoints (no API key)"
md "- POST /models/unload chat: \`$(curl -s -w ' HTTP %{http_code}' -X POST localhost:18080/models/unload -H "$J" -d '{"model":"chat"}')\`"
sleep 3
md "- status after unload: \`$(curl -s localhost:18080/models | jq -c '.data[] | select(.id=="chat") | .status')\`; /health=$(probe localhost:18080/health)"
md "- POST /models/load chat: \`$(curl -s -w ' HTTP %{http_code}' -X POST localhost:18080/models/load -H "$J" -d '{"model":"chat"}')\`"
start=$(now_ms); read -r _ reload < <(poll_ready 18080 router "$OUT/s6-reload.txt" "$start" chat)
md "- reload (from cache) took ${reload} ms"
md "- POST /models (download request): \`$(curl -s -w ' HTTP %{http_code}' -X POST localhost:18080/models -H "$J" -d '{"model":"ggml-org/does-not-exist-GGUF:Q4_K_M"}' | cut -c1-200)\`"
md "- DELETE /models?model=chat (preset model): \`$(curl -s -w ' HTTP %{http_code}' -X DELETE 'localhost:18080/models?model=chat' | cut -c1-200)\`"
md "- GET /models/sse (2s sample): \`$(timeout 2 curl -s -N localhost:18080/models/sse | head -c 300 | tr '\n' ' ')\`"
md "- warning lines in log: \`$(grep -iE 'warn' "$OUT/s1-container.log" | head -5 | tr '\n' ' ' | cut -c1-600)\`"

# ---------------------------------------------------------------- S4 warm restart
log "S4"
docker rm -f s1 >/dev/null
start=$(now_ms)
run_router s4 18080 llama-s1 "$WORK/s1/models.ini" -e LLAMA_ARG_MODELS_MAX=2
read -r h200 ready < <(poll_ready 18080 router "$OUT/s4-timeline.txt" "$start" chat embed)
docker logs s4 > "$OUT/s4-container.log" 2>&1
md "## S4 warm restart (same cache volume, new container)"
md "- /health 200 at ${h200} ms; both loaded at ${ready} ms"
md "- lines mentioning download in log: $(grep -ciE 'download' "$OUT/s4-container.log")"
md "- cache volume contents:"
md '```'; docker run --rm -v llama-s1:/models --entrypoint ls "$IMAGE" -la /models >> "$SUMMARY" 2>&1; md '```'
cleanup_container s4

# ---------------------------------------------------------------- S2b router vs direct, single model
log "S2b"
md "## S2b single model: router (one preset section) vs direct -hf (warm cache)"
mkdir -p "$WORK/s2b"
write_preset "$WORK/s2b/models.ini" "chat|hf-repo=$CHAT_REPO;load-on-startup=true;c=2048"
for i in 1 2 3; do
  start=$(now_ms)
  run_router s2b-router 18081 llama-s1 "$WORK/s2b/models.ini" -e LLAMA_ARG_MODELS_MAX=1
  read -r rh rr < <(poll_ready 18081 router "$OUT/s2b-router-$i.txt" "$start" chat)
  sleep 1; rmem=$(mem_mib s2b-router); rprocs=$(docker top s2b-router | tail -n +2 | wc -l)
  cleanup_container s2b-router
  start=$(now_ms)
  docker run -d --name s2b-direct -p 18082:8080 -v llama-s1:/models -e LLAMA_CACHE=/models "$IMAGE" -hf "$CHAT_REPO" -c 2048 >/dev/null
  read -r dh dr < <(poll_ready 18082 single "$OUT/s2b-direct-$i.txt" "$start")
  sleep 1; dmem=$(mem_mib s2b-direct); dprocs=$(docker top s2b-direct | tail -n +2 | wc -l)
  cleanup_container s2b-direct
  md "- run $i: router health200=${rh}ms ready=${rr}ms mem=${rmem} procs=${rprocs} | direct health200=${dh}ms ready=${dr}ms mem=${dmem} procs=${dprocs}"
done
md "- direct timeline (run 3):"; md '```'; cat "$OUT/s2b-direct-3.txt" >> "$SUMMARY"; md '```'
md "- router timeline (run 3):"; md '```'; cat "$OUT/s2b-router-3.txt" >> "$SUMMARY"; md '```'

# ---------------------------------------------------------------- S5 API key
log "S5"
md "## S5 API key (LLAMA_API_KEY)"
start=$(now_ms)
run_router s5 18083 llama-s1 "$WORK/s1/models.ini" -e LLAMA_ARG_MODELS_MAX=2 -e LLAMA_API_KEY=spike-key
poll_ready 18083 router "$OUT/s5-timeline.txt" "$start" chat embed >/dev/null || md "- note: polling /models without a key did not reach loaded (see s5-timeline.txt)"
K='Authorization: Bearer spike-key'
CHATB='{"model":"chat","messages":[{"role":"user","content":"hi"}],"max_tokens":4}'
md "| route | no key | with key |"
md "|---|---|---|"
md "| GET /health | $(probe localhost:18083/health) | $(probe -H "$K" localhost:18083/health) |"
md "| GET /models | $(probe localhost:18083/models) | $(probe -H "$K" localhost:18083/models) |"
md "| GET /v1/models | $(probe localhost:18083/v1/models) | $(probe -H "$K" localhost:18083/v1/models) |"
md "| GET /props | $(probe localhost:18083/props) | $(probe -H "$K" localhost:18083/props) |"
md "| POST /v1/chat/completions | $(probe -H "$J" -d "$CHATB" localhost:18083/v1/chat/completions) | $(probe -H "$J" -H "$K" -d "$CHATB" localhost:18083/v1/chat/completions) |"
md "| POST /v1/embeddings | $(probe -H "$J" -d '{"model":"embed","input":"hi"}' localhost:18083/v1/embeddings) | $(probe -H "$J" -H "$K" -d '{"model":"embed","input":"hi"}' localhost:18083/v1/embeddings) |"
md "| POST /models/unload | $(probe -H "$J" -d '{"model":"embed"}' localhost:18083/models/unload) | $(probe -H "$J" -H "$K" -d '{"model":"embed"}' localhost:18083/models/unload) |"
md "| GET / (web UI) | $(probe localhost:18083/) | $(probe -H "$K" localhost:18083/) |"
docker logs s5 > "$OUT/s5-container.log" 2>&1
cleanup_container s5

# ---------------------------------------------------------------- S4b shared cache, concurrent cold downloads
log "S4b"
md "## S4b two servers sharing one empty cache volume, started together"
mkdir -p "$WORK/s4b-a" "$WORK/s4b-b"
for variant in same different; do
  docker volume rm -f llama-s4b >/dev/null 2>&1; docker volume create llama-s4b >/dev/null
  write_preset "$WORK/s4b-a/models.ini" "chat|hf-repo=$CHAT_REPO;load-on-startup=true;c=2048"
  if [[ "$variant" == same ]]; then
    write_preset "$WORK/s4b-b/models.ini" "chat|hf-repo=$CHAT_REPO;load-on-startup=true;c=2048"; b_alias=chat
  else
    write_preset "$WORK/s4b-b/models.ini" "embed|hf-repo=$EMBED_REPO;load-on-startup=true;embeddings=true"; b_alias=embed
  fi
  start=$(now_ms)
  run_router s4b-a 18084 llama-s4b "$WORK/s4b-a/models.ini" -e LLAMA_ARG_MODELS_MAX=1
  run_router s4b-b 18085 llama-s4b "$WORK/s4b-b/models.ini" -e LLAMA_ARG_MODELS_MAX=1
  poll_ready 18084 router "$OUT/s4b-$variant-a.txt" "$start" chat > "$WORK/a.res" & pa=$!
  poll_ready 18085 router "$OUT/s4b-$variant-b.txt" "$start" "$b_alias" > "$WORK/b.res" & pb=$!
  wait $pa; ra=$?; wait $pb; rb=$?
  docker logs s4b-a > "$OUT/s4b-$variant-a.log" 2>&1; docker logs s4b-b > "$OUT/s4b-$variant-b.log" 2>&1
  ca=$(probe -H "$J" -d '{"model":"chat","messages":[{"role":"user","content":"hi"}],"max_tokens":4}' localhost:18084/v1/chat/completions)
  md "- $variant model: A exit=$ra ($(cat "$WORK/a.res")) chat=$ca; B exit=$rb ($(cat "$WORK/b.res")); log lines mentioning lock/etag/partial: $(grep -hiE 'lock|etag|partial' "$OUT/s4b-$variant-a.log" "$OUT/s4b-$variant-b.log" | wc -l)"
  cleanup_container s4b-a; cleanup_container s4b-b
done
md '```'; docker run --rm -v llama-s4b:/models --entrypoint ls "$IMAGE" -la /models >> "$SUMMARY" 2>&1; md '```'

# ---------------------------------------------------------------- extras
log "extras"
md "## Extras"
mkdir -p "$WORK/x"
GGUF=$(docker run --rm -v llama-s1:/models --entrypoint sh "$IMAGE" -c 'ls /models | grep -i smollm2 | grep -i "gguf$" | head -1')
write_preset "$WORK/x/models.ini" \
  "lower|hf-repo=${CHAT_REPO%:*}:q4_k_m;load-on-startup=true;c=1024" \
  "fromfile|model=/models/$GGUF;load-on-startup=true;c=1024"
start=$(now_ms)
run_router sx 18086 llama-s1 "$WORK/x/models.ini" -e LLAMA_ARG_MODELS_MAX=2
read -r _ xr < <(poll_ready 18086 router "$OUT/x-timeline.txt" "$start" lower fromfile)
md "- lowercase quant tag + \`model=<file>\` sections: ready=${xr} (file \`$GGUF\`)"
md '```'; cat "$OUT/x-timeline.txt" >> "$SUMMARY"; md '```'
docker logs sx > "$OUT/x-container.log" 2>&1
cleanup_container sx

write_preset "$WORK/x/models.ini" "bad|hf-repo=ggml-org/this-repo-does-not-exist-GGUF:Q4_K_M;load-on-startup=true"
start=$(now_ms)
run_router sbad 18087 llama-s1 "$WORK/x/models.ini"
TIMEOUT=120 poll_ready 18087 router "$OUT/bad-timeline.txt" "$start" bad >/dev/null
md "- bad hf-repo: status=\`$(curl -s localhost:18087/models | jq -c '.data[] | select(.id=="bad") | .status')\` /health=$(probe localhost:18087/health)"
md '```'; cat "$OUT/bad-timeline.txt" >> "$SUMMARY"; md '```'
docker logs sbad > "$OUT/bad-container.log" 2>&1
cleanup_container sbad

write_preset "$WORK/x/models.ini" "a|model=/models/$GGUF;load-on-startup=true;c=512" "b|model=/models/$GGUF;load-on-startup=true;c=512"
run_router smax 18088 llama-s1 "$WORK/x/models.ini" -e LLAMA_ARG_MODELS_MAX=1
sleep 10
md "- 2 load-on-startup models with LLAMA_ARG_MODELS_MAX=1: running=$(docker inspect -f '{{.State.Running}}' smax) exit=$(docker inspect -f '{{.State.ExitCode}}' smax) models=\`$(curl -s localhost:18088/models | jq -c '[.data[] | {id, s: .status.value}]' 2>/dev/null)\` log=\`$(docker logs smax 2>&1 | grep -iE 'error|max' | head -3 | tr '\n' ' ' | cut -c1-300)\`"
cleanup_container smax

write_preset "$WORK/x/models.ini" "uitest|model=/models/$GGUF;load-on-startup=true;c=512"
run_router sui 18089 llama-s1 "$WORK/x/models.ini" -e LLAMA_ARG_UI=false
sleep 5
md "- LLAMA_ARG_UI=false: GET / = $(probe localhost:18089/); with --no-ui arg:"
cleanup_container sui
docker run -d --name sui2 -p 18089:8080 -v llama-s1:/models -v "$WORK/x:/presets:ro" "$IMAGE" --models-preset /presets/models.ini --no-ui >/dev/null
sleep 5
md "  GET / = $(probe localhost:18089/)"
cleanup_container sui2

log "done"
cat "$SUMMARY"
if [[ -n "${GITHUB_STEP_SUMMARY:-}" ]]; then cat "$SUMMARY" >> "$GITHUB_STEP_SUMMARY"; fi
exit 0
