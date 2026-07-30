# Wine DB — Implementation Plan

> **Status: M1–M6 complete (2026-07-28). The plan is fully delivered — pipeline, API, UI, `refresh`, and verdict scoring. Nothing is outstanding.**
>
> **Read [RESEARCH.md](./RESEARCH.md) first.** It has the verified channel ID, the real description/VTT formats with examples, the boilerplate strip list, fixture video IDs, and local environment state. Several findings there cost live probing or a failed run to obtain and are not guessable.

## Start here (next session)

**Everything is done.** 438 videos, 1,389 wines, 1,250 with tasting notes, **1,253 scored for
enthusiasm**, ~$13.45 spent in total. The API and UI are built and running against that data.
203 tests green.

There is no next milestone. What remains is operating it: run `refresh` when the channel posts,
and `sync-retail` when the prices look stale.

### Running it

```bash
./scripts/run-local.sh          # mssql + build the SPA + serve everything on :5180
./scripts/run-local.sh --dev    # API on :5180, Vite with HMR on :5173
./scripts/import-wines.sh       # dry run of the full ingest: what's new, what it would cost
./scripts/import-wines.sh --apply

dotnet run --project src/WineDb.Ingest -- refresh            # the same chain, unattended
dotnet run --project src/WineDb.Ingest -- refresh --dry-run
```

Both scripts start `wine-db-mssql` if it isn't up and wait for it to report healthy.
`import-wines.sh` chains sync-videos → fetch-details → extract-wines → extract-notes →
normalize-grapes → normalize-text → score-verdicts; it is
**dry-run by default**, and even with `--apply` it shows the cost estimate and asks before each of
the three paid steps. `--limit N`, `--video ID` and `--force` pass straight through to the CLI.

`refresh` (M5) runs the same chain plus `sync-retail` in one process, without the prompts, and is
what a weekly cron would call. It refuses a backfill-sized work set (>25 videos or >150 wines)
without `--force`, so it can never quietly turn into the $13 backfill.

Underneath, `npm run build` writes into `src/WineDb.Api/wwwroot/`, which is gitignored — the API
serves whatever is there and works fine with nothing there at all.

1. **No further LLM spend is needed** unless the channel publishes new videos, or you re-run a pass
   with `--force`. All three passes are idempotent and skip completed work.
2. **Note-to-wine slice alignment has been verified** (2026-07-24) — see the M4 notes below.
3. **The enthusiasm scores are the model's read of a verdict that was itself a paraphrase.** They
   are good for "show me 30 wines worth buying" and are not ratings. The UI keeps the verdict next
   to the number for exactly this reason.

### Current data state

| | |
|---|---|
| Videos | 438, all with descriptions; 426 with transcripts (12 genuinely have no English captions) |
| Extracted / NoWines / Failed | 257 / 181 / **0** |
| Wines | 1,389 across 257 videos |
| Field completeness | producer 1366, purchase URL 1296, vintage 1253, colour 1341, region 940 |
| Tasting notes | **1,250** wines; 1,248 with descriptors, 1,253 with a verdict |
| Enthusiasm | **1,253 scored**, 136 never scored (no verdict to score). 5: 222, 4: 610, 3: 217, 2: 166, 1: 31, 0: 7 |
| Prices | 36 `Stated` (said aloud after the reveal, $23–$120), 26 `Inferred` (from the description) |
| No notes, by reason | 69 wines on videos with no timestamp index, 49 with no transcript, 19 whose segment turned out to have nothing in it, 2 whose slice was too short to send |

The 19 empty segments carry a `NotesExtractedAt` stamp with null notes, deliberately: that is what
stops them being paid for again on every subsequent run. `--force` is the way to retry them.

Red 641, White 507, Sparkling 81, Rosé 51, Orange 47, Unknown 36, Fortified 14.
Australia 668, France 194, Italy 173, New Zealand 50, Spain 41, South Africa 36.

### What each milestone actually produced

**M1 — ingest, no LLM spend.** `docker-compose.yml` (mssql on :1433), the schema as an EF Core
migration, `migrate` / `sync-videos` / `fetch-details`. Serilog to console and Seq.

**M2 — pass 1, ~$5 spent.** `DescriptionCleaner`, `TimestampIndex`, `WineExtractionSchema`,
`WineExtractionPrompt`, `WineNormalizer`, `WineLabel`, `ExtractionWriter`, `BatchCustomId`, plus
`extract-wines` and `relabel-wines` on the CLI.

