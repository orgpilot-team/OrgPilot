using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.Configuration.Migrations;

public sealed partial class ConfigurationMetadata : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            ALTER TABLE configuration.candidates ADD COLUMN "Kind" integer, ADD COLUMN "Key" text,
                ADD COLUMN "SubmittedDay" integer, ADD COLUMN "ActorId" text, ADD COLUMN "PayloadJson" text;
            UPDATE configuration.candidates SET "Kind" = ("Payload"->>'Kind')::integer, "Key" = "Payload"->>'Key',
                "SubmittedDay" = ("Payload"->>'SubmittedDay')::integer, "ActorId" = "Payload"->>'ActorId',
                "PayloadJson" = "Payload"->>'PayloadJson';
            ALTER TABLE configuration.candidates ALTER COLUMN "Kind" SET NOT NULL, ALTER COLUMN "Key" SET NOT NULL,
                ALTER COLUMN "SubmittedDay" SET NOT NULL, ALTER COLUMN "ActorId" SET NOT NULL,
                ALTER COLUMN "PayloadJson" SET NOT NULL,
                ADD CONSTRAINT "CK_candidates_EffectiveDay" CHECK ("SubmittedDay" >= 1 AND "EffectiveDay" = "SubmittedDay" + 1),
                DROP COLUMN "Payload";
            CREATE INDEX "IX_candidates_Kind_Key_EffectiveDay" ON configuration.candidates ("Kind", "Key", "EffectiveDay");

            ALTER TABLE configuration.approvals ADD COLUMN "ActorId" text, ADD COLUMN "ValidationReference" text;
            UPDATE configuration.approvals SET "ActorId" = "Payload"->>'ActorId',
                "ValidationReference" = "Payload"->>'ValidationReference';
            ALTER TABLE configuration.approvals ALTER COLUMN "ActorId" SET NOT NULL,
                ALTER COLUMN "ValidationReference" SET NOT NULL, DROP COLUMN "Payload";

            CREATE VIEW configuration.approved_versions AS
                SELECT c."Id", c."Kind", c."Key", c."EffectiveDay", c."CommandId", a."ApprovedDay",
                    CASE WHEN c."Kind" = 0 THEN (c."PayloadJson"::jsonb)->>'DefinitionVersion' END AS "DefinitionId"
                FROM configuration.candidates c JOIN configuration.approvals a ON a."CandidateId" = c."Id";
            GRANT USAGE ON SCHEMA configuration TO orgpilot_worker;
            GRANT SELECT ON configuration.approved_versions TO orgpilot_worker;
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restore the database backup to reverse this data migration.");
}
