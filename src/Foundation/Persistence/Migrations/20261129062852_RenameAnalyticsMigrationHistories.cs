using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrgPilot.Foundation.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RenameAnalyticsMigrationHistories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE IF EXISTS foundation."__Stage2MigrationsHistory"
                    RENAME TO "__SnapshotKpiMigrationsHistory";
                ALTER TABLE IF EXISTS foundation."__Stage3MigrationsHistory"
                    RENAME TO "__DailyAnalyticsMigrationsHistory";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE IF EXISTS foundation."__SnapshotKpiMigrationsHistory"
                    RENAME TO "__Stage2MigrationsHistory";
                ALTER TABLE IF EXISTS foundation."__DailyAnalyticsMigrationsHistory"
                    RENAME TO "__Stage3MigrationsHistory";
                """);
        }
    }
}