**M3 — pass 2, ~$8 spent.** `VttParser` (de-duplicates yt-dlp's rolling two-line window and slices
by time; measured 66.5% token saving, which came straight off pass 2), then
`NotesExtractionSchema`, `NotesExtractionPrompt`, `NotesWriter`, `NotesExtractor`, the shared
`BatchResults` helper, and `extract-notes` on the CLI. The full batch was 1,264 requests: **1,264
applied, 0 failed, 3 minutes end to end**, estimated at $8.11 by `--dry-run`.

**M4 — API and UI, no LLM spend.** Minimal API over the finished data plus a React/Vite SPA that the
API serves from `wwwroot`, so it is one `dotnet run`. See "M4 as built" below for the deviations.

```
src/WineDb.Api/                  Program, WineEndpoints, WineQuery, Dtos
web/src/                         App, Filters, WineTable, WineDetail, api.ts, styles.css
src/WineDb.Core/Entities/        Video, Wine, WineGrape, BatchJob, enums
src/WineDb.Core/Parsing/         DescriptionCleaner, TimestampIndex, VttParser, GrapeParser,
                                 TextUnescaper
src/WineDb.Core/Extraction/      WineExtractionResult/Schema/Prompt, WineNormalizer, WineLabel,
                                 ExtractionWriter, BatchCustomId,
                                 NotesExtractionResult/Schema/Prompt, NotesWriter,
                                 VerdictScoringResult/Schema/Prompt, VerdictScoreWriter
src/WineDb.Ingest/Extraction/    WineExtractor, NotesExtractor, VerdictScorer, BatchResults
src/WineDb.Ingest/Commands/      SyncVideos, FetchDetails, ExtractWines, ExtractNotes,
                                 RelabelWines, NormalizeGrapes, NormalizeText, ScoreVerdicts,
                                 SyncRetail, Refresh
tests/WineDb.Tests/Fixtures/     4 descriptions + 2 VTTs, saved verbatim from the DB
```

Still untouched: no Testcontainers — the test suite is still all unit tests, and the API's query
logic is tested the same way (see below).

### M4 as built — deviations from the design further down

- **The list is not grouped by `NormalizedKey`.** The design said it would be. In the real data only
  122 of 1,389 rows are duplicates (1,267 distinct keys), and the key degenerates badly: with no
  vintage and no grape it collapses to the producer alone, so `unico zelo||` groups six unrelated
  wines. Grouping would have cost query complexity and merged wines that are not the same wine.
  Instead the list is flat and the *detail* page offers "Also tasted in" — only when the key carries
  a vintage or a grape (`WineQuery.IsGroupableKey`).
- **Facet ordering happens in memory.** EF cannot translate `ORDER BY` over a projected aggregate,
  which 500s the endpoint at runtime rather than failing to compile. The `GROUP BY` still runs in
  SQL; only the sort of a few hundred rows is client-side.
- **Search is case-insensitive because of the database collation, not the expression.** `Contains`
  is ordinal in LINQ-to-objects, so the unit-test fixtures are lowercase; verified against the live
  DB that `lychee`/`Lychee`/`LYCHEE` all return the same 10 rows.
- **A price filter means "has a price".** Only 62 of 1,389 wines have one at all, so a null price is
  excluded rather than treated as $0 — and the filter UI says so, or an empty result looks like a bug.
- **Region facets carry their country**, so choosing Australia narrows the region list from 231 to
  the ones that can actually match, and changing country clears the region.
- **The selected wine lives in the URL hash** (`#/wine/885`), so a bottle worth buying can be
  bookmarked. `replaceState`, not `pushState` — browsing shouldn't bury the back button.
- **Grapes are split into canonical varieties** in a `WineGrapes` table, rebuilt by the free,
  idempotent `normalize-grapes` command from `GrapeParser`. Pass 1 wrote the description verbatim,
  so one blend arrived a dozen ways — "Grenache / Syrah", "Cinsault Grenache", "GSM",
  "Nebbiolo Blend" — giving 239 facet values, most one row deep. Splitting on a known-variety
  dictionary (longest-match, so "Grenache Blanc" never resolves as bare Grenache) drops that to 158
  and makes the Grenache filter find the GSM: Grenache 42 -> 64, Cabernet Sauvignon 19 -> 44.
  A segment the dictionary cannot fully resolve is kept **verbatim** rather than half-parsed, so
  "Rhone red blend" survives visibly instead of becoming three invented varieties.
  Regional synonyms are deliberately *not* merged — Shiraz and Syrah, Pinot Gris and Pinot Grigio
  stay apart, because on this channel the name carries the style. Accent variants of the same name
  do merge ("Aligote" -> "Aligoté").
