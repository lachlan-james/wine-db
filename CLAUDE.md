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
