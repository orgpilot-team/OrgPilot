using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrgPilot.BackgroundWorker.Persistence.DailyAnalyticsMigrations
{
    /// <inheritdoc />
    public partial class ReportChartSets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "report_chart_sets",
                schema: "report_evidence",
                columns: table => new
                {
                    ResultId = table.Column<string>(type: "text", nullable: false),
                    ManagerId = table.Column<string>(type: "text", nullable: false),
                    ReportId = table.Column<string>(type: "text", nullable: false),
                    VersionRef = table.Column<string>(type: "text", nullable: false),
                    ScopeId = table.Column<string>(type: "text", nullable: false),
                    SnapshotId = table.Column<string>(type: "text", nullable: false),
                    EvidenceId = table.Column<string>(type: "text", nullable: false),
                    PolicyVersion = table.Column<string>(type: "text", nullable: false),
                    ContentJson = table.Column<string>(type: "text", nullable: false),
                    ContentHash = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_report_chart_sets", x => new { x.ResultId, x.ManagerId });
                    table.CheckConstraint("CK_report_chart_sets_ContentHash", "\"ContentHash\" ~ '^[0-9a-f]{64}$'");
                    table.CheckConstraint("CK_report_chart_sets_VersionRef", "\"VersionRef\" = 'report-version/' || \"ReportId\"");
                    table.ForeignKey(
                        name: "FK_report_chart_sets_internal_reports_ResultId_ManagerId",
                        columns: x => new { x.ResultId, x.ManagerId },
                        principalSchema: "report_evidence",
                        principalTable: "internal_reports",
                        principalColumns: new[] { "ResultId", "ManagerId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_report_chart_sets_VersionRef",
                schema: "report_evidence",
                table: "report_chart_sets",
                column: "VersionRef",
                unique: true);

            // Table data is append-only for the Worker runtime; no direct reader grant.
            migrationBuilder.Sql("REVOKE ALL ON report_evidence.report_chart_sets FROM PUBLIC; GRANT SELECT, INSERT ON report_evidence.report_chart_sets TO orgpilot_worker;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "report_chart_sets",
                schema: "report_evidence");
        }
    }
}