- **The list paginates on ids, then fetches those rows by key** — two queries, not one. Selecting the
  row data and sorting it in one statement makes SQL Server carry every wide `nvarchar` column
  through the sort and size the memory grant for it: **9 MB requested against a 5 MB workspace**, so
  the query sat in `RESOURCE_SEMAPHORE` for **25 seconds** before running with a minimum grant. CPU
  time for that same query was 29 ms and logical reads were 675 — it was pure waiting. Sorting ids
  alone needs a trivial grant. 25.1s → 0.16s.

  The container was mis-sizing itself as well, and that is fixed separately in `docker-compose.yml`:
  with no memory limit SQL Server read the whole 7.6 GB Docker VM as physical memory and then settled
  on a 255 MB target. `mem_limit: 3g` plus `MSSQL_MEMORY_LIMIT_MB: 2048` takes the query workspace
  from **5 MB to 510 MB**, and the original statement from 25.4s to 0.3s on its own. Both fixes are
  kept: the app should not depend on how much memory the server happens to have, and the server
  should not be running on 5 MB of workspace. `min server memory` is deliberately left at its
  default — a floor would hold memory permanently on a VM shared with other local SQL Servers.
- **The list projects, it does not `Include`.** `Include(w => w.Video)` selects every Video column,
  and one of them is `TranscriptVtt` — the entire auto-caption file, shipped on every list request
  and dragged through the sort. `Dto.ToRows` selects the fifteen columns a row displays.
- **A client abort is a 499, not a 500.** The UI cancels in-flight requests on every keystroke, and
  SqlClient reports the cancelled command as a `SqlException` ("Operation cancelled by user"), not an
  `OperationCanceledException` — so both are caught, and only when `RequestAborted` is set, leaving
  genuine failures as 500s. Without this every filter change logged a stack trace.
- **`WineQuery` is pure `IQueryable` composition**, so the exact expressions EF translates to SQL are
  unit-tested against a list, with no Testcontainers and no database. 15 tests, `WineQueryTests`.
- **Slice alignment verified.** For the 373 wines with a distinctive grape and a neighbour either
  side, the grape token appears in the wine's *own* notes 77 times vs 21/24 in the next/previous
  wine's — ~3.5x in the right direction, no skew either way. Manual check of `7DNwPf5gvtw` agreed.
  The notes are attached to the right bottles.

**Known duplication, deliberate.** `ExtractNotesCommand`'s poll-and-apply loop mirrors
`ExtractWinesCommand`'s rather than sharing a runner — pass 1 was proven and about to be re-run for
money, so its blast radius was kept at zero. Both passes have now completed real batches, so
unifying them is safe whenever it next gets in the way.

### Schema deviations from the draft below

- **`Video.DetailsFetchedAt` / `DetailsFetchError`** — the idempotency key for `fetch-details`. Set
  only on success, so an interrupted or failed run leaves the video in the work set, and a video
  with no captions is not retried forever.
- **`Video.ListingPosition`** — position in the channel listing when first seen. `PublishedAt` is
  unknown until `fetch-details` has run, so without this there's no "newest first" to work through.
- **`Wine.RawLabel` is tidied, not strictly verbatim.** Lineup numbering (`Wine #3 - `) is stripped
  and a URL-only label is replaced. See the labelling note under M2 lessons below.

## Lessons from the two Claude passes — read before writing a third

Both passes share the batch plumbing, so these apply to anything that spends money next.

- **Structured outputs reject `maxItems` on an array** — `"For 'array' type, property 'maxItems' is
  not supported"`, a 400 at request time. In the batch path that would have rejected all 1,264
  requests at submission. Express a cap in the property description and enforce it in C# instead.
  Caught by a 5-wine, $0.05 trial run before the batch. There is a test asserting the keyword never
  reappears in the schema.
- **Trial on 5 real items before every batch, even after `--dry-run` passes.** `--dry-run` only
  calls `count_tokens`, which does not validate the output schema — the request that fails is the
  one you never sent. The trial is the only step that exercises the whole request shape.
