# Wine DB — Implementation Plan

> **Status: M1 complete (2026-07-23). Start at M2.**
>
> **Read [RESEARCH.md](./RESEARCH.md) first.** It has the verified channel ID, the real description/VTT formats with examples, the boilerplate strip list, fixture video IDs, and local environment state. Those findings cost a round of live YouTube probing to obtain and several are not guessable.

## Already done

**M1 — ingest, no LLM spend.** `docker-compose.yml` (mssql on :1433), the full schema as an EF Core
migration, and the `migrate` / `sync-videos` / `fetch-details` verbs on `WineDb.Ingest`. Serilog logs
to console and Seq. Run against the live channel: 437 `Video` rows with descriptions and VTT.

```
src/WineDb.Core/Entities/        Video, Wine, BatchJob, enums
src/WineDb.Core/WineDbContext.cs + WineDbContextFactory.cs (design-time)
src/WineDb.Core/Migrations/      InitialSchema
src/WineDb.Ingest/               Program.cs (config, Serilog, dispatch), CliOptions, YtDlpRunner,
                                 Commands/SyncVideosCommand.cs, Commands/FetchDetailsCommand.cs
```

Two deviations from the schema as drafted below, both in `Video`:

- **`DetailsFetchedAt` / `DetailsFetchError`** — the idempotency key for `fetch-details`. Set only on
  success, so an interrupted or failed run leaves the video in the work set, and a video with no
  captions is not retried forever.
- **`ListingPosition`** — position in the channel listing when first seen. `PublishedAt` is unknown
  until `fetch-details` has run, so without this there's no "newest first" to work through.

Still nothing for M2 onward: no `web/`, no Anthropic or Testcontainers packages, no tests, and
`WineDb.Api` is still the stock `Hello World!`.

**Start at M2** in the Milestones table below.

## Context

You want a personal database of wines mentioned on the **Bottle Shock** YouTube channel, so you can browse them and buy some to try. Nothing exists yet — the repo is empty apart from `CLAUDE.md` and a `.gitignore`.

The key finding from probing the channel (`UCr50MoMwqZzE9BUXpJvzK5A`, **437 videos**): the video *descriptions* already contain the wine lineup in near-structured form, and a timestamp index that maps each wine to a segment of the video.

```
BUY THE WINES:
Wine #1 - https://www.differentdrop.com/products/2024-prophets-rock-pinot-gris
...
TIMESTAMPS
00:47 - 2024 Prophet's Rock Pinot Gris
02:55 - 2023 Rippon Gewurztraminer
10:42 - Group Chat!
```

This shapes the whole design:

- **Wine identity** (producer, vintage, grape) comes from the description — short, cheap, high-signal input.
- **Timestamps let us slice the transcript per-wine**, so tasting notes are extracted from a ~1–2k-token segment instead of an 11k-token full transcript. This is the single biggest cost and accuracy lever.
- Roughly **half** the videos have a lineup; the rest are educational/vlog/shorts with no wines. The pipeline must cheaply classify and skip those.

Format is *not* consistent across the back catalogue — newer videos use `TIMESTAMPS` / `BUY THE WINES:`, older ones use `Timestamps:` / `Links to Wine:`, and some list wines with no timestamps at all. Regex-per-format would be brittle, so an LLM pass parses the description into a fixed schema. Auto-captions exist for every video but are noisy (`"rezlingesque gvertzy"`, `"sulurous"`) — which is why Opus handles the transcript pass.

**Decisions taken:** identity + tasting notes in v1; `claude-opus-4-8` for both passes; price extracted from what's said/written only (no retailer scraping).

## Prerequisites (you)

- `ANTHROPIC_API_KEY` is **not set** and the `ant` CLI is not installed. Get a key from the Console; we'll store it via `dotnet user-secrets`, never in the repo.
- `yt-dlp` is installed but 4 months stale (`2026.03.17`) — YouTube extractors rot fast. `pip install -U yt-dlp` before the backfill.

## Architecture

Local-only, one `docker compose up` + one `dotnet run`.

```
wine-db.sln
├── src/WineDb.Core        entities, EF Core DbContext, VTT/description parsers, extraction services
├── src/WineDb.Ingest      console app — the pipeline CLI (sync / fetch / extract / refresh)
├── src/WineDb.Api         ASP.NET Core minimal API, also serves the built SPA
├── web/                   React + Vite + TS
├── tests/WineDb.Tests     xunit — unit + Testcontainers integration
└── docker-compose.yml     mssql/server:2022 on :1433 (free; your other instance is on 64499)
```

Three C# projects, not one per concern. `WineDb.Core` holds anything Ingest and Api both need.

