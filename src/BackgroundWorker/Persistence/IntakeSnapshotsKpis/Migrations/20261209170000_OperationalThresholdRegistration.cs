using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

// Database-specific security-definer operation and views over existing mapped entities.
// No table/model changes and no general INSERT grant on the Semantic Registry.
[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261209170000_OperationalThresholdRegistration")]
public sealed class OperationalThresholdRegistration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE VIEW kpi.operational_threshold_bases AS
            SELECT d.*, e."ReceiptId"
            FROM kpi.definitions d
            JOIN kpi.eligible_versions e ON e."DefinitionId" = d."Id";
        REVOKE ALL ON kpi.operational_threshold_bases FROM PUBLIC;
        GRANT SELECT ON kpi.operational_threshold_bases TO orgpilot_api, orgpilot_worker;

        -- This proves metadata equivalence, NOT independent evaluation parity.
        -- It deliberately does not extend eligible_versions or mint a parity receipt.
        CREATE VIEW kpi.operational_threshold_derivations AS
            SELECT b."Id" AS "BaseDefinitionId", b."ReceiptId" AS "BaseReceiptId",
                v."Id" AS "DefinitionId", v."KpiId", v."EntityId", v."Target", v."Warn"
            FROM kpi.operational_threshold_bases b
            JOIN kpi.definitions v ON v."KpiId" = b."KpiId" AND v."EntityId" = b."EntityId"
                AND v."Id" <> b."Id"
                AND (to_jsonb(b) - 'Id' - 'ReceiptId' - 'Target' - 'Warn') =
                    (to_jsonb(v) - 'Id' - 'Target' - 'Warn')
            WHERE v."Target" IS DISTINCT FROM b."Target" OR v."Warn" IS DISTINCT FROM b."Warn";
        REVOKE ALL ON kpi.operational_threshold_derivations FROM PUBLIC;
        GRANT SELECT ON kpi.operational_threshold_derivations TO orgpilot_api, orgpilot_worker;

        CREATE FUNCTION kpi.register_operational_threshold(p_base text, p_receipt text, p_payload text)
        RETURNS text
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
        DECLARE
            b kpi.definitions%ROWTYPE;
            proposal jsonb;
            expected jsonb;
            next_target numeric;
            next_warn numeric;
            next_id text;
        BEGIN
            IF p_payload IS NULL OR octet_length(p_payload) > 1048576 THEN
                RAISE EXCEPTION 'Invalid threshold payload' USING ERRCODE = '22023';
            END IF;
            SELECT d.* INTO b FROM kpi.definitions d
            WHERE d."Id" = p_base AND EXISTS (
                SELECT 1 FROM kpi.eligible_versions e
                WHERE e."DefinitionId" = p_base AND e."ReceiptId" = p_receipt);
            IF NOT FOUND THEN
                RAISE EXCEPTION 'Eligible base required' USING ERRCODE = '22023';
            END IF;

            proposal := p_payload::jsonb;
            next_target := (proposal->>'Target')::numeric;
            next_warn := (proposal->>'Warn')::numeric;
            expected := to_jsonb(b) || jsonb_build_object('Id', '', 'Target', next_target, 'Warn', next_warn);
            IF proposal IS DISTINCT FROM expected OR
                (next_target IS NOT DISTINCT FROM b."Target" AND next_warn IS NOT DISTINCT FROM b."Warn") OR
                (next_warn IS NULL) <> (b."Crit" IS NULL) OR
                (next_warn IS NOT NULL AND b."Crit" IS NOT NULL AND
                    ((b."Direction" = 1 AND next_warn < b."Crit") OR
                     (b."Direction" = -1 AND next_warn > b."Crit"))) OR
                (next_target IS NOT NULL AND next_warn IS NOT NULL AND
                    ((b."Direction" = 1 AND next_target < next_warn) OR
                     (b."Direction" = -1 AND next_target > next_warn))) THEN
                RAISE EXCEPTION 'Only valid Target/Warn changes are allowed' USING ERRCODE = '22023';
            END IF;

            next_id := encode(sha256(convert_to(p_payload, 'UTF8')), 'hex');
            INSERT INTO kpi.definitions ("Id", "KpiId", "EntityId", "Name", "Unit", "Direction", "Rule",
                "Target", "Warn", "Crit", "EscalateAfterDays", "Dimension", "Owner", "Precision",
                "ReferenceSql", "PostgreSql", "Dependencies", "Window", "DictionaryHash")
            VALUES (next_id, b."KpiId", b."EntityId", b."Name", b."Unit", b."Direction", b."Rule",
                next_target, next_warn, b."Crit", b."EscalateAfterDays", b."Dimension", b."Owner", b."Precision",
                b."ReferenceSql", b."PostgreSql", b."Dependencies", b."Window", b."DictionaryHash")
            ON CONFLICT ("Id") DO NOTHING;
            IF NOT EXISTS (SELECT 1 FROM kpi.definitions d WHERE d."Id" = next_id AND
                to_jsonb(d) = (expected || jsonb_build_object('Id', next_id))) THEN
                RAISE EXCEPTION 'Registered definition identity mismatch' USING ERRCODE = '22023';
            END IF;
            RETURN next_id;
        END
        $body$;
        REVOKE ALL ON FUNCTION kpi.register_operational_threshold(text,text,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.register_operational_threshold(text,text,text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION kpi.register_operational_threshold(text,text,text);
        DROP VIEW kpi.operational_threshold_derivations;
        DROP VIEW kpi.operational_threshold_bases;
        """);
}