- **A guessed number is not a price.** The show's format is people guessing prices out loud, so the
  notes schema makes the model classify the basis (`revealed` / `guess` / `none`) and only
  `revealed` is written. Wine 1 of the fixture video contains "$38", "$25" and "28 bucks", all
  guesses, and all correctly dropped. 36 prices came back genuinely revealed.

- **`custom_id` must match `^[a-zA-Z0-9_-]{1,64}$`.** `desc:{videoId}` was rejected and *the whole
  batch* failed. Use `BatchCustomId.ForNotes(wineId)`, which is already written and tested.
- **`ProcessingStatus.ToString()` returns raw JSON, quotes included.** Comparing it to `ended`
  never matches and the poller spins forever against results you have already paid for. Use
  `WineExtractor.NormalizeStatus`.
- **Write the `BatchJob` row before polling.** This is what let a broken poller be killed and the
  batch recovered rather than resubmitted. It is proven, not theoretical — rely on it.
- **`--dry-run` twice caught bugs that would have corrupted data**, once in extraction costing and
  once in the relabel repair. Never skip it, including for free deterministic commands.
- **Be specific about which text a field comes from.** "Verbatim from the description" put product
  URLs in `RawLabel` for 17% of wines, because the `BUY THE WINES:` line is exactly as verbatim as
  the timestamp entry. The structured fields were right; only the label was ambiguous.
- **`Effort = low` is enough.** Every fixture came back perfect. This is mechanical extraction from
  text handed to the model, not reasoning. Leave `thinking` off (omitting it means no thinking on
  Opus 4.8) — structured outputs constrain the response anyway.
- **Costing:** input tokens are counted for real by `count_tokens` (free); only output is guessed,
  via `Pricing:EstimatedOutputTokensPerVideo` in `appsettings.json`. Pass 1 estimated $5.19 and the
  real work matched closely.
- **Pass 2 should be cheaper than the plan's $10.** Real segments average **77 seconds**, about
  520 tokens per slice, not the 1–2k assumed. With ~1,259 slices, estimate **$6–8** — but run
  `--dry-run` for a counted figure first.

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

  -- M6, written by score-verdicts. Null everywhere until that pass runs.
  Enthusiasm        int?           -- 0-5, see the rubric under score-verdicts
  EnthusiasmFlags   int            -- [Flags] enum: Unanimous | Divisive | BestOfFlight
                                   --              | WouldBuy | Cellarworthy
  ScoredAt          datetime?      -- stamped even on a 0, same trick as NotesExtractedAt

BatchJob
  Id, AnthropicBatchId, Phase (Descriptions|Notes|Verdicts), Status, CreatedAt, CompletedAt, RequestCount
