using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.IdentityAccess.Migrations;

[DbContext(typeof(AccessDbContext))]
[Migration("20261201113100_CommandReceiptAppendPolicy")]
public sealed class CommandReceiptAppendPolicy : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE POLICY command_receipt_append ON scoped_evidence.command_receipts
            FOR INSERT TO orgpilot_api WITH CHECK (true);
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP POLICY command_receipt_append ON scoped_evidence.command_receipts;
        """);
}
