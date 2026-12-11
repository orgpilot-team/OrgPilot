using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.IdentityAccess.Migrations;

[DbContext(typeof(AccessDbContext))]
[Migration("20261210143000_WorkflowControlProjectionSchema")]
public sealed class WorkflowControlProjectionSchema : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "workflow_control_projections", schema: "scoped_evidence",
            columns: table => new
            {
                snapshot_id = table.Column<string>(type: "text", nullable: false),
                scope_id = table.Column<string>(type: "text", nullable: false),
                payload = table.Column<string>(type: "jsonb", nullable: false),
                content_hash = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("workflow_control_projections_pkey", row => new { row.snapshot_id, row.scope_id });
                table.ForeignKey(name: "workflow_control_projections_snapshot_id_fkey", column: row => row.snapshot_id,
                    principalSchema: "scoped_evidence", principalTable: "projections", principalColumn: "snapshot_id",
                    onDelete: ReferentialAction.NoAction);
            });
        migrationBuilder.Sql("""
            ALTER TABLE scoped_evidence.workflow_control_projections ENABLE ROW LEVEL SECURITY;
            ALTER TABLE scoped_evidence.workflow_control_projections FORCE ROW LEVEL SECURITY;
            CREATE POLICY workflow_control_scope ON scoped_evidence.workflow_control_projections FOR SELECT
                USING (scoped_evidence.has_grant(snapshot_id, 'workflow', 'monitor-workflows', scope_id));
            CREATE POLICY workflow_control_write ON scoped_evidence.workflow_control_projections FOR INSERT
                TO orgpilot_worker WITH CHECK (true);
            CREATE POLICY workflow_control_replay_hash ON scoped_evidence.workflow_control_projections FOR SELECT
                TO orgpilot_worker USING (true);
            GRANT INSERT, SELECT (snapshot_id, scope_id, content_hash)
                ON scoped_evidence.workflow_control_projections TO orgpilot_worker;
            CREATE VIEW scoped_evidence.workflow_control WITH (security_barrier = true) AS
                SELECT payload FROM scoped_evidence.workflow_control_projections;
            -- On a fresh install this role is provisioned by the administrator after migrations.
            -- Existing installations already have the role and receive the grant here.
            DO $workflow_grant$
            BEGIN
                IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = 'orgpilot_scoped_evidence_reader') THEN
                    GRANT SELECT ON scoped_evidence.workflow_control TO orgpilot_scoped_evidence_reader;
                END IF;
            END $workflow_grant$;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP VIEW scoped_evidence.workflow_control;");
        migrationBuilder.DropTable(name: "workflow_control_projections", schema: "scoped_evidence");
    }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildModel(modelBuilder);

    internal static void BuildModel(ModelBuilder modelBuilder)
    {
        AccessSchemaModel.BuildBaseline(modelBuilder);
        modelBuilder.Entity("OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models.AccessWorkflowControlRow", entity =>
        {
            entity.ToTable("workflow_control_projections", "scoped_evidence");
            entity.Property<string>("SnapshotId").HasColumnName("snapshot_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property<string>("ScopeId").HasColumnName("scope_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property<string>("Payload").HasColumnName("payload").HasColumnType("jsonb").IsRequired();
            entity.Property<string>("ContentHash").HasColumnName("content_hash").HasColumnType("text").IsRequired();
            entity.HasKey("SnapshotId", "ScopeId").HasName("workflow_control_projections_pkey");
            entity.HasOne("OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models.AccessProjectionsRow", null)
                .WithMany().HasForeignKey("SnapshotId").OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("workflow_control_projections_snapshot_id_fkey");
        });
    }
}