```

`Enthusiasm` is nullable and `EnthusiasmFlags` is not: absent means "never scored", which is
different from "scored and unremarkable". The 136 wines with no `Verdict` at all stay null forever
and the UI must not sort them to the bottom as if they were disliked — exclude, don't coerce.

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

**Built and run.** `VttParser.Slice(vtt, start, end)` returns clean, de-duplicated prose for a
wine's segment; real segments average 78 seconds and ~1,330 characters, not the 1–2k tokens
originally assumed.

Work set: `Wine.StartSeconds IS NOT NULL AND Video.TranscriptVtt IS NOT NULL`, skipping wines that
already carry `NotesExtractedAt` unless `--force`. Slicing happens in C# *before* anything is sent,
so a wine whose segment is under 80 characters is skipped for free, and one over 12,000 characters
is truncated on a word boundary — a wine that is the last entry in a sparse index otherwise inherits
everything to the end of the video. The VTT is parsed once per video, not once per wine.

Output: `{ tasting_notes, descriptors[], verdict, price_aud, price_basis }`. `price_basis` is an
enum — only `revealed` is written, and it upgrades `PriceConfidence` to `Stated`; pass 1 only ever
sets `Inferred`.

The two things the prompt had to get right, both confirmed working on real data:

- **Auto-captions mangle wine names** — a real slice contains "rezlingesque gvertzy" for
  Riesling-esque / Gewürztraminer. The wine's identity (label, producer, grape, vintage, region) is
  passed in from the description and declared authoritative, so the model reads through the noise
  instead of re-identifying the wine. It came back as "a Riesling/Gewurztraminer-like character" on
  a wine it correctly kept as Pinot Gris, and spelled "sulurous" back as sulfurous.
- **Prices are said aloud constantly** and are nearly all guesses. See the `price_basis` lesson
  above.

`NotesExtractedAt` is stamped even when the model finds nothing, so an empty segment is not paid for
twice; a *failure* leaves it null, which is what keeps the wine in the work set. There is no notes
error column and none is needed.

### 5. `normalize-text` — no LLM, free

**Do this before M6, and separately from it.** 35 `Verdict` values, 1 `TastingNotes` and 3
`Descriptors` contain literal `—` / `é` escape sequences instead of the characters they
stand for — the notes writer unescaped some JSON string payloads and not others. It is visible in
the UI today ("Mixed reception `—` one taster found it a delight").

Deterministic C#: decode `\uXXXX` sequences in `Verdict`, `TastingNotes` and `Descriptors`.
`--dry-run` prints the affected rows and the before/after of each. Free, idempotent, and worth
running first so the scoring pass isn't reading corrupted input on those 35 rows.

Find them with:

```sql
SELECT Id, Verdict FROM Wines WHERE Verdict LIKE '%\u00%' OR Verdict LIKE '%\u20%';
```

### 6. `score-verdicts` — Claude pass 3 (verdict → enthusiasm score)

**Built and run.** 1,253 requests in one batch: 1,233 applied after a 20-wine trial, 0 failed, ~3
minutes. `--dry-run` priced it at $0.43 against the $0.30 forecast — the gap is the ~450-token
system prompt on every request, which prompt caching cannot recover because Haiku 4.5's minimum
cacheable prefix is larger than the whole prompt.

The question this answers is "which wines did Bottle Shock actually love", which the
data supports well: 1,253 of 1,389 wines carry a `Verdict`, and because they were all written by one
prompt in pass 2 the vocabulary is unusually regular.

**Why this is an LLM pass and not a lookup table.** A keyword scorer gets most of the way — the
first word alone is highly predictive (Well 246, Loved 159, Very 137, Divisive 52, Received 47,
Seen 43, Rated 28, Divided 27, Mixed 18, Poorly 7) and the signal phrases are consistent ("love"
241, "favourite" 95, "would buy" 231, "best" 19, "cellar" 29, divisive/divided 97). It breaks on the
**226 verdicts containing a concessive clause**, which is exactly where the interesting distinctions
live:

> Well liked overall as a nicely put-together wine, **though** seen as a bit too ripe and broad by some.
> A divisive, skin-contact style not for everyone **but** a hit with those who enjoyed it.

Both score as unqualified praise under keyword matching, and the second one inverts — the head
clause is negative and the wine was actually well received. Splitting on though/but and weighting
clauses is a rule pile that will keep growing. At $0.30 the model is cheaper than the rules.

Input per wine is `Verdict` plus `Descriptors` for context (average verdict is 73 characters, so
this is tiny). **Do not send `TastingNotes`** — it triples input size for a judgement the verdict
already summarises, and the verdict is the field pass 2 was asked to make evaluative.

Structured output, `additionalProperties: false`:

```json
{ "enthusiasm": 0-5,
  "unanimous": bool, "divisive": bool, "best_of_flight": bool,
  "would_buy": bool, "cellarworthy": bool }
