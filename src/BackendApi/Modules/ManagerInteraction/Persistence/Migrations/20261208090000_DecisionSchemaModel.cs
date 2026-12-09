using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction.Migrations;

[DbContext(typeof(DecisionFollowUpDbContext))]
[Migration("20261208090000_DecisionSchemaModel")]
public sealed class DecisionSchemaModel : Migration
{
    // Existing migrations already created these tables. This baseline adopts their
    // schema in the EF model without executing DDL or modifying stored data.
    protected override void Up(MigrationBuilder migrationBuilder) { }

    protected override void Down(MigrationBuilder migrationBuilder) { }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildBaseline(modelBuilder);

    internal static void BuildBaseline(ModelBuilder modelBuilder)
    {
        modelBuilder.HasAnnotation("ProductVersion", "10.0.11");
        modelBuilder.HasAnnotation("Relational:MaxIdentifierLength", 63);
        NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.ManagerInteraction.Persistence.Models.DecisionDecisionsRow", entity =>
        {
            entity.ToTable("decisions", "decision_follow_up", table =>
            {
                table.HasCheckConstraint("decisions_affected_scopes_check", "cardinality(affected_scopes) BETWEEN 1 AND 50");
                table.HasCheckConstraint("decisions_revision_check", "revision > 0");
                table.HasCheckConstraint("decisions_state_check", "jsonb_typeof(state) = 'object'");
            });
            entity.Property<Guid>("Id").HasColumnName("id").HasColumnType("uuid").IsRequired().ValueGeneratedNever();
            entity.Property<string>("AuthorId").HasColumnName("author_id").HasColumnType("text").IsRequired();
            entity.Property<string[]>("AffectedScopes").HasColumnName("affected_scopes").HasColumnType("text[]").IsRequired();
            entity.Property<string[]>("Assignees").HasColumnName("assignees").HasColumnType("text[]").IsRequired().HasDefaultValueSql("'{}'");
            entity.Property<int>("Revision").HasColumnName("revision").HasColumnType("integer").IsRequired().HasDefaultValueSql("1");
            entity.Property<string>("State").HasColumnName("state").HasColumnType("jsonb").IsRequired();
            entity.Property<DateTimeOffset>("ChangedAt").HasColumnName("changed_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.HasKey("Id").HasName("decisions_pkey");
            entity.HasIndex(new[] { "AuthorId" }).HasDatabaseName("decisions_by_author");
            entity.HasIndex(new[] { "AffectedScopes" }).HasDatabaseName("decisions_by_scope").HasMethod("gin");
            entity.HasIndex(new[] { "Assignees" }).HasDatabaseName("decisions_by_assignee").HasMethod("gin");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.ManagerInteraction.Persistence.Models.DecisionHistoryRow", entity =>
        {
            entity.ToTable("history", "decision_follow_up", table =>
            {
                table.HasCheckConstraint("history_revision_check", "revision > 0");
                table.HasCheckConstraint("history_state_check", "jsonb_typeof(state) = 'object'");
            });
            entity.Property<Guid>("DecisionId").HasColumnName("decision_id").HasColumnType("uuid").IsRequired().ValueGeneratedNever();
            entity.Property<int>("Revision").HasColumnName("revision").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property<string>("ActorId").HasColumnName("actor_id").HasColumnType("text").IsRequired();
            entity.Property<Guid>("OperationId").HasColumnName("operation_id").HasColumnType("uuid").IsRequired();
            entity.Property<string>("State").HasColumnName("state").HasColumnType("jsonb").IsRequired();
            entity.Property<DateTimeOffset>("RecordedAt").HasColumnName("recorded_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.HasKey("DecisionId", "Revision").HasName("history_pkey");
            entity.HasAlternateKey("DecisionId", "OperationId").HasName("history_decision_id_operation_id_key");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.ManagerInteraction.Persistence.Models.DecisionSignalDispositionsRow", entity =>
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
            entity.Property<Guid>("CommandId").HasColumnName("command_id").HasColumnType("uuid").IsRequired().ValueGeneratedNever();
            entity.Property<string>("EpisodeId").HasColumnName("episode_id").HasColumnType("text").IsRequired();
            entity.Property<string>("ScopeId").HasColumnName("scope_id").HasColumnType("text").IsRequired();
            entity.Property<string>("OrganizationVersion").HasColumnName("organization_version").HasColumnType("text").IsRequired();
            entity.Property<string>("ActorId").HasColumnName("actor_id").HasColumnType("text").IsRequired();
            entity.Property<string>("Action").HasColumnName("action").HasColumnType("text").IsRequired();
            entity.Property<string>("RecipientId").HasColumnName("recipient_id").HasColumnType("text").IsRequired(false);
            entity.Property<DateTimeOffset>("RecordedAt").HasColumnName("recorded_at").HasColumnType("timestamp with time zone").IsRequired();
            entity.HasKey("CommandId").HasName("signal_dispositions_pkey");
            entity.HasIndex(new[] { "EpisodeId", "RecordedAt", "CommandId" }).HasDatabaseName("signal_dispositions_by_episode");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.ManagerInteraction.Persistence.Models.DecisionHistoryRow", entity =>
        {
            entity.HasOne("OrgPilot.BackendApi.Modules.ManagerInteraction.Persistence.Models.DecisionDecisionsRow", null).WithMany()
                .HasForeignKey("DecisionId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("history_decision_id_fkey");
        });
    }
}
