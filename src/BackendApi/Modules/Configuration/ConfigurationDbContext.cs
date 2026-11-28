using OrgPilot.Foundation.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OrgPilot.BackendApi.Modules.Configuration;

public sealed class ConfigurationRow
{
    public string Id { get; init; } = null!;
    public string CommandId { get; init; } = null!;
    public int EffectiveDay { get; init; }
    public CandidateKind Kind { get; init; }
    public string Key { get; init; } = null!;
    public int SubmittedDay { get; init; }
    public string ActorId { get; init; } = null!;
    public string PayloadJson { get; init; } = null!;
    public string TraceId { get; init; } = null!;

    public ConfigurationCandidate ToCandidate() =>
        new(Id, Kind, Key, SubmittedDay, EffectiveDay, ActorId, CommandId, PayloadJson);
}

public sealed class ApprovalRow
{
    public string CandidateId { get; init; } = null!;
    public int ApprovedDay { get; init; }
    public string ActorId { get; init; } = null!;
    public string ValidationReference { get; init; } = null!;
    public string TraceId { get; init; } = null!;
}

public sealed class ConfigurationDbContext(DbContextOptions<ConfigurationDbContext> options) : DbContext(options)
{
    public DbSet<ConfigurationRow> Candidates => Set<ConfigurationRow>();
    public DbSet<ApprovalRow> Approvals => Set<ApprovalRow>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema("configuration");
        model.Entity<ConfigurationRow>(e =>
        {
            e.ToTable("candidates", table => table.HasCheckConstraint("CK_candidates_EffectiveDay",
                "\"SubmittedDay\" >= 1 AND \"EffectiveDay\" = \"SubmittedDay\" + 1"));
            e.HasKey(x => x.Id).HasName("candidates_pkey");
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.CommandId).IsRequired();
            e.HasIndex(x => x.CommandId).IsUnique();
            e.HasIndex(x => x.EffectiveDay);
            e.HasIndex(x => new { x.Kind, x.Key, x.EffectiveDay });
            e.Property(x => x.TraceId).IsRequired();
        });
        model.Entity<ApprovalRow>(e =>
        {
            e.ToTable("approvals");
            e.HasKey(x => x.CandidateId).HasName("approvals_pkey");
            e.Property(x => x.CandidateId).HasMaxLength(64);
            e.Property(x => x.ApprovedDay).IsRequired();
            e.Property(x => x.TraceId).IsRequired();
            e.HasOne<ConfigurationRow>().WithOne().HasForeignKey<ApprovalRow>(x => x.CandidateId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("approvals_CandidateId_fkey");
        });
    }

    public static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection, postgres => postgres.MigrationsHistoryTable("__ConfigurationMigrationsHistory", "foundation"));
}

public sealed class ConfigurationDesignTimeFactory : IDesignTimeDbContextFactory<ConfigurationDbContext>
{
    public ConfigurationDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Product")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Product for migration tooling.");
        var options = new DbContextOptionsBuilder<ConfigurationDbContext>();
        ConfigurationDbContext.Configure(options, connection);
        return new(options.Options);
    }
}