```

Rubric to put in the prompt, anchored on real verdicts so the scale doesn't drift:

| Score | Means | Example verdict |
|---|---|---|
| 5 | Unreserved love, best of its flight, would buy by the case | "Loved by all — a gorgeous, powerful, well-integrated Chardonnay they'd happily buy by the dozen." |
| 4 | Clearly liked by everyone, no meaningful reservation | "Loved it — brilliant, juicy Riesling that will age well." |
| 3 | Liked, with a stated reservation, or liked by most but not all | "Well liked overall as a nicely put-together wine, though seen as a bit too ripe and broad by some." |
| 2 | Genuinely split, or pleasant but unremarkable | "Pleasant enough as a midweek daily drinker but nothing out of this world." |
| 1 | Mostly negative | "Poorly received…" |
| 0 | Actively disliked | |

**`divisive` is orthogonal to the score, not a low score.** "A divisive, skin-contact style not for
everyone but a hit with those who enjoyed it" is a 3 that some tasters would call a 5 — the flag is
what lets the UI say so instead of burying it. Same for a 5 that only one taster gave.

`ScoredAt` is stamped whenever a response comes back, including a 0, so re-runs don't re-spend;
`--force` re-scores. Wines with a null `Verdict` are never in the work set.

**What the trial changed.** `--limit 20` was run four times, ~1c each, reading all 20 against the
rubric every time. Three real defects, none of which `--dry-run` could have found:

1. **Plain praise scored 3 instead of 4.** The rubric says 3 needs a stated reservation, and the
   model was reading understated wording ("well liked as a tasty everyday red") as one. Fixed by
   saying so explicitly rather than by rewording the anchors.
2. **Flags fired on silence.** With the score fixed, `unanimous` started appearing on any verdict
   that merely failed to mention disagreement — and `divisive` went missing from "not perfect for
   everyone". Each flag now names the evidence it needs, and "silence is not evidence" is stated
   once for all of them.
3. **The top of the scale collapsed.** Evidence-gating the flags took "a clear favourite they'd buy
   by the six-pack" from 5 to 4, because it lacked the third signal. The 5 anchor now says
   explicitly that love plus *either* standout or multiple bottles is enough.

The lesson generalises: each fix moved something adjacent, and only reading the whole 20 each time
caught it. A single trial would have shipped defect 2 or 3.

**`effort` is not supported on Haiku 4.5 and must not be sent.** The other two passes set it on
every request; this one deliberately does not, which is why `ScoringSettings` is its own record
rather than a reuse of `ExtractionSettings`. Sending it would have been a 400 on all 1,253 batch
requests at submission — the same failure mode as the `maxItems` keyword in M3.

**Cost.** 1,253 requests, ~530 input (counted) / ~30 output tokens each including per-request prompt
overhead:

| Model | Batch rate in/out | Estimate |
|---|---|---|
| **Haiku 4.5** (recommended) | $0.50 / $2.50 per MTok | **~$0.28** |
| Sonnet 5 | $1.00 / $5.00 per MTok (intro) | ~$0.57 |

This is a short classification against a fixed rubric — the kind of task Haiku is for. Note this is
a deliberate departure from the `claude-opus-4-8` the other two passes use, and the reason is the
task, not the price: opus buys nothing here. **Trial `--limit 20` and read every one against the
rubric before the batch** — the same discipline that caught the `maxItems` schema rejection in M3.
`--dry-run` only prices it; it does not validate the output schema.

**Signals deliberately not used.** Repeat mentions across videos look like a strong "they liked it
enough to revisit" signal and are not: only **103 of 1,267 distinct `NormalizedKey` values appear in
more than one video**. Too thin to rank on, and confounded by the channel revisiting producers rather
than bottles.

### Batching, cost, and safety

Backfill goes through the **Message Batches API** (50% off, results in any order — key by `custom_id`, never position). `custom_id` is `desc:{videoId}` / `notes:{wineId}`. ~437 + ~1270 requests, one batch per phase.

Estimated one-off backfill on `claude-opus-4-8` at batch rates:

| Pass | Requests | Est. cost | Actual |
|---|---|---|---|
| 1 — descriptions | 437 | ~$3.50 | ~$5, in two runs (the first exhausted the balance with 2 videos left) |
| 2 — tasting notes | ~1,270 | ~$10.00 | 1,264 requests, `--dry-run` priced it at $8.11 |
| **Total** | | **~$13** | **~$13** |
| 3 — verdict scores (M6, Haiku 4.5) | 1,253 | ~$0.30 | not run |

The original $10 for pass 2 assumed 1–2k-token segments; measuring the real ones at ~78 seconds
brought it down. Weekly upkeep is a few cents.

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

**M6 additions.** `sort=enthusiasm` (descending, the "most loved" view) and `minEnthusiasm=N`.
`Enthusiasm` and `EnthusiasmFlags` are narrow scalars on `Wine`, so they cost the sorted query
nothing — same reasoning as the denormalised retail columns, and the same rule applies: select ids,
then fetch rows by key. **Unscored wines must be excluded from an enthusiasm sort, not sorted last** —
`NULL` is "we never asked", and 136 wines have no verdict to score. `/api/facets` gains an
enthusiasm bucket count and follows the existing drop-your-own-filter rule.

## Web

React + Vite + TS, hand-rolled CSS, no component library — you asked for basic.

- **List**: sortable table (name, vintage, grape, colour, region, price), filter sidebar, search box.
- **M6**: a "Most loved" sort and an enthusiasm column. Show the flags as chips — a `Divisive` 3 and
  a plain 3 are different recommendations and the score alone hides that. The verdict text is the
  evidence for the number, so keep it one click away rather than replacing it with a score.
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
- `normalize-text` unescaping: the real `—` rows, plus text containing a literal backslash-u
  that is *not* an escape, which must be left alone.

Don't snapshot M6 scores in tests — that is the brittle-test-of-business-logic case. Assert the
plumbing instead: work set excludes null verdicts, `ScoredAt` blocks re-spend, flags round-trip
through the enum, and an enthusiasm sort excludes unscored wines rather than ordering them last.

**Integration**, Testcontainers MSSQL:
- Full ingest → extract → query, with the Anthropic client faked. Fixtures cover the four real shapes I found: new format (`7DNwPf5gvtw`), old format `Links to Wine:` (`e5TwXrvacjs`), lineup with no timestamps (`M-Uf6ROLusg`), and a no-wine short (`4FkNTjzFuhQ`).
- Idempotency: run the pipeline twice, assert no duplicate wines and no second API call.

**Live** (`[Trait("Category","Live")]`, excluded by default): hits the real API for `7DNwPf5gvtw`, asserts 6 wines with non-null producers. No output snapshotting — the model is nondeterministic and snapshotting its prose would be a brittle test of business logic.

## Milestones

| # | Deliverable | Verify by |
|---|---|---|
| ~~M1~~ | ~~compose + schema + `sync-videos` + `fetch-details`~~ | **Done 2026-07-23** — 437 `Video` rows with descriptions + VTT. No LLM spend. |
| ~~M2~~ | ~~pass 1 + batch plumbing~~ | **Done 2026-07-23** — 1,389 wines from 257 videos, ~$5, across two runs (the first exhausted the balance with 2 videos left). |
| ~~M3~~ | ~~pass 2 tasting notes~~ | **Done 2026-07-23** — 1,250 wines with notes, 36 revealed prices. Batch of 1,264: all applied, none failed. Still worth spot-checking a few against the video at the timestamp. |
| ~~M4~~ | ~~API + React UI~~ | **Done 2026-07-24** — browse, filter, search notes, click through to the exact moment on YouTube. One `dotnet run` serves both. No LLM spend. |
| ~~M5~~ | ~~`refresh` command for new videos~~ | **Done 2026-07-28** — run against the live channel: 1 new video of 438 found, fetched, extracted (no lineup) and nothing else touched. |
| ~~M6~~ | ~~`normalize-text` (free) + `score-verdicts` + sort/filter in the UI~~ | **Done 2026-07-28** — 36 escaped rows repaired; 1,253 wines scored in one batch (1,233 applied, 0 failed) for ~$0.45; "Most loved" sort and an enthusiasm filter in the UI. |

### M5 and M6 as built — deviations from the design above

- **`refresh` also runs `normalize-text`, `score-verdicts` and `sync-retail`**, not just the four
  commands the design named. Both were written after this plan: without the retail sync a new wine
  shows "no price" until someone remembers to run it, and without scoring the new wines are the only
  unscored rows in a "Most loved" list, which reads as the model disliking them.
- **`refresh` refuses a backfill-sized work set without `--force`** (>25 videos or >150 wines). The
  verb says "refresh"; the guard makes that true. `import-wines.sh` remains the path that prices
  each step and asks.
- **The scoring pass sends no `effort`.** Haiku 4.5 rejects the parameter, and on the batch path
  that is a 400 on all 1,253 requests at submission. `ScoringSettings` is deliberately a separate
  record from `ExtractionSettings` so the two proven passes don't move when this one is tuned.
- **`normalize-text` parses the descriptor JSON rather than decoding the raw column.** All three
  descriptor rows that match the `\u` search are *correctly* escaped — `\u0027` for an apostrophe,
  `\u00E9` for é — written that way by `JsonSerializer` itself. Decoding the column text would have
  corrupted three working rows to repair none. The real corruption was 35 verdicts and 1 note, all
  plain text. 36 rows repaired, not the 39 forecast.
- **The 0-5 range is an `enum` in the schema, not `minimum`/`maximum`.** Structured outputs reject
  numerical constraints the same way they reject `maxItems`. There is a test asserting neither
  keyword reappears.
- **Four trial runs, not one.** Each rubric fix moved something adjacent — see the trial notes under
  `score-verdicts`. Reading all 20 outputs after every change is what caught it.

M1 is entirely free and de-risks the expensive part — if yt-dlp output disappoints, we find out before spending anything.

## Verification (end to end)

```bash
docker compose up -d                                    # mssql on :1433, ~15s to healthy
dotnet run --project src/WineDb.Ingest -- migrate       # also runs automatically before every verb
dotnet run --project src/WineDb.Ingest -- sync-videos
dotnet run --project src/WineDb.Ingest -- fetch-details --dry-run   # prints the work set
dotnet run --project src/WineDb.Ingest -- fetch-details             # ~30 min for 437, resumable
dotnet run --project src/WineDb.Ingest -- extract-wines --dry-run     # cost estimate, no spend
dotnet run --project src/WineDb.Ingest -- extract-wines --video ID    # single video, synchronous
dotnet run --project src/WineDb.Ingest -- extract-wines               # >20 videos routes to batch
dotnet run --project src/WineDb.Ingest -- relabel-wines --dry-run     # label repair, no spend
dotnet run --project src/WineDb.Ingest -- extract-notes --dry-run     # cost estimate, no spend
dotnet run --project src/WineDb.Ingest -- extract-notes --limit 5     # trial: read 5 notes first
dotnet run --project src/WineDb.Ingest -- extract-notes               # >20 wines routes to batch
dotnet run --project src/WineDb.Ingest -- normalize-text --dry-run    # M6: escaped-char repair, free
dotnet run --project src/WineDb.Ingest -- normalize-text
dotnet run --project src/WineDb.Ingest -- score-verdicts --dry-run    # cost estimate, no spend
dotnet run --project src/WineDb.Ingest -- score-verdicts --limit 20   # trial: read all 20 vs rubric
dotnet run --project src/WineDb.Ingest -- score-verdicts              # ~$0.45, batch
dotnet run --project src/WineDb.Ingest -- refresh --dry-run           # M5: the whole chain, priced
dotnet run --project src/WineDb.Ingest -- refresh                     # only what is new
dotnet test                                             # 203 tests, no DB or network needed
cd web && npm run build && cd .. && dotnet run --project src/WineDb.Api
```

The API key lives in user secrets (`Anthropic:ApiKey`), already set; `ANTHROPIC_API_KEY` works as a
fallback. Never paste the key into a chat session — run `user-secrets` yourself in a terminal.

Handy queries while working:

```bash
# extraction progress
docker exec wine-db-mssql /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P 'WineDb!Local1' -C \
  -d WineDb -W -s'|' -Q "SET NOCOUNT ON; SELECT ExtractionState, COUNT(*) FROM Videos GROUP BY ExtractionState"

