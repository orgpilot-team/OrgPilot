using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.IdentityAccess.Migrations;

[DbContext(typeof(AccessDbContext))]
[Migration("20261201091000_AdHocQueryReceipts")]
public sealed class AdHocQueryReceipts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE scoped_evidence.read_receipts
            ADD COLUMN question_id text,
            ADD COLUMN validated_sql text,
            ADD CONSTRAINT ad_hoc_receipt_complete CHECK ((question_id IS NULL) = (validated_sql IS NULL));
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE scoped_evidence.read_receipts
            DROP CONSTRAINT ad_hoc_receipt_complete,
            DROP COLUMN question_id,
            DROP COLUMN validated_sql;
        """);
}
