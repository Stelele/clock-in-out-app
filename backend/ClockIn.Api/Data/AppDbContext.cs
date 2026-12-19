using ClockIn.Api.EventStore;
using Microsoft.EntityFrameworkCore;

namespace ClockIn.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<StoredEvent> Events => Set<StoredEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var events = modelBuilder.Entity<StoredEvent>();

        events.ToTable("events");
        events.HasKey(e => e.Id);
        events.Property(e => e.Id)
            .HasColumnName("id")
            .HasColumnType("TEXT")
            .HasConversion(v => v.ToString(), v => Guid.Parse(v));
        events.HasIndex(e => e.Id).IsUnique();
        events.Property(e => e.StreamId).HasColumnName("stream_id").HasColumnType("TEXT").IsRequired();
        events.Property(e => e.Version).HasColumnName("version").HasColumnType("INTEGER").IsRequired();
        events.Property(e => e.Type).HasColumnName("type").HasColumnType("TEXT").IsRequired();
        events.Property(e => e.Payload).HasColumnName("payload").HasColumnType("TEXT").IsRequired();
        events.Property(e => e.Metadata).HasColumnName("metadata").HasColumnType("TEXT").IsRequired();
        events.Property(e => e.ReceivedAt).HasColumnName("received_at").HasColumnType("TEXT").IsRequired();

        events.HasIndex(e => new { e.StreamId, e.Version }).IsUnique();
    }
}
