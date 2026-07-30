#!/usr/bin/env bash
#
# Imports new videos from the channel and extracts their wines and tasting notes.
#
#   ./scripts/import-wines.sh                 dry run — changes nothing, spends nothing (default)
#   ./scripts/import-wines.sh --apply         actually run it; prompts before each paid step
#   ./scripts/import-wines.sh --apply --yes   no prompts, for an unattended run
#   ./scripts/import-wines.sh --apply --limit 5
#   ./scripts/import-wines.sh --apply --video 7DNwPf5gvtw
#
# Steps 1-2 and 5 are free. Steps 3-4 call the Claude API and cost money — roughly $13 for the whole
# 437-video back catalogue, proportionally less for the handful of videos a refresh finds. Both
# extract commands skip work already done, so re-running is cheap by design.
#
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
INGEST=("dotnet" "run" "--project" "${ROOT}/src/WineDb.Ingest" "--")
CONTAINER=wine-db-mssql

apply=0
assume_yes=0
passthrough=()

while [ $# -gt 0 ]; do
  case "$1" in
    --apply) apply=1 ;;
    --yes|-y) assume_yes=1 ;;
    --limit|--video) passthrough+=("$1" "$2"); shift ;;
    --limit=*|--video=*|--force) passthrough+=("$1") ;;
    -h|--help) sed -n '2,14p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) echo "Unknown option '$1'. Try --help." >&2; exit 2 ;;
  esac
  shift
done

say() { printf '\n\033[35m==> %s\033[0m\n' "$*"; }

# Every step runs with --dry-run until --apply is passed, including the free deterministic ones.
# That has already caught two data-corrupting bugs in this repo.
run_step() {
  local label="$1"; shift
  say "$label"
  if [ "$apply" = 1 ]; then
    "${INGEST[@]}" "$@" "${passthrough[@]+"${passthrough[@]}"}"
  else
    "${INGEST[@]}" "$@" --dry-run "${passthrough[@]+"${passthrough[@]}"}"
  fi
}

# Paid steps always show the dry run first — it prints the work set and a cost estimate — and then
# ask, because --dry-run alone does not validate the output schema against the API.
run_paid_step() {
  local label="$1"; shift
  say "$label — estimate"
  "${INGEST[@]}" "$@" --dry-run "${passthrough[@]+"${passthrough[@]}"}"

  if [ "$apply" = 0 ]; then
    return
  fi

  if [ "$assume_yes" = 0 ]; then
    printf '\nSubmit this batch and spend the money? [y/N] '
    read -r reply </dev/tty
    case "$reply" in
      y|Y|yes|YES) ;;
      *) echo "Skipped."; return ;;
    esac
  fi

  say "$label — running"
  "${INGEST[@]}" "$@" "${passthrough[@]+"${passthrough[@]}"}"
}

if [ -z "$(docker ps -q -f "name=^${CONTAINER}$")" ]; then
  say "Starting ${CONTAINER}"
  docker compose -f "${ROOT}/docker-compose.yml" up -d
  for _ in $(seq 1 60); do
    [ "$(docker inspect --format '{{.State.Health.Status}}' "${CONTAINER}" 2>/dev/null || echo starting)" = healthy ] && break
    sleep 1
  done
fi

if [ "$apply" = 0 ]; then
  say "DRY RUN — nothing will be changed or spent. Re-run with --apply when the plan looks right."
fi

run_step      "1/7  sync-videos    (free)  — list the channel, upsert new videos" sync-videos
run_step      "2/7  fetch-details  (free)  — description + captions for anything missing" fetch-details
run_paid_step "3/7  extract-wines  (PAID)  — description -> wines" extract-wines
run_paid_step "4/7  extract-notes  (PAID)  — transcript slice -> tasting notes" extract-notes
run_step      "5/7  normalize-grapes (free) — split grape strings into canonical varieties" normalize-grapes
# Before scoring, not after: a verdict carrying a literal escape is corrupted input to pass 3.
run_step      "6/7  normalize-text (free)  — decode leftover \\uXXXX escapes in notes and verdicts" normalize-text
run_paid_step "7/7  score-verdicts (PAID)  — verdict -> 0-5 enthusiasm score (Haiku, ~\$0.45 for the lot)" score-verdicts

say "Done. Browse it with ./scripts/run-local.sh"
