using Microsoft.EntityFrameworkCore;
using WineDb.Core.Entities;

namespace WineDb.Core;

public class WineDbContext(DbContextOptions<WineDbContext> options) : DbContext(options)
{
    public DbSet<Video> Videos => Set<Video>();
    public DbSet<Wine> Wines => Set<Wine>();
    public DbSet<WineGrape> WineGrapes => Set<WineGrape>();
    public DbSet<BatchJob> BatchJobs => Set<BatchJob>();
    public DbSet<RetailListing> RetailListings => Set<RetailListing>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Video>(e =>
        {
            e.HasKey(v => v.Id);
            e.Property(v => v.Id).HasMaxLength(20);
            e.Property(v => v.Title).HasMaxLength(500);
            e.Property(v => v.DescriptionHash).HasMaxLength(64);
            e.Property(v => v.ExtractionModel).HasMaxLength(100);
            e.Property(v => v.ExtractionState).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(v => v.ExtractionState);
            e.HasIndex(v => v.DetailsFetchedAt);
        });

        b.Entity<Wine>(e =>
        {
            e.HasKey(w => w.Id);
            e.Property(w => w.VideoId).HasMaxLength(20);
            e.Property(w => w.RawLabel).HasMaxLength(500);
            e.Property(w => w.NormalizedKey).HasMaxLength(400);
            e.Property(w => w.Producer).HasMaxLength(200);
            e.Property(w => w.Grape).HasMaxLength(200);
            e.Property(w => w.Region).HasMaxLength(200);
            e.Property(w => w.Country).HasMaxLength(100);
            e.Property(w => w.Verdict).HasMaxLength(500);
            e.Property(w => w.PurchaseUrl).HasMaxLength(1000);
            e.Property(w => w.PriceAud).HasPrecision(10, 2);
            e.Property(w => w.Colour).HasConversion<string>().HasMaxLength(20);
            e.Property(w => w.PriceConfidence).HasConversion<string>().HasMaxLength(20);
            e.Property(w => w.RetailHandle).HasMaxLength(250);
            e.Property(w => w.RetailPriceAud).HasPrecision(10, 2);
            e.Property(w => w.RetailMatch).HasConversion<string>().HasMaxLength(20);

            // The list's default price sort and the "in stock" reads both hit these.
            e.HasIndex(w => w.RetailPriceAud);
            e.HasIndex(w => w.RetailInStock);

            // "Most loved" sorts and filters on this; it is a narrow scalar for the same reason the
            // retail price is one.
            e.HasIndex(w => w.Enthusiasm);

            e.HasOne(w => w.Video)
                .WithMany(v => v.Wines)
                .HasForeignKey(w => w.VideoId)
                .OnDelete(DeleteBehavior.Cascade);

            // extract-wines is re-runnable: a video's lineup is keyed by ordinal, so a re-extract
            // updates rows in place rather than duplicating them.
            e.HasIndex(w => new { w.VideoId, w.OrdinalInVideo }).IsUnique();
            e.HasIndex(w => w.NormalizedKey);
            e.HasIndex(w => w.Grape);
            e.HasIndex(w => w.Country);
        });

        b.Entity<WineGrape>(e =>
        {
            e.HasKey(g => new { g.WineId, g.Ordinal });
            e.Property(g => g.Grape).HasMaxLength(100);

            e.HasOne(g => g.Wine)
                .WithMany(w => w.Grapes)
                .HasForeignKey(g => g.WineId)
                .OnDelete(DeleteBehavior.Cascade);

            // Drives both the facet counts and the grape filter.
            e.HasIndex(g => g.Grape);
        });

        b.Entity<RetailListing>(e =>
        {
            e.HasKey(l => l.Handle);
            e.Property(l => l.Handle).HasMaxLength(250);
            e.Property(l => l.Title).HasMaxLength(500);
            e.Property(l => l.Vendor).HasMaxLength(200);
            e.Property(l => l.ProductType).HasMaxLength(50);
            e.Property(l => l.PriceAud).HasPrecision(10, 2);

            // Resolution walks the catalogue by vintage-stripped handle; ProductType filters packs out.
            e.HasIndex(l => l.ProductType);
        });

        b.Entity<BatchJob>(e =>
        {
            e.HasKey(j => j.Id);
            e.Property(j => j.AnthropicBatchId).HasMaxLength(100);
            e.Property(j => j.Phase).HasConversion<string>().HasMaxLength(20);
            e.Property(j => j.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(j => j.AnthropicBatchId).IsUnique();
        });
    }
}
