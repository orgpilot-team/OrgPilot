using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrgPilot.BackgroundWorker.Persistence.DailyAnalyticsMigrations
{
    /// <inheritdoc />
    public partial class DailyAnalyticsEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "report_evidence");

            migrationBuilder.EnsureSchema(
                name: "signals");

            migrationBuilder.EnsureSchema(
                name: "workflow");

            migrationBuilder.CreateTable(
                name: "daily_results",
                schema: "report_evidence",
                columns: table => new
                {
                    Id = table.Column<string>(type: "text", nullable: false),
                    SnapshotId = table.Column<string>(type: "text", nullable: false),
                    PredecessorId = table.Column<string>(type: "text", nullable: true),
                    PolicyVersion = table.Column<string>(type: "text", nullable: false),
                    ReportDay = table.Column<int>(type: "integer", nullable: false),
                    Cutoff = table.Column<DateOnly>(type: "date", nullable: false),
                    ContentHash = table.Column<string>(type: "text", nullable: false),
                    TraceId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_daily_results", x => x.Id);
                    table.ForeignKey(
                        name: "FK_daily_results_daily_results_PredecessorId",
                        column: x => x.PredecessorId,
                        principalSchema: "report_evidence",
                        principalTable: "daily_results",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "episodes",
                schema: "signals",
                columns: table => new
                {
                    ResultId = table.Column<string>(type: "text", nullable: false),
                    EpisodeId = table.Column<string>(type: "text", nullable: false),
                    Key = table.Column<string>(type: "text", nullable: false),
                    OwnerId = table.Column<string>(type: "text", nullable: false),
                    ScopeId = table.Column<string>(type: "text", nullable: false),
                    OpenedDay = table.Column<int>(type: "integer", nullable: false),
                    FirstValue = table.Column<decimal>(type: "numeric", nullable: false),
                    LastValue = table.Column<decimal>(type: "numeric", nullable: false),
                    Severity = table.Column<int>(type: "integer", nullable: false),
                    WarningDays = table.Column<int>(type: "integer", nullable: false),
                    EscalationHistory = table.Column<int>(type: "integer", nullable: false),
                    LastObservedDay = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_episodes", x => new { x.ResultId, x.EpisodeId });
                    table.ForeignKey(
                        name: "FK_episodes_daily_results_ResultId",
                        column: x => x.ResultId,
                        principalSchema: "report_evidence",
                        principalTable: "daily_results",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "internal_reports",
                schema: "report_evidence",
                columns: table => new
                {
                    ResultId = table.Column<string>(type: "text", nullable: false),
                    ManagerId = table.Column<string>(type: "text", nullable: false),
                    ScopeId = table.Column<string>(type: "text", nullable: false),
                    OrganizationVersion = table.Column<string>(type: "text", nullable: false),
                    ReportId = table.Column<string>(type: "text", nullable: false),
                    EvidenceId = table.Column<string>(type: "text", nullable: false),
                    Candidate = table.Column<string>(type: "jsonb", nullable: false),
                    Evidence = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_internal_reports", x => new { x.ResultId, x.ManagerId });
                    table.ForeignKey(
                        name: "FK_internal_reports_daily_results_ResultId",
                        column: x => x.ResultId,
                        principalSchema: "report_evidence",
                        principalTable: "daily_results",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workflow_observations",
                schema: "workflow",
                columns: table => new
                {
                    ResultId = table.Column<string>(type: "text", nullable: false),
                    ObservationId = table.Column<string>(type: "text", nullable: false),
                    WorkflowId = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Stage = table.Column<int>(type: "integer", nullable: false),
                    Label = table.Column<string>(type: "text", nullable: false),
                    ScopeId = table.Column<string>(type: "text", nullable: false),
                    OwnerId = table.Column<string>(type: "text", nullable: false),
                    WorkflowOwnerId = table.Column<string>(type: "text", nullable: false),
                    OwnerKpiId = table.Column<string>(type: "text", nullable: false),
                    SlaHours = table.Column<decimal>(type: "numeric", nullable: true),
                    SlaByPromise = table.Column<bool>(type: "boolean", nullable: false),
                    TargetMedianHours = table.Column<decimal>(type: "numeric", nullable: true),
                    Completed = table.Column<int>(type: "integer", nullable: true),
                    MedianHours = table.Column<decimal>(type: "numeric", nullable: true),
                    WithinSla = table.Column<int>(type: "integer", nullable: true),
                    SlaPopulation = table.Column<int>(type: "integer", nullable: true),
                    Backlog = table.Column<int>(type: "integer", nullable: true),
                    Overdue = table.Column<int>(type: "integer", nullable: true),
                    Abandoned = table.Column<int>(type: "integer", nullable: true),
                    Slow = table.Column<bool>(type: "boolean", nullable: false),
                    HasOverdue = table.Column<bool>(type: "boolean", nullable: false),
                    SourceReferences = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflow_observations", x => new { x.ResultId, x.ObservationId });
                    table.ForeignKey(
                        name: "FK_workflow_observations_daily_results_ResultId",
                        column: x => x.ResultId,
                        principalSchema: "report_evidence",
                        principalTable: "daily_results",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "occurrences",
                schema: "signals",
                columns: table => new
                {
                    ResultId = table.Column<string>(type: "text", nullable: false),
                    EpisodeId = table.Column<string>(type: "text", nullable: false),
                    Key = table.Column<string>(type: "text", nullable: false),
                    KpiId = table.Column<string>(type: "text", nullable: true),
                    Dimension = table.Column<string>(type: "text", nullable: true),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    ScopeId = table.Column<string>(type: "text", nullable: false),
                    OwnerId = table.Column<string>(type: "text", nullable: false),
                    Direction = table.Column<int>(type: "integer", nullable: false),
                    Value = table.Column<decimal>(type: "numeric", nullable: false),
                    Deviation = table.Column<decimal>(type: "numeric", nullable: false),
                    Severity = table.Column<int>(type: "integer", nullable: false),
                    EscalateAfterDays = table.Column<int>(type: "integer", nullable: false),
                    ExecutiveWarning = table.Column<bool>(type: "boolean", nullable: false),
                    Population = table.Column<int>(type: "integer", nullable: true),
                    CauseReference = table.Column<string>(type: "text", nullable: true),
                    QueryId = table.Column<string>(type: "text", nullable: true),
                    WorkflowObservationId = table.Column<string>(type: "text", nullable: true),
                    FollowUpId = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_occurrences", x => new { x.ResultId, x.EpisodeId });
                    table.ForeignKey(
                        name: "FK_occurrences_episodes_ResultId_EpisodeId",
                        columns: x => new { x.ResultId, x.EpisodeId },
                        principalSchema: "signals",
                        principalTable: "episodes",
                        principalColumns: new[] { "ResultId", "EpisodeId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_occurrences_workflow_observations_ResultId_WorkflowObservat~",
                        columns: x => new { x.ResultId, x.WorkflowObservationId },
                        principalSchema: "workflow",
                        principalTable: "workflow_observations",
                        principalColumns: new[] { "ResultId", "ObservationId" });
                });

            migrationBuilder.CreateTable(
                name: "recipients",
                schema: "signals",
                columns: table => new
                {
                    ResultId = table.Column<string>(type: "text", nullable: false),
                    EpisodeId = table.Column<string>(type: "text", nullable: false),
                    ManagerId = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_recipients", x => new { x.ResultId, x.EpisodeId, x.ManagerId });
                    table.CheckConstraint("CK_recipients_Status", "\"Status\" BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "FK_recipients_occurrences_ResultId_EpisodeId",
                        columns: x => new { x.ResultId, x.EpisodeId },
                        principalSchema: "signals",
                        principalTable: "occurrences",
                        principalColumns: new[] { "ResultId", "EpisodeId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "escalations",
                schema: "signals",
                columns: table => new
                {
                    ResultId = table.Column<string>(type: "text", nullable: false),
                    EpisodeId = table.Column<string>(type: "text", nullable: false),
                    ManagerId = table.Column<string>(type: "text", nullable: false),
                    Reasons = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_escalations", x => new { x.ResultId, x.EpisodeId, x.ManagerId });
                    table.CheckConstraint("CK_escalations_Reasons", "\"Reasons\" BETWEEN 1 AND 15");
                    table.ForeignKey(
                        name: "FK_escalations_recipients_ResultId_EpisodeId_ManagerId",
                        columns: x => new { x.ResultId, x.EpisodeId, x.ManagerId },
                        principalSchema: "signals",
                        principalTable: "recipients",
                        principalColumns: new[] { "ResultId", "EpisodeId", "ManagerId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "suppressions",
                schema: "signals",
                columns: table => new
                {
                    ResultId = table.Column<string>(type: "text", nullable: false),
                    EpisodeId = table.Column<string>(type: "text", nullable: false),
                    ManagerId = table.Column<string>(type: "text", nullable: false),
                    Reason = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_suppressions", x => new { x.ResultId, x.EpisodeId, x.ManagerId });
                    table.ForeignKey(
                        name: "FK_suppressions_recipients_ResultId_EpisodeId_ManagerId",
                        columns: x => new { x.ResultId, x.EpisodeId, x.ManagerId },
                        principalSchema: "signals",
                        principalTable: "recipients",
                        principalColumns: new[] { "ResultId", "EpisodeId", "ManagerId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_daily_results_PredecessorId",
                schema: "report_evidence",
                table: "daily_results",
                column: "PredecessorId");

            migrationBuilder.CreateIndex(
                name: "IX_daily_results_SnapshotId_PredecessorId",
                schema: "report_evidence",
                table: "daily_results",
                columns: new[] { "SnapshotId", "PredecessorId" });

            migrationBuilder.CreateIndex(
                name: "IX_episodes_EpisodeId",
                schema: "signals",
                table: "episodes",
                column: "EpisodeId");

            migrationBuilder.CreateIndex(
                name: "IX_internal_reports_EvidenceId",
                schema: "report_evidence",
                table: "internal_reports",
                column: "EvidenceId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_internal_reports_ReportId",
                schema: "report_evidence",
                table: "internal_reports",
                column: "ReportId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_occurrences_ResultId_WorkflowObservationId",
                schema: "signals",
                table: "occurrences",
                columns: new[] { "ResultId", "WorkflowObservationId" });

            migrationBuilder.Sql("""
                ALTER TABLE report_evidence.daily_results
                    ADD CONSTRAINT "FK_daily_results_snapshot"
                    FOREIGN KEY ("SnapshotId") REFERENCES snapshots.snapshots ("Id");
                ALTER TABLE signals.occurrences
                    ADD CONSTRAINT "FK_occurrences_query_run"
                    FOREIGN KEY ("QueryId") REFERENCES kpi.query_runs ("Id"),
                    ADD CONSTRAINT "FK_occurrences_cause"
                    FOREIGN KEY ("ResultId", "CauseReference") REFERENCES workflow.workflow_observations ("ResultId", "ObservationId");
                GRANT USAGE ON SCHEMA workflow, signals, report_evidence TO orgpilot_worker;
                GRANT SELECT, INSERT ON ALL TABLES IN SCHEMA workflow, signals, report_evidence TO orgpilot_worker;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "escalations",
                schema: "signals");

            migrationBuilder.DropTable(
                name: "internal_reports",
                schema: "report_evidence");

            migrationBuilder.DropTable(
                name: "suppressions",
                schema: "signals");

            migrationBuilder.DropTable(
                name: "recipients",
                schema: "signals");

            migrationBuilder.DropTable(
                name: "occurrences",
                schema: "signals");

            migrationBuilder.DropTable(
                name: "episodes",
                schema: "signals");

            migrationBuilder.DropTable(
                name: "workflow_observations",
                schema: "workflow");

            migrationBuilder.DropTable(
                name: "daily_results",
                schema: "report_evidence");

            migrationBuilder.Sql("DROP SCHEMA workflow, signals, report_evidence;");
        }
    }
}