**Dependencies:** `Anthropic` (official C# SDK), `Microsoft.EntityFrameworkCore.SqlServer`, `Serilog.AspNetCore` + `Serilog.Sinks.Seq` (Seq is already running on `:5341` — free observability, no setup), `Testcontainers.MsSql`. `yt-dlp` is shelled out to, not wrapped — it's the boring choice and its JSON output is stable.

## Data model

Deliberately flat. A `Wine` row is **one mention in one video**, not a canonical wine — the same bottle appearing in three videos is three rows. Grouping happens in queries via `NormalizedKey`. No `Producer`/`Region` lookup tables; that's premature for a single-user browse app.

```
Video
  Id                string PK      -- YouTube video id
  Title, Description, DurationSeconds, PublishedAt
  TranscriptVtt     nvarchar(max)? -- raw, as fetched
  DescriptionHash   string         -- change detection for re-extraction
  ExtractionState   enum           -- Pending | Extracted | NoWines | Failed
  ExtractedAt, ExtractionModel, ExtractionError

Wine
  Id                int PK
  VideoId           FK -> Video
  OrdinalInVideo    int
  RawLabel          string         -- verbatim, e.g. "2024 Prophet's Rock Pinot Gris"
  NormalizedKey     string         -- lowercased producer|vintage|grape, for cross-video grouping
  Producer, Grape, Region, Country string?
  Vintage           int?
  Colour            enum           -- Red | White | Rose | Sparkling | Orange | Fortified | Unknown
  PriceAud          decimal?
  PriceConfidence   enum           -- Stated | Inferred | Unknown
  StartSeconds, EndSeconds int?
  PurchaseUrl       string?
  TastingNotes      nvarchar(max)?
  Descriptors       nvarchar(max)? -- JSON array
  Verdict           string?
  NotesExtractedAt  datetime?

BatchJob
  Id, AnthropicBatchId, Phase (Descriptions|Notes), Status, CreatedAt, CompletedAt, RequestCount
```

`BatchJob` exists because Batch API jobs can take up to 24h — a crashed poller must be able to resume rather than re-spend.

## Pipeline

Four idempotent commands on `WineDb.Ingest`. Each is separately runnable and re-runnable.

### 1. `sync-videos` — no LLM
`yt-dlp --flat-playlist --print "%(id)s|%(duration)s|%(title)s"` on the channel → upsert `Video` rows. Seconds to run, free. Verified working: returns all 437.

### 2. `fetch-details` — no LLM
For videos missing description or transcript: `yt-dlp --skip-download --print "%(description)s"` and `--write-auto-sub --sub-lang en --sub-format vtt`. Store raw VTT. Sequential with a delay — ~2s/video, so **~15 min** for the full backfill. Verified working on a sample video.

### 3. `extract-wines` — Claude pass 1 (description → wines)
Before sending, strip affiliate boilerplate (`geni.us`, `ko-fi`, `buymeacoffee`, `discord`, `instagram`, the hashtag wall, mailing address) — this is deterministic C# and cuts input tokens ~40%.

Structured output via `output_config.format` (json_schema, `strict`-style with `additionalProperties: false`):

```json
{ "has_wine_lineup": bool,
  "wines": [{ "ordinal": int, "raw_label": string, "producer": string|null,
              "vintage": int|null, "grape": string|null, "colour": enum,
              "region": string|null, "country": string|null,
              "price_aud": number|null, "start_seconds": int|null,
              "purchase_url": string|null }] }
```

`has_wine_lineup: false` → `ExtractionState = NoWines`, video costs one cheap call and is never revisited.

**`end_seconds` is computed in C#, not by the model** — next wine's start, else the next non-wine timestamp entry (`Group Chat!`, `Wine Of The Week!`), else `start + 180`. Deterministic beats plausible.

### 4. `extract-notes` — Claude pass 2 (transcript slice → notes)
Only for wines with a resolved `[start, end)`. The VTT needs cleaning first: yt-dlp auto-captions emit each line twice, once with inline `<00:00:43.600><c>` word timings. Dedupe, strip markup, take cues in range → ~1–2k tokens.

Output: `{ tasting_notes, descriptors[], verdict|null, price_mentioned_aud|null }`. A stated price here upgrades `PriceConfidence` to `Stated`.

### Batching, cost, and safety

Backfill goes through the **Message Batches API** (50% off, results in any order — key by `custom_id`, never position). `custom_id` is `desc:{videoId}` / `notes:{wineId}`. ~437 + ~1270 requests, one batch per phase.

Estimated one-off backfill on `claude-opus-4-8` at batch rates:

| Pass | Requests | Est. cost |
|---|---|---|
| 1 — descriptions | 437 | ~$3.50 |
| 2 — tasting notes | ~1,270 | ~$10.00 |
| **Total** | | **~$13** |

(Slightly above the ~$11 I quoted while asking — pass 2 dominates and I've since sized the per-wine segment properly. Weekly upkeep is a few cents.)

Guard rails, given this spends real money:
- **`--dry-run` on every extract command** prints the work set and a token/cost estimate (via `messages.count_tokens`) and exits. Run this first, every time.
- **`--limit N`** to trial on 10 videos and eyeball output before committing to 437.
- Re-runs only touch `Pending`/`Failed`; `--force` re-does `Extracted`. `DescriptionHash` triggers re-extraction when a description changes upstream.
- Incremental (new weekly video) uses the synchronous API, not batch — latency doesn't matter but a 24h wait for one video is silly.

Prompt caching is wired on the system block but **not counted on**: Opus 4.8's minimum cacheable prefix is 4096 tokens and our system prompts are shorter, so it may silently no-op. Not worth padding the prompt to chase it.

## API

ASP.NET Core minimal API, EF Core, serves the built SPA as static files so it's one process.

```
GET /api/wines?search=&colour=&grape=&country=&minPrice=&maxPrice=&sort=&page=   paged, grouped by NormalizedKey
GET /api/wines/{id}        detail: notes, descriptors, verdict, video deep-link
GET /api/facets            distinct grapes/countries/colours for the filter UI
GET /api/videos/{id}
```

## Web

React + Vite + TS, hand-rolled CSS, no component library — you asked for basic.

- **List**: sortable table (name, vintage, grape, colour, region, price), filter sidebar, search box.
- **Detail**: tasting notes, descriptor chips, and a *"watch this bit"* link — `youtube.com/watch?v={id}&t={startSeconds}s`. This is the payoff of storing timestamps: one click to the exact moment they taste it.

## Testing

Per your philosophy — integration for the flows that matter, unit for the fiddly logic.

Fixtures don't need re-probing YouTube — the four shapes are already in the local DB. Pull them out
with sqlcmd (`-y 0` is what stops it wrapping long text; it is mutually exclusive with `-h`):

```bash
docker exec wine-db-mssql /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P 'WineDb!Local1' -C \
  -d WineDb -y 0 -Q "SET NOCOUNT ON; SELECT Description FROM Videos WHERE Id='7DNwPf5gvtw'"
```

**Unit** (`WineDb.Tests`), against fixtures saved from real videos:
- VTT parser: dedup, markup strip, slice by time range.
- Description boilerplate stripper.
- `end_seconds` derivation, incl. the "next entry is `Group Chat!`" case.

**Integration**, Testcontainers MSSQL:
- Full ingest → extract → query, with the Anthropic client faked. Fixtures cover the four real shapes I found: new format (`7DNwPf5gvtw`), old format `Links to Wine:` (`e5TwXrvacjs`), lineup with no timestamps (`M-Uf6ROLusg`), and a no-wine short (`4FkNTjzFuhQ`).
- Idempotency: run the pipeline twice, assert no duplicate wines and no second API call.

**Live** (`[Trait("Category","Live")]`, excluded by default): hits the real API for `7DNwPf5gvtw`, asserts 6 wines with non-null producers. No output snapshotting — the model is nondeterministic and snapshotting its prose would be a brittle test of business logic.

## Milestones

| # | Deliverable | Verify by |
|---|---|---|
| ~~M1~~ | ~~compose + schema + `sync-videos` + `fetch-details`~~ | **Done 2026-07-23** — 437 `Video` rows with descriptions + VTT. No LLM spend. |
| M2 | pass 1 + batch plumbing | `--dry-run`, then `--limit 10`, eyeball, then full backfill |
| M3 | pass 2 tasting notes | spot-check notes against the video at the timestamp |
| M4 | API + React UI | browse, filter, click through to YouTube |
| M5 | `refresh` command for new videos | run against the channel, only new videos processed |

M1 is entirely free and de-risks the expensive part — if yt-dlp output disappoints, we find out before spending anything.

## Verification (end to end)

```bash
docker compose up -d                                    # mssql on :1433, ~15s to healthy
dotnet run --project src/WineDb.Ingest -- migrate       # also runs automatically before every verb
dotnet run --project src/WineDb.Ingest -- sync-videos
dotnet run --project src/WineDb.Ingest -- fetch-details --dry-run   # prints the work set
dotnet run --project src/WineDb.Ingest -- fetch-details             # ~30 min for 437, resumable
dotnet run --project src/WineDb.Ingest -- extract-wines --dry-run     # cost estimate, no spend
dotnet run --project src/WineDb.Ingest -- extract-wines --limit 10    # trial
dotnet run --project src/WineDb.Ingest -- extract-wines               # full backfill (batch)
dotnet run --project src/WineDb.Ingest -- extract-notes
dotnet test                                             # unit + integration
cd web && npm run build && cd .. && dotnet run --project src/WineDb.Api
```

Then open the app, filter to Pinot Noir under $60, and click through to the tasting moment. Logs and per-video token/cost land in Seq at http://localhost:5341.

## Risks

- **yt-dlp breakage** — YouTube changes break extractors regularly. Mitigated by storing raw description/VTT in the DB, so extraction never needs to re-fetch.
- **Older videos have no timestamps** — those wines get identity but no tasting notes. Acceptable; `TastingNotes` is nullable and the UI shows what it has.
- **Auto-caption quality** — mangled wine names in transcripts. Mitigated by taking identity from the description and only asking the transcript for *notes*, where phonetic noise matters much less.
