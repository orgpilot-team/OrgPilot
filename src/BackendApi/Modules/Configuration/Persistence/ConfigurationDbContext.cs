using Microsoft.EntityFrameworkCore;
using OrgPilot.BackendApi.Modules.Configuration.Models;

namespace OrgPilot.BackendApi.Modules.Configuration;

public sealed class ConfigurationDbContext(DbContextOptions<ConfigurationDbContext> options) : DbContext(options)
{
    public DbSet<ConfigurationRow> Candidates => Set<ConfigurationRow>();
    public DbSet<ApprovalRow> Approvals => Set<ApprovalRow>();

    // The expression index IX_candidates_CommandId_replay_prefix is maintained by SQL;
    // EF/Npgsql cannot model an index over the left() expression directly.
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Conventions.Remove(typeof(Microsoft.EntityFrameworkCore.Metadata.Conventions.ForeignKeyIndexConvention));

    protected override void OnModelCreating(ModelBuilder model)
    {
        ConfigurationBootstrapMapping.Configure(model);
        model.HasDefaultSchema("configuration");
        model.Entity<ConfigurationRow>(e =>
        {
            e.ToTable("candidates", table => table.HasCheckConstraint("CK_candidates_EffectiveDay",
                "(\"SubmittedDay\" >= 1 AND \"EffectiveDay\" = \"SubmittedDay\" + 1 AND \"CommandId\" <> 'bootstrap:initial-organization') OR (\"SubmittedDay\" = 0 AND \"EffectiveDay\" = 1 AND \"Kind\" = 1 AND \"Key\" = 'ORG' AND \"CommandId\" = 'bootstrap:initial-organization')"));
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
