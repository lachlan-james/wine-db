#!/usr/bin/env bash
#
# Runs the app locally: MSSQL, the API, and the UI.
#
#   ./scripts/run-local.sh          build the SPA, serve everything from the API on :5180
#   ./scripts/run-local.sh --dev    API on :5180 + Vite dev server on :5173 with HMR
#   ./scripts/run-local.sh --skip-build
#
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
API_PORT=5180
API_URL="http://localhost:${API_PORT}"
CONTAINER=wine-db-mssql

mode=serve
skip_build=0

for arg in "$@"; do
  case "$arg" in
    --dev) mode=dev ;;
    --skip-build) skip_build=1 ;;
    -h|--help) sed -n '2,8p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) echo "Unknown option '$arg'. Try --help." >&2; exit 2 ;;
  esac
done

say() { printf '\033[35m==>\033[0m %s\n' "$*"; }

# Kestrel's answer to an occupied port is a 60-line stack trace. Say it in one line instead.
existing="$(lsof -ti "tcp:${API_PORT}" -sTCP:LISTEN 2>/dev/null || true)"
if [ -n "$existing" ]; then
  echo "Port ${API_PORT} is already in use by PID ${existing//$'\n'/ } — an API from an earlier run." >&2
  echo "Stop it with:  kill ${existing//$'\n'/ }" >&2
  exit 1
fi

# --- database ---------------------------------------------------------------

if [ -z "$(docker ps -q -f "name=^${CONTAINER}$")" ]; then
  say "Starting ${CONTAINER}"
  docker compose -f "${ROOT}/docker-compose.yml" up -d
fi

# The API fails fast and unhelpfully if SQL Server is still coming up.
say "Waiting for SQL Server"
for _ in $(seq 1 60); do
  health="$(docker inspect --format '{{.State.Health.Status}}' "${CONTAINER}" 2>/dev/null || echo starting)"
  [ "$health" = healthy ] && break
  sleep 1
done
if [ "${health:-}" != healthy ]; then
  echo "${CONTAINER} did not become healthy. Check: docker logs ${CONTAINER}" >&2
  exit 1
fi

# --- ui ---------------------------------------------------------------------

if [ ! -d "${ROOT}/web/node_modules" ]; then
  say "Installing web dependencies"
  (cd "${ROOT}/web" && npm install)
fi

if [ "$mode" = serve ] && [ "$skip_build" = 0 ]; then
  # Builds into src/WineDb.Api/wwwroot, which the API serves as static files.
  say "Building the SPA"
  (cd "${ROOT}/web" && npm run build)
fi

# --- api --------------------------------------------------------------------

if [ "$mode" = serve ]; then
  say "API and UI on ${API_URL}"
  exec dotnet run --project "${ROOT}/src/WineDb.Api" --urls "${API_URL}"
fi

say "API on ${API_URL}"
dotnet run --project "${ROOT}/src/WineDb.Api" --urls "${API_URL}" &
api_pid=$!
trap 'kill "${api_pid}" 2>/dev/null || true' EXIT INT TERM

for _ in $(seq 1 60); do
  curl -sf "${API_URL}/api/health" >/dev/null && break
  # If the API died on startup there is no point waiting out the loop.
  kill -0 "${api_pid}" 2>/dev/null || { echo "API exited during startup." >&2; exit 1; }
  sleep 1
done

say "UI on http://localhost:5173 (proxying /api to ${API_URL})"
cd "${ROOT}/web" && npm run dev
