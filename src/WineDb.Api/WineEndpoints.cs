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
            decimal? minPrice, decimal? maxPrice, bool? hasNotes, bool? inStock, int? minEnthusiasm,
            string? sort, int? page, int? pageSize,
            CancellationToken ct) =>
        {
            var filter = WineQuery.ParseFilter(
                search, colour, grape, country, region, minPrice, maxPrice, hasNotes, inStock, minEnthusiasm);
            var (p, size) = WineQuery.ClampPaging(page, pageSize);

            // ScopeToSort before the count, so "Most loved" reports the number of wines it can
            // actually rank rather than counting 136 unscored ones it will never show.
            var q = WineQuery.ScopeToSort(WineQuery.Apply(db.Wines.AsNoTracking(), filter), sort);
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
                    x.RetailPriceAud, x.RetailInStock, x.RetailVintage, x.RetailMatch, x.RetailCheckedAt,
                    x.Verdict, x.Enthusiasm, x.EnthusiasmFlags,
                    x.PurchaseUrl, x.OrdinalInVideo, x.StartSeconds, x.EndSeconds,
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
                Dto.ToRetailPrice(w.RetailPriceAud, w.RetailInStock, w.RetailVintage, w.RetailMatch, w.RetailCheckedAt),
                w.TastingNotes, Dto.ParseDescriptors(w.Descriptors), w.Verdict,
                Dto.ToEnthusiasm(w.Enthusiasm, w.EnthusiasmFlags), w.PurchaseUrl,
                w.OrdinalInVideo, w.StartSeconds, w.EndSeconds,
                w.VideoId, w.VideoTitle, w.PublishedAt,
                Dto.VideoUrl(w.VideoId), Dto.WatchUrl(w.VideoId, w.StartSeconds),
                alsoTastedIn));
        });

        // Drives the filter sidebar. Takes the same filter as /wines and answers "what's still
        // reachable from here", so the lists narrow each other — see FacetQuery. Five GROUP BYs over
        // narrow columns with no sort, so the grants stay small.
        api.MapGet("/facets", async (
            WineDbContext db,
            string? search, string? colour, string? grape, string? country, string? region,
            decimal? minPrice, decimal? maxPrice, bool? hasNotes, bool? inStock, int? minEnthusiasm,
            CancellationToken ct) =>
        {
            var f = WineQuery.ParseFilter(
                search, colour, grape, country, region, minPrice, maxPrice, hasNotes, inStock, minEnthusiasm);
            var wines = db.Wines.AsNoTracking();

            var colours = await FacetQuery.Colours(wines, f).ToListAsync(ct);
            var grapes = await FacetQuery.Grapes(wines, db.WineGrapes.AsNoTracking(), f).ToListAsync(ct);
            var countries = await FacetQuery.Countries(wines, f).ToListAsync(ct);
            var regions = await FacetQuery.Regions(wines, f).ToListAsync(ct);
            var scores = await FacetQuery.Enthusiasm(wines, f).ToListAsync(ct);

            // Unfiltered on purpose: these bound the price inputs, so they have to describe the whole
            // collection. Narrowing them as you type would drag the inputs around under the cursor.
            var priced = wines.Where(w => w.PriceAud != null);
            var hasPrices = await priced.AnyAsync(ct);

            return Results.Ok(new Facets(
                FacetQuery.Finish(
                    colours.Select(c => new FacetValue(c.Colour.ToString(), c.Count)).ToList(),
                    f.Colour?.ToString()),
                FacetQuery.Finish(grapes, f.Grape),
                FacetQuery.Finish(countries, f.Country),
                FacetQuery.Finish(regions, f),
                // Sorted by score, not by count: this is an ordinal scale, and a "Most loved" filter
                // that lists 4 before 5 because there are more 4s reads as broken.
                scores.OrderByDescending(s => s.Score)
                    .Select(s => new FacetValue(s.Score.ToString(), s.Count))
                    .ToList(),
                hasPrices ? await priced.MinAsync(w => w.PriceAud, ct) : null,
                hasPrices ? await priced.MaxAsync(w => w.PriceAud, ct) : null,
                // The whole collection, not the filtered count — the page carries that.
                await wines.CountAsync(ct),
                await wines.CountAsync(w => w.Enthusiasm != null, ct)));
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
