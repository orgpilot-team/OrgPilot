using Microsoft.EntityFrameworkCore;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction.Persistence.Models;

internal static class DecisionSchemaMapping
{
    internal static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DecisionDecisionsRow>(entity =>
        {
            entity.ToTable("decisions", "decision_follow_up", table =>
            {
                table.HasCheckConstraint("decisions_affected_scopes_check", "cardinality(affected_scopes) BETWEEN 1 AND 50");
                table.HasCheckConstraint("decisions_revision_check", "revision > 0");
                table.HasCheckConstraint("decisions_state_check", "jsonb_typeof(state) = 'object'");
            });
            entity.Property(row => row.Id).HasColumnName("id").HasColumnType("uuid").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.AuthorId).HasColumnName("author_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.AffectedScopes).HasColumnName("affected_scopes").HasColumnType("text[]").IsRequired();
            entity.Property(row => row.Assignees).HasColumnName("assignees").HasColumnType("text[]").IsRequired().HasDefaultValueSql("'{}'");
            entity.Property(row => row.Revision).HasColumnName("revision").HasColumnType("integer").IsRequired().HasDefaultValueSql("1");
            entity.Property(row => row.State).HasColumnName("state").HasColumnType("jsonb").IsRequired();
            entity.Property(row => row.ChangedAt).HasColumnName("changed_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.HasKey("Id").HasName("decisions_pkey");
            entity.HasIndex(new[] { "AuthorId" }).HasDatabaseName("decisions_by_author");
            entity.HasIndex(new[] { "AffectedScopes" }).HasDatabaseName("decisions_by_scope").HasMethod("gin");
            entity.HasIndex(new[] { "Assignees" }).HasDatabaseName("decisions_by_assignee").HasMethod("gin");
        });

        modelBuilder.Entity<DecisionHistoryRow>(entity =>
        {
            entity.ToTable("history", "decision_follow_up", table =>
            {
                table.HasCheckConstraint("history_revision_check", "revision > 0");
                table.HasCheckConstraint("history_state_check", "jsonb_typeof(state) = 'object'");
            });
            entity.Property(row => row.DecisionId).HasColumnName("decision_id").HasColumnType("uuid").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Revision).HasColumnName("revision").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ActorId).HasColumnName("actor_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.OperationId).HasColumnName("operation_id").HasColumnType("uuid").IsRequired();
            entity.Property(row => row.State).HasColumnName("state").HasColumnType("jsonb").IsRequired();
            entity.Property(row => row.RecordedAt).HasColumnName("recorded_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.HasKey("DecisionId", "Revision").HasName("history_pkey");
            entity.HasAlternateKey("DecisionId", "OperationId").HasName("history_decision_id_operation_id_key");
            entity.HasIndex(row => new { row.RecordedAt, row.DecisionId, row.Revision })
                .HasDatabaseName("decision_history_cutoff").IsDescending(false, false, true);
        });

        modelBuilder.Entity<DecisionSignalDispositionsRow>(entity =>
        {
            entity.ToTable("signal_dispositions", "decision_follow_up", table =>
            {
                table.HasCheckConstraint("signal_dispositions_episode_id_check", "length(episode_id) BETWEEN 1 AND 500");
                table.HasCheckConstraint("signal_dispositions_scope_id_check", "length(scope_id) > 0");
                table.HasCheckConstraint("signal_dispositions_organization_version_check", "length(organization_version) > 0");
                table.HasCheckConstraint("signal_dispositions_actor_id_check", "length(actor_id) > 0");
                table.HasCheckConstraint("signal_dispositions_action_check", "action IN ('Close', 'Refer')");
                table.HasCheckConstraint("signal_dispositions_check", "(action = 'Close' AND recipient_id IS NULL) OR (action = 'Refer' AND recipient_id IS NOT NULL AND length(recipient_id) > 0)");
            });
            entity.Property(row => row.CommandId).HasColumnName("command_id").HasColumnType("uuid").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.EpisodeId).HasColumnName("episode_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.ScopeId).HasColumnName("scope_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.OrganizationVersion).HasColumnName("organization_version").HasColumnType("text").IsRequired();
            entity.Property(row => row.ActorId).HasColumnName("actor_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.Action).HasColumnName("action").HasColumnType("text").IsRequired();
            entity.Property(row => row.RecipientId).HasColumnName("recipient_id").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.RecordedAt).HasColumnName("recorded_at").HasColumnType("timestamp with time zone").IsRequired();
            entity.HasKey("CommandId").HasName("signal_dispositions_pkey");
            entity.HasIndex(new[] { "EpisodeId", "RecordedAt", "CommandId" }).HasDatabaseName("signal_dispositions_by_episode");
        });

        modelBuilder.Entity<DecisionHistoryRow>(entity =>
        {
            entity.HasOne<DecisionDecisionsRow>().WithMany()
                .HasForeignKey("DecisionId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("history_decision_id_fkey");
        });
    }
}
