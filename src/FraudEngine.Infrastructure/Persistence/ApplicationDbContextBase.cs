using FraudEngine.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace FraudEngine.Infrastructure.Persistence;

/// <summary>
/// Shared entity model for both the read/write and read-only contexts: one Postgres
/// role/connection string for writes, a least-privilege read-only role/connection string for
/// queries, both pointed at the same schema.
/// </summary>
public abstract class ApplicationDbContextBase(DbContextOptions options) : DbContext(options)
{
    public DbSet<TransactionSnapshotEntity> TransactionSnapshots => Set<TransactionSnapshotEntity>();
    public DbSet<FraudCaseEntity> FraudCases => Set<FraudCaseEntity>();
    public DbSet<FraudCaseTriggeredRuleEntity> FraudCaseTriggeredRules => Set<FraudCaseTriggeredRuleEntity>();
    public DbSet<OutboxMessageEntity> OutboxMessages => Set<OutboxMessageEntity>();
    public DbSet<RuleSettingsVersionEntity> RuleSettingsVersions => Set<RuleSettingsVersionEntity>();
    public DbSet<BlacklistEntryEntity> MerchantBlacklist => Set<BlacklistEntryEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("fraud_rule_engine");

        modelBuilder.Entity<TransactionSnapshotEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.AccountId, e.OccurredAt });
            entity.HasIndex(e => e.TransactionId).IsUnique();
            entity.Property(e => e.Amount).HasPrecision(18, 2);
        });

        modelBuilder.Entity<FraudCaseEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            // One case per transaction, enforced by the database itself as a backstop to the
            // application-level idempotency check (defence in depth against a race or a bug).
            entity.HasIndex(e => e.TransactionId).IsUnique();
            entity.HasIndex(e => new { e.AccountId, e.EvaluatedAt });
            entity.HasIndex(e => e.CustomerId);
            entity.HasIndex(e => e.Severity);
            entity.Property(e => e.Amount).HasPrecision(18, 2);
            entity.HasMany(e => e.TriggeredRules)
                .WithOne(r => r.FraudCase)
                .HasForeignKey(r => r.FraudCaseId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FraudCaseTriggeredRuleEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.RuleCode);
        });

        modelBuilder.Entity<OutboxMessageEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            // Partial index: the relay only ever scans UNPROCESSED rows, so the index stays tiny
            // however many millions of already-published rows the table accumulates.
            entity.HasIndex(e => e.CreatedAt)
                .HasDatabaseName("ix_outbox_messages_pending")
                .HasFilter("processed_at IS NULL");
        });

        modelBuilder.Entity<RuleSettingsVersionEntity>(entity =>
        {
            entity.HasKey(e => e.Version);
            entity.Property(e => e.Version).ValueGeneratedNever();
            entity.Property(e => e.Settings).HasColumnType("jsonb");
            entity.Property(e => e.Reason).HasMaxLength(500);
            entity.Property(e => e.CreatedBy).HasMaxLength(200);
        });

        modelBuilder.Entity<BlacklistEntryEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Value).HasMaxLength(200);
            entity.Property(e => e.Reason).HasMaxLength(500);
            entity.Property(e => e.AddedBy).HasMaxLength(200);
            entity.Property(e => e.RemovedBy).HasMaxLength(200);
            // Only active entries must be unique, so a removed merchant can be added again later.
            entity.HasIndex(e => new { e.Kind, e.Value })
                .IsUnique()
                .HasDatabaseName("ix_merchant_blacklist_active")
                .HasFilter("removed_at IS NULL");
        });
    }
}
