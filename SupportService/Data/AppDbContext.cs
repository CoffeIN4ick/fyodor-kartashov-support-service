using Microsoft.EntityFrameworkCore;
using SupportService.Models;

namespace SupportService.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<Comment> Comments => Set<Comment>();

    public DbSet<SummaryOutboxMessage> SummaryOutbox =>
       Set<SummaryOutboxMessage>();

    public DbSet<SummarySnapshot> SummarySnapshots =>
       Set<SummarySnapshot>();

    public DbSet<SummaryProcessedEvent> SummaryProcessedEvents =>
       Set<SummaryProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("fyodor_kartashov");
    modelBuilder.Entity<SummarySnapshot>(entity =>
    {
            entity.ToTable("summary_snapshot");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Id)
            .ValueGeneratedNever();

            entity.Property(x => x.Json)
            .HasColumnType("text")
            .IsRequired();

            entity.Property(x => x.UpdatedAtUtc)
            .IsRequired();

            entity.Property(x => x.Version)
            .IsRequired();
    });

    modelBuilder.Entity<SummaryProcessedEvent>(entity =>
    {
            entity.ToTable("summary_processed_events");

            entity.HasKey(x => x.EventId);

            entity.Property(x => x.EventType)
            .HasMaxLength(100)
            .IsRequired();

            entity.Property(x => x.ProcessedAtUtc)
            .IsRequired();
    });

    modelBuilder.Entity<SummaryOutboxMessage>(entity =>
    {
            entity.ToTable("summary_outbox");

            entity.HasKey(x => x.EventId);

            entity.Property(x => x.EventType)
            .HasMaxLength(100)
            .IsRequired();

            entity.Property(x => x.OccurredAtUtc)
            .IsRequired();

            entity.HasIndex(x => new
            {
            x.PublishedAtUtc,
            x.OccurredAtUtc
            });
    });

        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("users");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Username)
                .HasMaxLength(100)
                .IsRequired();

            entity.Property(x => x.PasswordHash)
                .HasMaxLength(255)
                .IsRequired();

            entity.Property(x => x.FullName)
                .HasMaxLength(200)
                .IsRequired();
        });

        modelBuilder.Entity<Category>(entity =>
        {
            entity.ToTable("categories");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Name)
                .HasMaxLength(100)
                .IsRequired();

            entity.Property(x => x.ReactionTimeMinutes)
                .IsRequired();
        });

        modelBuilder.Entity<Ticket>(entity =>
        {
            entity.ToTable("tickets");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Title)
                .HasMaxLength(200)
                .IsRequired();

            entity.Property(x => x.Description)
                .IsRequired();

            entity.Property(x => x.Status)
                .HasMaxLength(30)
                .IsRequired();

            entity.Property(x => x.CreatedAt)
                .IsRequired();

            entity.HasOne(x => x.User)
                .WithMany(x => x.Tickets)
                .HasForeignKey(x => x.UserId);

            entity.HasOne(x => x.Category)
                .WithMany(x => x.Tickets)
                .HasForeignKey(x => x.CategoryId);
        });

        modelBuilder.Entity<Comment>(entity =>
        {
            entity.ToTable("comments");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Text)
                .IsRequired();

            entity.Property(x => x.CreatedAt)
                .IsRequired();

            entity.HasOne(x => x.Ticket)
                .WithMany(x => x.Comments)
                .HasForeignKey(x => x.TicketId);

            entity.HasOne(x => x.User)
                .WithMany(x => x.Comments)
                .HasForeignKey(x => x.UserId);
        });
    }
}