# export a fixture verbatim (-y 0 stops sqlcmd wrapping; it is mutually exclusive with -h)
docker exec wine-db-mssql /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P 'WineDb!Local1' -C \
  -d WineDb -y 0 -Q "SET NOCOUNT ON; SELECT Description FROM Videos WHERE Id='7DNwPf5gvtw'"
```

Then open the app, filter to Pinot Noir under $60, and click through to the tasting moment. Logs and per-video token/cost land in Seq at http://localhost:5341.

## Risks

- **yt-dlp breakage** — YouTube changes break extractors regularly. Mitigated by storing raw description/VTT in the DB, so extraction never needs to re-fetch.
- **Older videos have no timestamps** — those wines get identity but no tasting notes. Acceptable; `TastingNotes` is nullable and the UI shows what it has.
- **Auto-caption quality** — mangled wine names in transcripts. Mitigated by taking identity from the description and only asking the transcript for *notes*, where phonetic noise matters much less.
- **M6 scores are a summary of a summary** — the verdict is already the model's paraphrase of what
  was said, so a score compounds two interpretations. It is good enough for "show me 30 wines worth
  buying" and is not a rating. Mitigated by keeping the verdict text next to the number in the UI, so
  a score you disagree with is one glance from its evidence, and by anchoring the rubric on real
  verdicts rather than adjectives.
- **Rubric drift on a re-run** — re-scoring with a changed prompt gives numbers that aren't
  comparable to the old ones. There is only one consumer and re-running costs 30 cents, so the fix
  is to re-score everything rather than to version the rubric.
