using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261209210000_ProductManagementRegistry")]
public sealed class ProductManagementRegistry : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION kpi.valid_native_definition(p jsonb) RETURNS boolean
        LANGUAGE sql IMMUTABLE SET search_path = pg_catalog AS $body$
          SELECT coalesce(
            p->>'DictionaryHash'='product-native-v1' AND p->>'ReferenceSql'='' AND p->>'KpiId' ~ '^P_[A-Za-z0-9_-]{1,62}$'
            AND p->>'EntityId' ~ '^[A-Za-z0-9_-]{1,64}$' AND p->>'Owner' ~ '^[A-Za-z0-9_-]{1,64}$'
            AND p->>'Rule'='threshold' AND p->'Dimension'='null'::jsonb AND p->>'Window'='0'
            AND (p->>'Precision')::int BETWEEN 0 AND 12
            AND CASE
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["web_sessions"]'::jsonb THEN
                p->>'PostgreSql'='SELECT date AS d, SUM(sessions) AS value FROM web_sessions GROUP BY date'
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["mkt_daily"]'::jsonb THEN
                p->>'PostgreSql'='SELECT date AS d, SUM(clicks) AS value FROM mkt_daily GROUP BY date'
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["orders"]'::jsonb THEN
                p->>'PostgreSql'='SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM orders GROUP BY CAST(created_at AS date)'
              WHEN p->>'EntityId'<>'ORG' AND p->'Dependencies'='["tickets"]'::jsonb THEN
                p->>'PostgreSql'=format('SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tickets WHERE team_id = %L GROUP BY CAST(created_at AS date)',p->>'EntityId')
              WHEN p->>'EntityId'<>'ORG' AND p->'Dependencies'='["tasks"]'::jsonb THEN
                p->>'PostgreSql'=format('SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tasks WHERE team_id = %L GROUP BY CAST(created_at AS date)',p->>'EntityId')
              ELSE false END,false)
        $body$;
        REVOKE ALL ON FUNCTION kpi.valid_native_definition(jsonb) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.valid_native_definition(jsonb) TO orgpilot_api,orgpilot_worker;
        CREATE VIEW kpi.product_management_bases AS
          SELECT d.*, encode(sha256(convert_to('product-native-v1:'||d."Id",'UTF8')),'hex')::varchar(64) AS "ReceiptId",
              NULL::varchar(64) AS "OriginalDefinitionId",NULL::varchar(64) AS "OriginalReceiptId"
          FROM kpi.definitions d WHERE kpi.valid_native_definition(to_jsonb(d))
          UNION ALL
          SELECT d.*, encode(sha256(convert_to('product-metadata-v1:'||d."Id"||':'||e."ReceiptId",'UTF8')),'hex')::varchar(64),
              b."Id",e."ReceiptId"
          FROM kpi.definitions b JOIN kpi.eligible_versions e ON e."DefinitionId"=b."Id"
          JOIN kpi.definitions d ON d."KpiId"=b."KpiId" AND d."EntityId"=b."EntityId"
            AND (to_jsonb(d)-'Id'-'Target'-'Warn'-'Crit'-'EscalateAfterDays') =
                (to_jsonb(b)-'Id'-'Target'-'Warn'-'Crit'-'EscalateAfterDays');
        CREATE VIEW kpi.product_threshold_bases AS
          SELECT d.*,e."ReceiptId" FROM kpi.definitions d JOIN kpi.eligible_versions e ON e."DefinitionId"=d."Id"
          UNION
          SELECT d.*,b."ReceiptId" FROM kpi.definitions d JOIN kpi.product_management_bases b ON b."Id"=d."Id";
        CREATE VIEW kpi.product_threshold_derivations AS
          SELECT b."Id" AS "BaseDefinitionId",b."ReceiptId" AS "BaseReceiptId",
            v."Id" AS "DefinitionId",v."KpiId",v."EntityId",v."Target",v."Warn"
          FROM kpi.product_threshold_bases b JOIN kpi.definitions v ON v."KpiId"=b."KpiId" AND v."EntityId"=b."EntityId"
            AND v."Id"<>b."Id" AND (to_jsonb(b)-'Id'-'ReceiptId'-'Target'-'Warn')=(to_jsonb(v)-'Id'-'Target'-'Warn')
          WHERE v."Target" IS DISTINCT FROM b."Target" OR v."Warn" IS DISTINCT FROM b."Warn";
        REVOKE ALL ON kpi.product_management_bases,kpi.product_threshold_bases,kpi.product_threshold_derivations FROM PUBLIC;
        GRANT SELECT ON kpi.product_management_bases,kpi.product_threshold_bases,kpi.product_threshold_derivations TO orgpilot_api,orgpilot_worker;
        CREATE FUNCTION kpi.register_managed_definition(p_base text,p_receipt text,p_payload text)
        RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $body$
        DECLARE p jsonb; b kpi.definitions%ROWTYPE; n kpi.definitions%ROWTYPE; next_id text;
        BEGIN
          IF p_payload IS NULL OR octet_length(p_payload)>1048576 THEN
            RAISE EXCEPTION 'Invalid managed definition payload' USING ERRCODE='22023';
          END IF;
          p:=p_payload::jsonb; n:=jsonb_populate_record(NULL::kpi.definitions,p);
          IF p IS DISTINCT FROM to_jsonb(n) OR n."Id" IS DISTINCT FROM '' OR
             n."Direction" IS NULL OR n."Direction" NOT IN (1,-1) OR
             n."EscalateAfterDays" IS NULL OR n."EscalateAfterDays" NOT BETWEEN 0 AND 3650 OR
             (n."Warn" IS NULL)<>(n."Crit" IS NULL) OR
             (n."Warn" IS NOT NULL AND n."Crit" IS NOT NULL AND n."Direction"*(n."Warn"-n."Crit")<0) OR
             (n."Target" IS NOT NULL AND n."Warn" IS NOT NULL AND n."Direction"*(n."Target"-n."Warn")<0) THEN
            RAISE EXCEPTION 'Invalid managed KPI metadata' USING ERRCODE='22023';
          END IF;
          IF p_base IS NOT NULL THEN
            SELECT d.* INTO b FROM kpi.definitions d WHERE d."Id"=p_base AND EXISTS(
              SELECT 1 FROM kpi.product_threshold_bases e WHERE e."Id"=p_base AND e."ReceiptId"=p_receipt);
            IF NOT FOUND OR b."KpiId" IS DISTINCT FROM n."KpiId" OR b."EntityId" IS DISTINCT FROM n."EntityId" THEN
              RAISE EXCEPTION 'Exact eligible management base required' USING ERRCODE='22023';
            END IF;
          END IF;
          IF p_base IS NULL OR b."DictionaryHash"='product-native-v1' THEN
            IF NOT kpi.valid_native_definition(p) THEN
              RAISE EXCEPTION 'SQL is outside the native aggregate grammar' USING ERRCODE='22023';
            END IF;
          ELSE
            IF (p-'Id'-'Target'-'Warn'-'Crit'-'EscalateAfterDays') IS DISTINCT FROM
               (to_jsonb(b)-'Id'-'Target'-'Warn'-'Crit'-'EscalateAfterDays') THEN
              RAISE EXCEPTION 'Certified calculation metadata must be preserved' USING ERRCODE='22023';
            END IF;
          END IF;
          next_id:=encode(sha256(convert_to(p_payload,'UTF8')),'hex'); n."Id":=next_id;
          INSERT INTO kpi.definitions SELECT (n).* ON CONFLICT ("Id") DO NOTHING;
          IF NOT EXISTS(SELECT 1 FROM kpi.definitions d WHERE d."Id"=next_id AND to_jsonb(d)=to_jsonb(n)) THEN
            RAISE EXCEPTION 'Managed definition identity mismatch' USING ERRCODE='22023';
          END IF;
          RETURN next_id;
        END $body$;
        REVOKE ALL ON FUNCTION kpi.register_managed_definition(text,text,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.register_managed_definition(text,text,text) TO orgpilot_api;
        CREATE OR REPLACE FUNCTION kpi.register_operational_threshold(p_base text, p_receipt text, p_payload text)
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
                SELECT 1 FROM kpi.product_threshold_bases e
                WHERE e."Id" = p_base AND e."ReceiptId" = p_receipt);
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
        CREATE OR REPLACE FUNCTION kpi.read_scoped_report_definition(requested_query text)
        RETURNS TABLE (definition_id text, kpi_id text, scope_id text, name_fa text, unit text,
            direction integer, rule text, target numeric, warn numeric, crit numeric,
            display_precision integer, dependencies text[])
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT d."Id"::text, d."KpiId"::text, d."EntityId"::text, d."Name"::text,
                d."Unit"::text, d."Direction", d."Rule", d."Target", d."Warn", d."Crit",
                d."Precision", d."Dependencies"
            FROM kpi.query_runs q
            JOIN kpi.definitions d ON d."Id" = q."DefinitionId"
            JOIN snapshots.snapshots s ON s."Id" = q."SnapshotId"
            WHERE q."Id" = requested_query
                AND q."KpiId" = d."KpiId" AND q."Unit" = d."Unit"
                AND q."Precision" IS NOT DISTINCT FROM d."Precision"
                AND scoped_evidence.has_grant(q."SnapshotId", 'metrics', 'monitor-performance', d."EntityId")
                AND (EXISTS (SELECT 1 FROM kpi.eligible_versions e WHERE e."DefinitionId" = d."Id")
                    OR EXISTS (
                        SELECT 1 FROM kpi.product_management_bases b
                        CROSS JOIN LATERAL jsonb_array_elements(s."Payload" -> 'Versions' -> 'ActiveConfiguration' -> 'KpiVersions') a
                        JOIN jsonb_array_elements(s."Payload" -> 'Versions' -> 'KpiVersions') v ON v = a
                        WHERE b."Id" = d."Id" AND a->>'DefinitionId' = d."Id"
                            AND a->'ThresholdProof'->>'CertifiedDefinitionId' = b."Id"
                            AND a->'ThresholdProof'->>'CertifiedReceiptId' = b."ReceiptId"
                            AND a->'ThresholdProof'->>'EntityId' = d."EntityId")
                    OR EXISTS (
                        SELECT 1
                        FROM jsonb_array_elements(s."Payload" -> 'Versions' -> 'ActiveConfiguration' -> 'KpiVersions') a
                        JOIN kpi.product_threshold_derivations proof ON proof."DefinitionId" = d."Id"
                            AND proof."KpiId" = d."KpiId" AND proof."EntityId" = d."EntityId"
                            AND proof."BaseDefinitionId" = a->'ThresholdProof'->>'CertifiedDefinitionId'
                            AND proof."BaseReceiptId" = a->'ThresholdProof'->>'CertifiedReceiptId'
                            AND proof."EntityId" = a->'ThresholdProof'->>'EntityId'
                        JOIN jsonb_array_elements(s."Payload" -> 'Versions' -> 'KpiVersions') v ON v = a
                        WHERE a->>'DefinitionId' = d."Id" AND a->>'KpiId' = d."KpiId"))
                AND EXISTS (
                    SELECT 1 FROM jsonb_array_elements(s."Payload" -> 'Versions' -> 'KpiVersions') v
                    WHERE v ->> 'DefinitionId' = d."Id" AND v ->> 'KpiId' = d."KpiId")
        $body$;
        REVOKE ALL ON FUNCTION kpi.read_scoped_report_definition(text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.read_scoped_report_definition(text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE OR REPLACE FUNCTION kpi.read_scoped_report_definition(requested_query text)
        RETURNS TABLE (definition_id text, kpi_id text, scope_id text, name_fa text, unit text,
            direction integer, rule text, target numeric, warn numeric, crit numeric,
            display_precision integer, dependencies text[])
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT d."Id"::text, d."KpiId"::text, d."EntityId"::text, d."Name"::text,
                d."Unit"::text, d."Direction", d."Rule", d."Target", d."Warn", d."Crit",
                d."Precision", d."Dependencies"
            FROM kpi.query_runs q
            JOIN kpi.definitions d ON d."Id" = q."DefinitionId"
            JOIN snapshots.snapshots s ON s."Id" = q."SnapshotId"
            WHERE q."Id" = requested_query
                AND q."KpiId" = d."KpiId" AND q."Unit" = d."Unit"
                AND q."Precision" IS NOT DISTINCT FROM d."Precision"
                AND scoped_evidence.has_grant(q."SnapshotId", 'metrics', 'monitor-performance', d."EntityId")
                AND (EXISTS (SELECT 1 FROM kpi.eligible_versions e WHERE e."DefinitionId" = d."Id")
                    OR EXISTS (
                        SELECT 1
                        FROM jsonb_array_elements(s."Payload" -> 'Versions' -> 'ActiveConfiguration' -> 'KpiVersions') a
                        JOIN kpi.operational_threshold_derivations proof ON proof."DefinitionId" = d."Id"
                            AND proof."KpiId" = d."KpiId" AND proof."EntityId" = d."EntityId"
                            AND proof."BaseDefinitionId" = a->'ThresholdProof'->>'CertifiedDefinitionId'
                            AND proof."BaseReceiptId" = a->'ThresholdProof'->>'CertifiedReceiptId'
                            AND proof."EntityId" = a->'ThresholdProof'->>'EntityId'
                        JOIN jsonb_array_elements(s."Payload" -> 'Versions' -> 'KpiVersions') v ON v = a
                        WHERE a->>'DefinitionId' = d."Id" AND a->>'KpiId' = d."KpiId"))
                AND EXISTS (
                    SELECT 1 FROM jsonb_array_elements(s."Payload" -> 'Versions' -> 'KpiVersions') v
                    WHERE v ->> 'DefinitionId' = d."Id" AND v ->> 'KpiId' = d."KpiId")
        $body$;
        REVOKE ALL ON FUNCTION kpi.read_scoped_report_definition(text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.read_scoped_report_definition(text) TO orgpilot_api;
        CREATE OR REPLACE FUNCTION kpi.register_operational_threshold(p_base text, p_receipt text, p_payload text)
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
        DROP FUNCTION kpi.register_managed_definition(text,text,text);
        DROP VIEW kpi.product_threshold_derivations;
        DROP VIEW kpi.product_threshold_bases;
        DROP VIEW kpi.product_management_bases;
        DROP FUNCTION kpi.valid_native_definition(jsonb);
        """);
}
