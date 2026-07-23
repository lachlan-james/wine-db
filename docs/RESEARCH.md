# Channel Research — Bottle Shock

Findings from probing the real channel on 2026-07-23. **Read this before writing any parser** — it will save you re-probing YouTube, and several of these details are not guessable.

## Channel identity

- Handle `@bottleshock` **does not exist** (404s). Don't use it.
- Correct channel ID: **`UCr50MoMwqZzE9BUXpJvzK5A`** (display name "Bottle Shock")
- List URL: `https://www.youtube.com/channel/UCr50MoMwqZzE9BUXpJvzK5A/videos`
- **437 videos** as of 2026-07-23. Mixed content: blind tastings, educational explainers, travel vlogs, shorts.
- Beware: a search for "bottle shock" also returns `BottleShockMovie` and trailers for the 2008 film. Match on the channel ID, never the name.

Command that works:

```bash
yt-dlp --flat-playlist --print "%(id)s|%(duration)s|%(title)s" \
  "https://www.youtube.com/channel/UCr50MoMwqZzE9BUXpJvzK5A/videos"
```

### Titles are A/B tested — a no-op re-sync still shows changes

Confirmed 2026-07-23: listing the channel twice, 3 seconds apart, returned **different titles for 5
of the 437 videos**. YouTube serves title experiments, so `%(title)s` is not stable.

```
7DNwPf5gvtw  "Central Otago Blind Tasting: Whites vs Reds at Every Price Point"
7DNwPf5gvtw  "Six Wines, One Region, Zero Labels – What Do You Actually Taste?"
```

Not a bug in the sync — don't chase it. `sync-videos` reporting a handful of "changed" videos on a
re-run is expected. Never key anything on the title; the video id is the only stable identifier.

## The core insight: descriptions are semi-structured

Video descriptions contain the wine lineup **and** a timestamp index. This is why the pipeline reads descriptions for wine *identity* and only uses the transcript for tasting *notes*.

Real example (`7DNwPf5gvtw`, "Central Otago Blind Tasting"), boilerplate elided:

```
Six bottles from Central Otago, all sitting between $52 and $95, all poured blind.
...
BUY THE WINES:
Wine #1 - https://www.differentdrop.com/products/2024-prophets-rock-pinot-gris
Wine #2 - https://www.differentdrop.com/products/2023-rippon-gewurztraminer
Wine #3 - https://www.differentdrop.com/products/2024-felton-road-bannockburn-chardonnay
Wine #4 - https://www.differentdrop.com/products/2022-burn-cottage-vineyard-pinot-noir
Wine #5 - https://www.differentdrop.com/products/2023-mt-difficulty-bannockburn-pinot-noir
Wine #6 - https://www.differentdrop.com/products/2022-la-ferme-de-sato-sous-bois-cabernet-franc
...
TIMESTAMPS
00:00 - Introduction!
00:47 - 2024 Prophet's Rock Pinot Gris
02:55 - 2023 Rippon Gewurztraminer
04:15 - 2024 Felton Road Bannockburn Chardonnay
05:49 - 2022 Burn Cottage Vineyard Pinot Noir
07:23 - 2023 Mt Difficulty Bannockburn Pinot Noir
08:43 - 2022 La Ferme de Sato Sous Bois Cabernet Franc
10:42 - Group Chat!
19:53 - Wine Of The Week!
```

Note the product-URL slugs (`2024-prophets-rock-pinot-gris`) independently encode vintage + producer + grape — a useful cross-check against the timestamp label.

Prices sometimes appear in the prose blurb ("all sitting between $52 and $95") and are often said aloud in the transcript. There is no explicit per-wine price field anywhere in the description.

## Format is NOT consistent — this is why extraction is LLM-based

Sampled 16 videos spread across the catalogue; **8 had a structured lineup, 8 had none**. Among those that do, the section headers vary:

| Variant | Wines header | Timestamps header | Example video |
|---|---|---|---|
| Current | `BUY THE WINES:` | `TIMESTAMPS` | `7DNwPf5gvtw` |
| Older | `Links to Wine:` | `Timestamps:` | `e5TwXrvacjs` |
| Oldest | *(bare `Name - bit.ly/xxx` lines)* | *(none)* | `M-Uf6ROLusg` |
| No wines | — | — | `4FkNTjzFuhQ` (a short) |

The oldest format lists wines with **no timestamps at all** — those videos yield wine identity but cannot yield per-wine tasting notes. `TastingNotes` must be nullable.

Older-format example (`M-Uf6ROLusg`) — no vintages, no timestamps:

