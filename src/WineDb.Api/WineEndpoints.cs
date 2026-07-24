using Microsoft.EntityFrameworkCore;
using WineDb.Core;

namespace WineDb.Api;

public static class WineEndpoints
{
    public static void MapWineEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/wines", async (
            WineDbContext db,
            string? search, string? colour, string? grape, string? country, string? region,
            decimal? minPrice, decimal? maxPrice, bool? hasNotes,
            string? sort, int? page, int? pageSize,
            CancellationToken ct) =>
        {
            var filter = WineQuery.ParseFilter(search, colour, grape, country, region, minPrice, maxPrice, hasNotes);
            var (p, size) = WineQuery.ClampPaging(page, pageSize);

            var q = WineQuery.Apply(db.Wines.AsNoTracking(), filter);
            var total = await q.CountAsync(ct);

            // Paginate on ids first, then fetch those rows by key.
            //
            // Selecting the row data and sorting it in one statement makes SQL Server carry every
            // wide nvarchar column through the sort, and it sizes the memory grant accordingly: 9 MB
            // requested against a 5 MB workspace, so the query sat in RESOURCE_SEMAPHORE for 25
            // seconds before running with a minimum grant. CPU for the same query was 29 ms.
            // Sorting ids alone needs a trivial grant; the second query is 50 primary-key lookups.
            var ids = await WineQuery.Sort(q, sort)
                .Select(w => w.Id)
                .Skip((p - 1) * size)
                .Take(size)
                .ToListAsync(ct);

            var rows = await Dto.ToRows(db.Wines.AsNoTracking().Where(w => ids.Contains(w.Id)))
                .ToListAsync(ct);

            // The second query has no ORDER BY, so the page order is restored from the id list.
            var byId = rows.ToDictionary(r => r.Id);
            var items = ids.Select(id => Dto.ToListItem(byId[id])).ToList();

            return Results.Ok(new PagedResult<WineListItem>(items, p, size, total));
        });

        api.MapGet("/wines/{id:int}", async (WineDbContext db, int id, CancellationToken ct) =>
        {
            // Projected, not Include'd — the wine's video carries the whole transcript otherwise.
            var w = await db.Wines.AsNoTracking()
                .Where(x => x.Id == id)
                .Select(x => new
                {
                    x.Id, x.RawLabel, x.Producer, x.Grape, x.Region, x.Country, x.Vintage,
                    x.Colour, x.PriceAud, x.PriceConfidence, x.TastingNotes, x.Descriptors,
                    x.Verdict, x.PurchaseUrl, x.OrdinalInVideo, x.StartSeconds, x.EndSeconds,
                    x.VideoId, x.NormalizedKey,
                    VideoTitle = x.Video!.Title,
                    x.Video.PublishedAt,
                    Grapes = x.Grapes.OrderBy(g => g.Ordinal).Select(g => g.Grape).ToList(),
                })
                .FirstOrDefaultAsync(ct);
            if (w is null) return Results.NotFound();

            var alsoTastedIn = WineQuery.IsGroupableKey(w.Vintage, w.Grape)
                ? await db.Wines.AsNoTracking()
                    .Where(x => x.NormalizedKey == w.NormalizedKey && x.Id != w.Id)
                    .OrderByDescending(x => x.Video!.PublishedAt)
                    .Select(x => new WineMention(x.Id, x.VideoId, x.Video!.Title, x.Video.PublishedAt, x.StartSeconds))
                    .ToListAsync(ct)
                : [];

            return Results.Ok(new WineDetail(
                w.Id, w.RawLabel, w.Producer, w.Grape, w.Grapes,
                w.Region, w.Country, w.Vintage,
                w.Colour.ToString(), w.PriceAud, w.PriceConfidence.ToString(),
                w.TastingNotes, Dto.ParseDescriptors(w.Descriptors), w.Verdict, w.PurchaseUrl,
                w.OrdinalInVideo, w.StartSeconds, w.EndSeconds,
                w.VideoId, w.VideoTitle, w.PublishedAt,
                Dto.VideoUrl(w.VideoId), Dto.WatchUrl(w.VideoId, w.StartSeconds),
                alsoTastedIn));
        });

        // Drives the filter sidebar. Small enough (a few hundred rows) to serve whole and let the
        // client filter, which keeps the UI responsive without a search-as-you-type endpoint.
        api.MapGet("/facets", async (WineDbContext db, CancellationToken ct) =>
        {
            var wines = db.Wines.AsNoTracking();

            // GROUP BY runs in SQL; the ordering is done in memory because EF cannot translate an
            // ORDER BY over the projected aggregate. These lists are a few hundred rows at most.
            var colours = await wines.GroupBy(w => w.Colour)
                .Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);

            // Canonical components, so a GSM counts towards Grenache, Shiraz and Mourvèdre alike.
            var grapes = await db.WineGrapes.AsNoTracking().GroupBy(g => g.Grape)
                .Select(g => new FacetValue(g.Key, g.Count())).ToListAsync(ct);

            var countries = await wines.Where(w => w.Country != null).GroupBy(w => w.Country!)
                .Select(g => new FacetValue(g.Key, g.Count())).ToListAsync(ct);

            // A region name is only ambiguous across countries in principle; grouping by both keeps
            // the sidebar honest if it ever happens, and lets it filter regions by country.
            var regions = await wines.Where(w => w.Region != null)
                .GroupBy(w => new { Region = w.Region!, w.Country })
                .Select(g => new RegionFacet(g.Key.Region, g.Count(), g.Key.Country)).ToListAsync(ct);

            var priced = wines.Where(w => w.PriceAud != null);
            var hasPrices = await priced.AnyAsync(ct);

            return Results.Ok(new Facets(
                colours.OrderByDescending(c => c.Count).Select(c => new FacetValue(c.Key.ToString(), c.Count)).ToList(),
                Rank(grapes, v => v.Count, v => v.Value),
                Rank(countries, v => v.Count, v => v.Value),
                Rank(regions, v => v.Count, v => v.Value),
                hasPrices ? await priced.MinAsync(w => w.PriceAud, ct) : null,
                hasPrices ? await priced.MaxAsync(w => w.PriceAud, ct) : null,
                await wines.CountAsync(ct)));

            static List<T> Rank<T>(List<T> values, Func<T, int> count, Func<T, string> label) =>
                values.OrderByDescending(count).ThenBy(label, StringComparer.OrdinalIgnoreCase).ToList();
        });

        api.MapGet("/videos/{id}", async (WineDbContext db, string id, CancellationToken ct) =>
        {
            // Description is part of this response; TranscriptVtt never is, so it stays unselected.
            var v = await db.Videos.AsNoTracking()
                .Where(x => x.Id == id)
                .Select(x => new { x.Id, x.Title, x.Description, x.PublishedAt, x.DurationSeconds })
                .FirstOrDefaultAsync(ct);
            if (v is null) return Results.NotFound();

            var wines = await Dto.ToRows(db.Wines.AsNoTracking()
                    .Where(w => w.VideoId == id)
                    .OrderBy(w => w.OrdinalInVideo))
                .ToListAsync(ct);

            return Results.Ok(new VideoDetail(
                v.Id, v.Title, v.Description, v.PublishedAt, v.DurationSeconds, Dto.VideoUrl(v.Id),
                wines.Select(Dto.ToListItem).ToList()));
        });
    }
}
