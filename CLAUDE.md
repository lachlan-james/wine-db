# Wine Db

App/tool that records good wines mentioned in blind tastings and reviews from the Bottle Shock
YouTube channel — the only channel we use for now.

## What It Is

Stores wines mentioned on the channel with, where possible, their variety (white/red), grape,
region, country, year and price. Plus tasting notes where we can get them.

## Who It's For

Lachlan, so I can buy some of these wines to try sometimes.

## Tech

- C# dotnet 10. MSSQL as a container.
- Very basic UI to view the wines and their details. No fancy stuff. ReactJS is good for myself.
- Wine extraction uses the Claude API (`claude-opus-4-8`) — see the plan for the two-pass design.

## Live deployment

Local run only, we won't deploy this.

---

## Docs — read these before working on this repo

| File | What's in it |
|---|---|
| [docs/PLAN.md](docs/PLAN.md) | Approved implementation plan: architecture, schema, pipeline, milestones, cost. **Current status and where to start are at the top.** |
| [docs/RESEARCH.md](docs/RESEARCH.md) | Verified findings about the actual YouTube channel — formats, quirks, fixture IDs, environment state. Read before writing any parser. |

## Facts that bite

- The channel handle `@bottleshock` **404s**. Use the channel ID `UCr50MoMwqZzE9BUXpJvzK5A`. 437 videos.
- Wine *identity* comes from the video **description** (semi-structured, with a timestamp index).
  Tasting *notes* come from the transcript sliced by those timestamps. Never take wine names from
  the transcript — auto-captions mangle them ("rezlingesque gvertzy" = Riesling-esque, Gewürztraminer).
- Description format varies across the back catalogue (three variants + no-lineup videos), which is
  why parsing is an LLM pass rather than regex. Roughly half the videos have no wines at all.
- Backfilling all 437 videos costs roughly **$13** one-off via the Batch API. Every extract command
  must support `--dry-run` and `--limit N`; run those before any full backfill.
- `ANTHROPIC_API_KEY` is not set locally and the `ant` CLI isn't installed. Store the key with
  `dotnet user-secrets` — never in the repo.
- Use port **1433** for our MSSQL (`docker compose up -d` → `wine-db-mssql`). Port 64499 is an
  unrelated MSSQL container; leave it alone. Seq is already running on `:5341` and is the log sink.
- Video **titles are A/B tested by YouTube** — a handful change between two listings seconds apart.
  `sync-videos` reporting "N changed" on a no-op re-run is expected, not a bug. Key on video id only.
- **`yt-dlp --sub-langs` is a regex.** `"en.*"` matches all 16 English tracks a video carries
  (including auto-translations of English into English) and will get you HTTP 429'd mid-backfill.
  Pass the exact track name.
- **Batch `custom_id` must match `^[a-zA-Z0-9_-]{1,64}$`** — no colons — and one bad id rejects the
  whole batch. Use `BatchCustomId`.
- **Always `--dry-run` first, including for free deterministic commands.** It caught two separate
  data-corrupting bugs during M2, one of which would have stripped the vintage off 577 wines.
- **`--dry-run` is not enough on its own before a batch** — it only calls `count_tokens` and never
  validates the output schema. Trial 5 real items first. That caught an unsupported `maxItems`
  keyword that would have rejected all 1,264 pass 2 requests at submission.
- **The data pipeline is finished.** 1,389 wines, 1,250 with tasting notes, 36 with a price actually
  said aloud. No further LLM spend is needed. Note-to-wine slice alignment is verified correct.
- **M4 is done too — the API and UI exist.** `./scripts/run-local.sh` starts the database, builds
  the SPA and serves everything on :5180; `--dev` gives Vite HMR on :5173 instead.
  `./scripts/import-wines.sh` runs the whole ingest chain and is **dry-run unless you pass
  `--apply`**. `npm run build` writes into `src/WineDb.Api/wwwroot/`, which is **gitignored** —
  don't commit it, and don't be surprised when a fresh clone has no SPA.
- **Grape strings are free text from the description** — a blend arrives as "Grenache / Syrah",
  "Cinsault Grenache", "GSM" or "Nebbiolo Blend". `Wine.Grape` keeps that verbatim; the split
  canonical varieties live in `WineGrapes`, rebuilt by the free `normalize-grapes` command. **Filter
  and count on `WineGrapes`, display `Wine.Grape`.** Shiraz/Syrah and Pinot Gris/Grigio are kept
  apart on purpose.
- **Give the MSSQL container an explicit memory limit or it mis-sizes itself.** With none, it read
  the whole 7.6 GB Docker VM as physical memory and then settled on a 255 MB target, leaving ~5 MB of
  query workspace — so an ordinary paged query wanting a 9 MB grant waited 25 s in
  `RESOURCE_SEMAPHORE` and then ran with a minimum grant. `mem_limit: 3g` plus
  `MSSQL_MEMORY_LIMIT_MB: 2048` in compose took the workspace to 510 MB. Symptom to recognise:
  huge elapsed time, milliseconds of CPU. Diagnose with `SET STATISTICS TIME ON` and
  `sys.dm_exec_query_memory_grants` / `sys.dm_exec_query_resource_semaphores`.
- **Keep query memory grants small anyway** — the app must not depend on server tuning. **Never sort
  wide rows to return a page:** select the ids, then fetch those rows by key. And never
  `Include(w => w.Video)` in a list — `TranscriptVtt` rides along and inflates the grant.
- **EF cannot translate `ORDER BY` over a projected aggregate.** It compiles and then 500s at
  runtime. Group in SQL, sort the (small) facet lists in memory — `/api/facets` learned this the
  hard way.
