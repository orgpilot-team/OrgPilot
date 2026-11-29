using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

public sealed partial class RelationalIntakeAndKpis : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        MoveCanonicalFacts(migrationBuilder);
        migrationBuilder.Sql("""
            ALTER TABLE kpi.definitions
                ADD COLUMN "KpiId" text,
                ADD COLUMN "EntityId" text,
                ADD COLUMN "Name" text,
                ADD COLUMN "Unit" text,
                ADD COLUMN "Direction" integer,
                ADD COLUMN "Rule" text,
                ADD COLUMN "Target" numeric,
                ADD COLUMN "Warn" numeric,
                ADD COLUMN "Crit" numeric,
                ADD COLUMN "EscalateAfterDays" integer,
                ADD COLUMN "Dimension" text,
                ADD COLUMN "Owner" text,
                ADD COLUMN "Precision" integer,
                ADD COLUMN "ReferenceSql" text,
                ADD COLUMN "PostgreSql" text,
                ADD COLUMN "Dependencies" text[],
                ADD COLUMN "Window" integer,
                ADD COLUMN "DictionaryHash" varchar(64);
            UPDATE kpi.definitions SET
                "KpiId" = ("Payload"->>'KpiId'),
                "EntityId" = ("Payload"->>'EntityId'),
                "Name" = ("Payload"->>'Name'),
                "Unit" = ("Payload"->>'Unit'),
                "Direction" = ("Payload"->>'Direction')::integer,
                "Rule" = ("Payload"->>'Rule'),
                "Target" = ("Payload"->>'Target')::numeric,
                "Warn" = ("Payload"->>'Warn')::numeric,
                "Crit" = ("Payload"->>'Crit')::numeric,
                "EscalateAfterDays" = ("Payload"->>'EscalateAfterDays')::integer,
                "Dimension" = ("Payload"->>'Dimension'),
                "Owner" = ("Payload"->>'Owner'),
                "Precision" = ("Payload"->>'Precision')::integer,
                "ReferenceSql" = ("Payload"->>'ReferenceSql'),
                "PostgreSql" = ("Payload"->>'PostgreSql'),
                "Dependencies" = ARRAY(SELECT jsonb_array_elements_text("definitions"."Payload"->'Dependencies')),
                "Window" = ("Payload"->>'Window')::integer,
                "DictionaryHash" = ("Payload"->>'DictionaryHash');
            ALTER TABLE kpi.definitions
                ALTER COLUMN "KpiId" SET NOT NULL,
                ALTER COLUMN "EntityId" SET NOT NULL,
                ALTER COLUMN "Name" SET NOT NULL,
                ALTER COLUMN "Unit" SET NOT NULL,
                ALTER COLUMN "Direction" SET NOT NULL,
                ALTER COLUMN "Rule" SET NOT NULL,
                ALTER COLUMN "EscalateAfterDays" SET NOT NULL,
                ALTER COLUMN "Owner" SET NOT NULL,
                ALTER COLUMN "ReferenceSql" SET NOT NULL,
                ALTER COLUMN "PostgreSql" SET NOT NULL,
                ALTER COLUMN "Dependencies" SET NOT NULL,
                ALTER COLUMN "Window" SET NOT NULL,
                ALTER COLUMN "DictionaryHash" SET NOT NULL;

            ALTER TABLE kpi.definitions
                ADD CONSTRAINT "CK_definitions_Direction" CHECK ("Direction" IN (-1, 1)),
                ADD CONSTRAINT "CK_definitions_EscalateAfterDays" CHECK ("EscalateAfterDays" >= 0);
            CREATE INDEX "IX_definitions_KpiId" ON kpi.definitions ("KpiId");

            ALTER TABLE kpi.parity_receipts
                ADD COLUMN "SnapshotId" varchar(64),
                ADD COLUMN "ProjectionHash" text,
                ADD COLUMN "ReferenceSqlHash" text,
                ADD COLUMN "PostgreSqlHash" text,
                ADD COLUMN "ReferenceCount" integer,
                ADD COLUMN "ProductCount" integer,
                ADD COLUMN "Passed" boolean,
                ADD COLUMN "Differences" text[],
                ADD COLUMN "ReferenceResultHash" text,
                ADD COLUMN "ProductResultHash" text;
            UPDATE kpi.parity_receipts SET
                "SnapshotId" = ("Payload"->>'SnapshotId'),
                "ProjectionHash" = ("Payload"->>'ProjectionHash'),
                "ReferenceSqlHash" = ("Payload"->>'ReferenceSqlHash'),
                "PostgreSqlHash" = ("Payload"->>'PostgreSqlHash'),
                "ReferenceCount" = ("Payload"->>'ReferenceCount')::integer,
                "ProductCount" = ("Payload"->>'ProductCount')::integer,
                "Passed" = ("Payload"->>'Passed')::boolean,
                "Differences" = ARRAY(SELECT jsonb_array_elements_text("parity_receipts"."Payload"->'Differences')),
                "ReferenceResultHash" = ("Payload"->>'ReferenceResultHash'),
                "ProductResultHash" = ("Payload"->>'ProductResultHash');
            ALTER TABLE kpi.parity_receipts
                ALTER COLUMN "SnapshotId" SET NOT NULL,
                ALTER COLUMN "ProjectionHash" SET NOT NULL,
                ALTER COLUMN "ReferenceSqlHash" SET NOT NULL,
                ALTER COLUMN "PostgreSqlHash" SET NOT NULL,
                ALTER COLUMN "ReferenceCount" SET NOT NULL,
                ALTER COLUMN "ProductCount" SET NOT NULL,
                ALTER COLUMN "Passed" SET NOT NULL,
                ALTER COLUMN "Differences" SET NOT NULL,
                ALTER COLUMN "ReferenceResultHash" SET NOT NULL,
                ALTER COLUMN "ProductResultHash" SET NOT NULL;

            ALTER TABLE kpi.parity_receipts ADD CONSTRAINT "FK_parity_receipts_snapshots_SnapshotId"
                FOREIGN KEY ("SnapshotId") REFERENCES snapshots.snapshots ("Id");
            CREATE INDEX "IX_parity_receipts_SnapshotId" ON kpi.parity_receipts ("SnapshotId");

            ALTER TABLE kpi.query_runs
                ADD COLUMN "KpiId" text,
                ADD COLUMN "Unit" text,
                ADD COLUMN "Precision" integer,
                ADD COLUMN "ProjectionHash" text,
                ADD COLUMN "Sql" text,
                ADD COLUMN "ResultHash" text;
            UPDATE kpi.query_runs SET
                "KpiId" = ("Payload"->>'KpiId'),
                "Unit" = ("Payload"->>'Unit'),
                "Precision" = ("Payload"->>'Precision')::integer,
                "ProjectionHash" = ("Payload"->>'ProjectionHash'),
                "Sql" = ("Payload"->>'Sql'),
                "ResultHash" = ("Payload"->>'ResultHash');
            ALTER TABLE kpi.query_runs
                ALTER COLUMN "KpiId" SET NOT NULL,
                ALTER COLUMN "Unit" SET NOT NULL,
                ALTER COLUMN "ProjectionHash" SET NOT NULL,
                ALTER COLUMN "Sql" SET NOT NULL,
                ALTER COLUMN "ResultHash" SET NOT NULL;

            CREATE TABLE kpi.query_points (
                "QueryId" varchar(64) NOT NULL,
                "Ordinal" integer NOT NULL,
                "Date" date NOT NULL,
                "Dimension" text,
                "Value" numeric,
                "Status" text NOT NULL,
                CONSTRAINT "PK_query_points" PRIMARY KEY ("QueryId", "Ordinal"),
                CONSTRAINT "FK_query_points_query_runs_QueryId" FOREIGN KEY ("QueryId") REFERENCES kpi.query_runs ("Id")
            );
            CREATE INDEX "IX_query_points_QueryId_Date_Dimension" ON kpi.query_points ("QueryId", "Date", "Dimension");
            INSERT INTO kpi.query_points ("QueryId", "Ordinal", "Date", "Dimension", "Value", "Status")
            SELECT q."Id", (p.ordinality - 1)::integer, (p.value->>'Date')::date, p.value->>'Dimension',
                (p.value->>'Value')::numeric, p.value->>'Status'
            FROM kpi.query_runs q CROSS JOIN LATERAL jsonb_array_elements(q."Payload"->'Points') WITH ORDINALITY p(value, ordinality);

            CREATE TABLE snapshots.batch_refs (
                "SnapshotId" varchar(64) NOT NULL,
                "Ordinal" integer NOT NULL,
                "BatchId" varchar(64) NOT NULL,
                CONSTRAINT "PK_batch_refs" PRIMARY KEY ("SnapshotId", "Ordinal"),
                CONSTRAINT "FK_batch_refs_snapshots_SnapshotId" FOREIGN KEY ("SnapshotId") REFERENCES snapshots.snapshots ("Id"),
                CONSTRAINT "FK_batch_refs_batches_BatchId" FOREIGN KEY ("BatchId") REFERENCES intake.batches ("Id")
            );
            CREATE INDEX "IX_batch_refs_BatchId" ON snapshots.batch_refs ("BatchId");
            CREATE UNIQUE INDEX "IX_batch_refs_SnapshotId_BatchId" ON snapshots.batch_refs ("SnapshotId", "BatchId");
            INSERT INTO snapshots.batch_refs ("SnapshotId", "Ordinal", "BatchId")
            SELECT s."Id", (b.ordinality - 1)::integer, b.value
            FROM snapshots.snapshots s CROSS JOIN LATERAL jsonb_array_elements_text(s."Payload"->'BatchIds') WITH ORDINALITY b(value, ordinality);

            DO $migration$
            BEGIN
                IF (SELECT COALESCE(sum(jsonb_array_length("Payload"->'Points')),0) FROM kpi.query_runs) <>
                   (SELECT count(*) FROM kpi.query_points)
                   OR (SELECT COALESCE(sum(jsonb_array_length("Payload"->'BatchIds')),0) FROM snapshots.snapshots) <>
                   (SELECT count(*) FROM snapshots.batch_refs)
                THEN
                    RAISE EXCEPTION 'The migration did not preserve all snapshot batch links or KPI result points';
                END IF;
            END $migration$;

            UPDATE snapshots.snapshots SET "Payload" = "Payload" - 'BatchIds' - 'Id' - 'ReportDay';
            ALTER TABLE kpi.query_runs DROP COLUMN "Payload";
            ALTER TABLE kpi.parity_receipts DROP COLUMN "Payload";
            ALTER TABLE kpi.definitions DROP COLUMN "Payload";

            CREATE VIEW kpi.catalog AS SELECT DISTINCT "KpiId" FROM kpi.definitions;
            CREATE VIEW kpi.eligible_versions AS
                SELECT d."Id" AS "DefinitionId", p."Id" AS "ReceiptId", d."KpiId", d."Direction",
                    d."EscalateAfterDays", d."Warn", d."Crit", d."Target", d."ReferenceSql", d."PostgreSql",
                    p."ReferenceSqlHash", p."PostgreSqlHash"
                FROM kpi.definitions d JOIN kpi.parity_receipts p ON p."DefinitionId" = d."Id"
                WHERE p."Passed";
            REVOKE SELECT ON kpi.definitions, kpi.parity_receipts FROM orgpilot_api;
            GRANT SELECT ON kpi.catalog, kpi.eligible_versions TO orgpilot_api, orgpilot_worker;
            GRANT SELECT, INSERT ON snapshots.batch_refs, kpi.query_points TO orgpilot_worker;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restore the database backup to reverse this data migration.");
}
