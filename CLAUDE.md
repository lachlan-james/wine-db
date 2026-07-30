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
- **The whole plan is delivered — M1 to M6.** 1,389 wines, 1,250 with tasting notes, 1,253 scored
  for enthusiasm, 36 with a price actually said aloud. ~$13.45 spent in total. No further LLM spend
  is needed. Note-to-wine slice alignment is verified correct.
- **`refresh` is the weekly command** — sync-videos, fetch-details, both extract passes,
  normalize-grapes, normalize-text, score-verdicts, sync-retail, in one process. It **refuses a
  backfill-sized work set** (>25 videos or >150 wines) without `--force`, so the verb stays honest;
  `./scripts/import-wines.sh` is the path that prices each paid step and asks first.
- **M4 is done too — the API and UI exist.** `./scripts/run-local.sh` starts the database, builds
  the SPA and serves everything on :5180; `--dev` gives Vite HMR on :5173 instead.
  `./scripts/import-wines.sh` runs the whole ingest chain and is **dry-run unless you pass
  `--apply`**. `npm run build` writes into `src/WineDb.Api/wwwroot/`, which is **gitignored** —
  don't commit it, and don't be surprised when a fresh clone has no SPA.
- **Pass 3 (`score-verdicts`) runs on Haiku 4.5 and must NOT send `effort`.** The parameter is
  unsupported there and would 400 all 1,253 batch requests at submission — the same failure shape as
  the `maxItems` keyword in M3. For the same reason the 0-5 range is an `enum` in the schema, never
  `minimum`/`maximum`: structured outputs reject numerical constraints. `ScoringSettings` is its own
  record so tuning this pass can't move the two that have already been paid for.
- **`Enthusiasm` is nullable and `EnthusiasmFlags` is not.** Null means never scored (136 wines have
  no verdict at all), which is not "unremarkable" — so **an enthusiasm sort excludes unscored wines
  rather than ordering them last**, and `minEnthusiasm` tests the null explicitly in both directions.
  `ScoredAt` is stamped even on a 0, which is what stops a re-run paying for it again.
- **One trial run of a new pass is not enough.** Scoring took four `--limit 20` runs: fixing the
  score band made the flags fire on silence, and fixing the flags collapsed the top of the scale.
  Each fix moved something adjacent, and only re-reading all 20 outputs each time caught it.
- **`normalize-text` parses the descriptor JSON; it does not decode the raw column.** All three
  descriptor rows matching `\u` are *correctly* escaped by `JsonSerializer` (`\u0027` = apostrophe,
  `\u00E9` = é). Decoding the column text would corrupt three working rows to repair none. The real
  corruption was 35 verdicts and 1 note — 36 rows, not the 39 the plan forecast.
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
- **`/api/facets` takes the same filter as `/api/wines`** and counts each dimension with *its own*
  filter dropped, so the lists narrow each other. Country drops region too, or a region selection
  pins the country list to one entry with no way back. A selected value the other filters make
  unreachable is pinned at count 0 rather than dropped — an option vanishing from a `<select>` that
  still has it selected looks like the control reset itself.
- **The "Price" column is the *shop's* price, not the one said on the video.** Ours exists for 62
  wines (36 said aloud); Different Drop's for 580. `sort=price` and `minPrice`/`maxPrice` act on
  `Wine.RetailPriceAud`; `Wine.PriceAud` is detail-panel only. Don't mix them in one range — they
  mean different things.
- **`sync-retail` refreshes prices and stock in ~13 HTTP requests, free.** Different Drop is Shopify,
  and `/products.json?limit=250&page=N` is public and not robots-disallowed, so the whole 3,084-product
  catalogue comes down at once — **there is never a need to fetch products one by one.** The shop's WAF
  403s any User-Agent it doesn't recognise, including a polite one naming this tool; plain
  `Mozilla/5.0` works. `RetailListings` is a wholesale-replaced cache of their data — only
  `sync-retail` writes it, and a delisted product must disappear rather than linger at a stale price.
- **Two thirds of the purchase links captured at ingest are dead.** Shopify handles are
  vintage-specific (`2024-felton-road-bannockburn-chardonnay`), so the URL dies when that year sells
  through: 244 of 742 still resolve exactly. Stripping the leading vintage recovers 336 more, and
  those are *better* stock (185 of 271 in stock vs 47 of 201) because still being listed under a newer
  year is the signal the wine is actively carried. Those rows are flagged `DifferentVintage` and the
  UI must say so — the price is real but it is not a price for the bottle in the video.
- **`RetailInStock` is three-valued and the filter respects it.** 295 in stock, 285 sold out, **809
  null** — a wine we never resolved to a listing is "we don't know", not "sold out", so `inStock=false`
  matches only the 285 we can actually vouch for. Don't rewrite either branch as a negation of the other.
- **The retailer host check is not optional.** Several other shops the channel links to are Shopify
  too, so `sometimesalways.com.au/products/…` parses to a valid-looking handle; without matching the
  host first, 162 wines get reported as "Different Drop dropped it" when it never stocked them.
- **Retail price/stock are denormalised onto `Wine`** (`RetailPriceAud`, `RetailInStock`,
  `RetailVintage`, `RetailMatch`, `RetailCheckedAt`) on purpose. The list sorts and filters on price,
  and putting it behind a join to `RetailListings` would drag that table into the *sorted* query and
  inflate its memory grant — the one thing this schema is careful about.
