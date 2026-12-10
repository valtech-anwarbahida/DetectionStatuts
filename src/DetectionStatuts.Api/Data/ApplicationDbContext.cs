using DetectionStatuts.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace DetectionStatuts.Api.Data;

public sealed class ApplicationDbContext : DbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options) { }

    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DetectedStamp> DetectedStamps => Set<DetectedStamp>();
    public DbSet<ExtractedDate> ExtractedDates => Set<ExtractedDate>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Document>(e =>
        {
            e.HasIndex(d => d.UploadDate);
            e.HasMany(d => d.DetectedStamps)
                .WithOne(s => s.Document)
                .HasForeignKey(s => s.DocumentId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasMany(d => d.ExtractedDates)
                .WithOne(r => r.Document)
                .HasForeignKey(r => r.DocumentId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DetectedStamp>(e =>
        {
            e.HasIndex(s => new { s.DocumentId, s.Confidence });
            // Restrict (et non Cascade) : SQL Server interdit les chemins cascade multiples
            // Document->Dates + Document->Stamp->Dates. La suppression d'un document
            // passe par la cascade Document->Dates ; le service supprime les dates avant les tampons.
            e.HasMany(s => s.ExtractedDates)
                .WithOne(r => r.Stamp)
                .HasForeignKey(r => r.StampId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ExtractedDate>(e =>
        {
            e.HasIndex(r => r.DocumentId);
            e.Property(r => r.ExtractedDateValue).HasColumnType("date");
        });
    }
}
