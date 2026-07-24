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

            var items = await WineQuery.Sort(q, sort)
                .Include(w => w.Video)
                .Skip((p - 1) * size)
                .Take(size)
                .ToListAsync(ct);

            return Results.Ok(new PagedResult<WineListItem>(
                items.Select(Dto.ToListItem).ToList(), p, size, total));
        });

        api.MapGet("/wines/{id:int}", async (WineDbContext db, int id, CancellationToken ct) =>
        {
            var w = await db.Wines.AsNoTracking()
                .Include(x => x.Video)
                .FirstOrDefaultAsync(x => x.Id == id, ct);
            if (w is null) return Results.NotFound();

            var alsoTastedIn = WineQuery.IsGroupableKey(w)
                ? await db.Wines.AsNoTracking()
                    .Where(x => x.NormalizedKey == w.NormalizedKey && x.Id != w.Id)
                    .Include(x => x.Video)
                    .OrderByDescending(x => x.Video!.PublishedAt)
                    .Select(x => new WineMention(x.Id, x.VideoId, x.Video!.Title, x.Video.PublishedAt, x.StartSeconds))
                    .ToListAsync(ct)
                : [];

            return Results.Ok(new WineDetail(
                w.Id, w.RawLabel, w.Producer, w.Grape, w.Region, w.Country, w.Vintage,
                w.Colour.ToString(), w.PriceAud, w.PriceConfidence.ToString(),
                w.TastingNotes, Dto.ParseDescriptors(w.Descriptors), w.Verdict, w.PurchaseUrl,
                w.OrdinalInVideo, w.StartSeconds, w.EndSeconds,
                w.VideoId, w.Video?.Title ?? "", w.Video?.PublishedAt,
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

            var grapes = await wines.Where(w => w.Grape != null).GroupBy(w => w.Grape!)
                .Select(g => new FacetValue(g.Key, g.Count())).ToListAsync(ct);

            var countries = await wines.Where(w => w.Country != null).GroupBy(w => w.Country!)
                .Select(g => new FacetValue(g.Key, g.Count())).ToListAsync(ct);

            var regions = await wines.Where(w => w.Region != null).GroupBy(w => w.Region!)
                .Select(g => new FacetValue(g.Key, g.Count())).ToListAsync(ct);

            var priced = wines.Where(w => w.PriceAud != null);
            var hasPrices = await priced.AnyAsync(ct);

            return Results.Ok(new Facets(
                colours.OrderByDescending(c => c.Count).Select(c => new FacetValue(c.Key.ToString(), c.Count)).ToList(),
                Rank(grapes), Rank(countries), Rank(regions),
                hasPrices ? await priced.MinAsync(w => w.PriceAud, ct) : null,
                hasPrices ? await priced.MaxAsync(w => w.PriceAud, ct) : null,
                await wines.CountAsync(ct)));

            static List<FacetValue> Rank(List<FacetValue> values) =>
                values.OrderByDescending(v => v.Count).ThenBy(v => v.Value, StringComparer.OrdinalIgnoreCase).ToList();
        });

        api.MapGet("/videos/{id}", async (WineDbContext db, string id, CancellationToken ct) =>
        {
            var v = await db.Videos.AsNoTracking()
                .Include(x => x.Wines)
                .FirstOrDefaultAsync(x => x.Id == id, ct);
            if (v is null) return Results.NotFound();

            var wines = v.Wines
                .OrderBy(w => w.OrdinalInVideo)
                .Select(w => Dto.ToListItem(w) with { VideoTitle = v.Title, PublishedAt = v.PublishedAt })
                .ToList();

            return Results.Ok(new VideoDetail(
                v.Id, v.Title, v.Description, v.PublishedAt, v.DurationSeconds, Dto.VideoUrl(v.Id), wines));
        });
    }
}