```
Unico Zelo Esoterico - http://bit.ly/2YUDRFH
Brash Higgins ZBO - http://bit.ly/2ZVCxE8
Jauma Why Try So Hard? - http://bit.ly/2MUJoK0
```

### Suggested test fixtures

Save the description + VTT for these four, they cover every shape found:

| Video ID | Shape |
|---|---|
| `7DNwPf5gvtw` | Current format, 6 wines, full timestamps |
| `e5TwXrvacjs` | Older format, 3 wines, `Timestamps:` variant |
| `M-Uf6ROLusg` | Oldest format, 6 wines, **no timestamps** |
| `4FkNTjzFuhQ` | Short, no wine lineup at all |

## Description boilerplate to strip before sending to the model

Every description carries a large affiliate/social block. Stripping it deterministically in C# cuts input tokens by roughly 40%. Lines/blocks to drop:

- `geni.us` links (glassware affiliate list, ~6 lines under `WHAT WINE GLASSES DO WE USE?`)
- `ko-fi.com`, `buymeacoffee.com`, `discord.gg`, `instagram.com`, `differentdrop.com/collections`
- `Hit That Subscribe & Thumbs Up Button!`
- The mailing address block (`Want To Send In Some Wine For Review?` / `WANNA SEND US STUFF?`)
- The trailing hashtag wall (`#wine #barolo #burgundy ...` — 30+ tags, appended inline to the last line on older videos, so strip by regex not by line)

Do **not** strip the `BUY THE WINES:` / `Links to Wine:` product URLs — those carry vintage/producer/grape.

## Transcripts

Auto-captions exist for all sampled videos. Manual subs are not present; `--write-auto-sub` is required.

```bash
yt-dlp --skip-download --write-auto-sub --sub-lang en --sub-format vtt \
  -o "%(id)s.%(ext)s" "https://www.youtube.com/watch?v=VIDEO_ID"
```

### One invocation gets metadata and captions together

What `fetch-details` actually runs. Two details worth knowing:

- The **field-selection print template** `%(.{...})j` emits the whole set as a single JSON line.
  Verified working on 2026.03.17. Much cheaper than `--dump-json`, which drags in the entire
  formats array (~200 KB of JSON per video) for five fields.
- `--dump-json` implies `--simulate`, which *silently suppresses subtitle writing*. If you use it
  instead of `--print`, you must add `--no-simulate` or you get metadata and no VTT.

```bash
yt-dlp --skip-download --no-simulate --write-auto-sub --sub-lang "en.*" --sub-format vtt \
  --print "%(.{id,title,duration,upload_date,description})j" \
  -o "%(id)s.%(ext)s" -P "$SCRATCH" "https://www.youtube.com/watch?v=VIDEO_ID"
```

### `--sub-langs` is a regex — never pass a pattern

**This one bites hard.** `--sub-langs "en.*"` looks like a reasonable way to catch `en-orig` as well
as `en`. It is not: yt-dlp matches it as a regex against every track, and a Bottle Shock video
carries **16 English tracks**:

```
en            English
en-orig       English (Original)
en-en         English from English
en-en-AU      English from English (Australia)
en-en-CA / en-en-IN / en-en-IE / en-en-GB / en-en-US ...
```

Everything after `en-orig` is an auto-translation of English into English. `en.*` downloads all 16 —
16 × ~200 KB of near-identical captions per video. Doing that across the catalogue got us
**HTTP 429 rate-limited at video 200 of 433**, at which point every subsequent video fails too.

Pass an exact track name: `--sub-langs en`. The few videos that publish only `en-orig` are handled
by a second invocation for that video alone — asking for `"en,en-orig"` up front is worse, because
`en-orig` 404s on some videos (e.g. `dyIoeVpgkk8`) and would fail a video whose `en` track was fine.

`fetch-details` also passes `--retries 3 --retry-sleep exp=2:60`, and pauses 2 minutes when an error
mentions 429 — once YouTube throttles you, continuing at speed just burns the work set.

`upload_date` comes back as `YYYYMMDD` with no time component, so `PublishedAt` is date-precision only.

### VTT quirk — every line appears twice

yt-dlp auto-caption VTT emits a rolling two-line window: each cue repeats the previous line as plain text, then the new line with inline per-word timing markup. Raw output:

```
WEBVTT
Kind: captions
Language: en

00:00:00.160 --> 00:00:02.550 align:start position:0%
 
Look,<00:00:00.640><c> blind</c><00:00:00.960><c> tasting</c><00:00:01.360><c> wine</c><00:00:01.760><c> is,</c><00:00:02.159><c> let's</c><00:00:02.399><c> be</c>

00:00:02.550 --> 00:00:02.560 align:start position:0%
Look, blind tasting wine is, let's be
```

The parser must: strip `<timestamp>` and `<c>` markup, drop the `align:`/`position:` cue settings, and **de-duplicate consecutive repeated lines**.

**Measured on `7DNwPf5gvtw`:** stripping markup but keeping every line gives 10,723 chars; de-duplicating gives 3,587 — a **66.5% saving**, better than the "roughly doubles" estimate above, because the naive read also picks up the 10 ms filler cues. That saving comes straight off pass 2, the expensive pass.

The rule that makes de-duplication easy: within a cue, the *new* line is the one carrying inline word timings, and any plain line is carry-over from the previous cue. Tracking the last emitted line and skipping anything identical handles it without needing to detect markup at all.

A 20-minute video is ~1,220 cues / ~7,900 words after cleaning (≈11k tokens) — hence slicing by timestamp rather than sending the whole thing.

### Caption quality is poor on wine terms

Real transcribed text from `7DNwPf5gvtw`:

> "Sort of **rezlingesque gvertzy** uh kind of vibe" (Riesling-esque, Gewürztraminer)
> "beautiful **sulurous** nose" (sulfurous)
> "almost like a sour **sobie**" (sorbet?)

This is the reason wine *identity* is taken from the description, never the transcript. The transcript is only asked for tasting descriptors, where phonetic noise matters much less.

## Anthropic API findings (from both backfills, 2026-07-23)

Learned by hitting them, not by reading docs.

- **`custom_id` must match `^[a-zA-Z0-9_-]{1,64}$`.** A colon is invalid, and one bad id rejects the
  *entire* batch with a 400 at submission. Nothing is charged for a rejected batch.
- **`ProcessingStatus.ToString()` returns the raw JSON value, quotes included** — `"in_progress"`,
  not `in_progress`. A naive comparison to `ended` never matches and the poller runs forever against
  results already paid for. `WineExtractor.NormalizeStatus` handles it.
- **The C# SDK's batch types are not the message types.** `Anthropic.Models.Messages.Batches.Request`
  wraps `...Batches.Params`, which is a separate type from `MessageCreateParams` with the same
  shape — the request has to be built twice. The results method is `ResultsStreaming`, not `Results`.
- **Structured outputs need every property listed in `required`** and `additionalProperties: false`
  on every object, or the API rejects the schema. Optional fields are expressed as
  `type: ["string", "null"]`, which is better anyway — a missing answer comes back as an explicit
  null rather than an absent key.
- **`Effort = low` is sufficient for extraction from semi-structured text.** All four fixtures came
  back perfect. Omitting `thinking` entirely means no thinking on Opus 4.8, which is what you want
  here.
- **`maxItems` on an array is rejected by structured outputs**: `"output_config.format.schema: For
  'array' type, property 'maxItems' is not supported"`. It is a 400 at request time, so in the batch
  path it rejects the whole submission the way a bad `custom_id` does. Put the cap in the property
  description and enforce it in C#. `additionalProperties`, `enum` and `type: ["string","null"]` are
  all fine — it is specifically the array size keywords.
- **`--dry-run` does not validate the output schema.** It only calls `count_tokens`, which never
  sees `output_config`. A schema error is invisible until a request is actually sent, which is why a
  5-item trial run before a batch is worth its few cents.
- **Batch turnaround was ~9 minutes for 433 requests** and ~3 minutes for 1,264, far inside the 24h
  ceiling. Results stream back fast enough that applying them is the slower half.
- **Running out of credit mid-batch fails individual requests**, it does not fail the batch. Those
  came back as errored results with "credit balance is too low" and were marked `Failed`, staying in
  the work set for a re-run.

## Local environment (as of 2026-07-23)

| Thing | State |
|---|---|
| `dotnet` | 10.0.107 |
| `node` | v22.21.1 |
| `docker` | 29.4.0 |
| `yt-dlp` | 2026.03.17 — **4 months stale**, warns on every run. `pip install -U yt-dlp` before backfill |
| `ANTHROPIC_API_KEY` | **not set** |
| `ant` CLI | **not installed** |
| Port 1433 | **now taken by our own `wine-db-mssql` container** (`docker compose up -d`) |
| `mcr.microsoft.com/mssql/server:2022-latest` | amd64 only — runs emulated on this arm64 Mac. Works; warns on every `docker compose up`. Takes ~15s to go healthy. |
| Port 64499 | taken by an unrelated MSSQL 2022 container (`focused_archimedes`) — leave alone |
| Seq | already running on `:5341` — free log sink, no setup needed |

`yt-dlp` also warns `no impersonate target is available` on subtitle downloads. Harmless in testing, but if fetches start failing, see https://github.com/yt-dlp/yt-dlp#impersonation
