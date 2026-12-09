using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261209230000_NativePreviewAndCatalog")]
public sealed class NativePreviewAndCatalog : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE OR REPLACE FUNCTION kpi.valid_native_definition(p jsonb) RETURNS boolean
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
                p->>'PostgreSql' IN ('SELECT date AS d, SUM(clicks) AS value FROM mkt_daily GROUP BY date', 'SELECT date AS d, SUM(impressions) AS value FROM mkt_daily GROUP BY date', 'SELECT date AS d, SUM(leads) AS value FROM mkt_daily GROUP BY date', 'SELECT date AS d, SUM(spend_toman) AS value FROM mkt_daily GROUP BY date')
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["orders"]'::jsonb THEN
                p->>'PostgreSql'='SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM orders GROUP BY CAST(created_at AS date)'
              WHEN p->>'EntityId'<>'ORG' AND p->'Dependencies'='["tickets"]'::jsonb THEN
                p->>'PostgreSql'=format('SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tickets WHERE team_id = %L GROUP BY CAST(created_at AS date)',p->>'EntityId')
              WHEN p->>'EntityId'<>'ORG' AND p->'Dependencies'='["tasks"]'::jsonb THEN
                p->>'PostgreSql'=format('SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tasks WHERE team_id = %L GROUP BY CAST(created_at AS date)',p->>'EntityId')
              ELSE false END,false)
        $body$;
        -- No dynamic SQL, raw row delivery or additional table grants. Only the
        -- exact fixed aggregate shapes and an existing transaction-scoped metrics grant.
        CREATE FUNCTION kpi.preview_native_daily(p_snapshot text,p_scope text,p_sql text,p_from date,p_to date)
        RETURNS TABLE (period date,value numeric)
        LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $body$
        DECLARE cutoff date;
        BEGIN
            SELECT p.cutoff INTO cutoff FROM scoped_evidence.projections p
                JOIN snapshots.snapshots s ON s."Id"=p.snapshot_id WHERE p.snapshot_id=p_snapshot;
            IF cutoff IS NULL OR p_from IS NULL OR p_to IS NULL OR p_from>p_to OR p_to>cutoff OR p_to-p_from>30 OR
                p_scope !~ '^[A-Za-z0-9_-]{1,64}$' OR NOT scoped_evidence.has_grant(p_snapshot,'metrics','monitor-performance',p_scope) THEN
                RETURN;
            END IF;
            IF p_scope = 'ORG' AND p_sql = 'SELECT date AS d, SUM(sessions) AS value FROM web_sessions GROUP BY date' THEN
                -- The complete canonical row (not just the measured column) defines key equality.
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.web_sessions r ON r."BatchId" = link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT (payload->>'date')::date, sum((payload->>'sessions')::numeric) FROM unique_facts
                WHERE (payload->>'date')::date BETWEEN p_from AND p_to
                    
                    AND NOT EXISTS (SELECT 1 FROM records GROUP BY key HAVING count(DISTINCT payload)>1)
                    AND NOT EXISTS (
                        SELECT 1 FROM snapshots.batch_refs link JOIN intake.batches b ON b."Id"=link."BatchId"
                        CROSS JOIN LATERAL jsonb_array_elements(b."Payload"->'Issues') issue
                        WHERE link."SnapshotId"=p_snapshot AND issue->>'Source'='web_sessions'
                            AND issue->>'Type' IN ('missing','invalid')
                            AND (issue->>'EffectiveDate' IS NULL OR (issue->>'EffectiveDate')::date BETWEEN p_from AND p_to))
                GROUP BY 1 ORDER BY 1;
                RETURN;
            END IF;
            IF p_scope = 'ORG' AND p_sql = 'SELECT date AS d, SUM(clicks) AS value FROM mkt_daily GROUP BY date' THEN
                -- The complete canonical row (not just the measured column) defines key equality.
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.mkt_daily r ON r."BatchId" = link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT (payload->>'date')::date, sum((payload->>'clicks')::numeric) FROM unique_facts
                WHERE (payload->>'date')::date BETWEEN p_from AND p_to
                    
                    AND NOT EXISTS (SELECT 1 FROM records GROUP BY key HAVING count(DISTINCT payload)>1)
                    AND NOT EXISTS (
                        SELECT 1 FROM snapshots.batch_refs link JOIN intake.batches b ON b."Id"=link."BatchId"
                        CROSS JOIN LATERAL jsonb_array_elements(b."Payload"->'Issues') issue
                        WHERE link."SnapshotId"=p_snapshot AND issue->>'Source'='mkt_daily'
                            AND issue->>'Type' IN ('missing','invalid')
                            AND (issue->>'EffectiveDate' IS NULL OR (issue->>'EffectiveDate')::date BETWEEN p_from AND p_to))
                GROUP BY 1 ORDER BY 1;
                RETURN;
            END IF;
            IF p_scope = 'ORG' AND p_sql = 'SELECT date AS d, SUM(impressions) AS value FROM mkt_daily GROUP BY date' THEN
                -- The complete canonical row (not just the measured column) defines key equality.
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.mkt_daily r ON r."BatchId" = link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT (payload->>'date')::date, sum((payload->>'impressions')::numeric) FROM unique_facts
                WHERE (payload->>'date')::date BETWEEN p_from AND p_to
                    
                    AND NOT EXISTS (SELECT 1 FROM records GROUP BY key HAVING count(DISTINCT payload)>1)
                    AND NOT EXISTS (
                        SELECT 1 FROM snapshots.batch_refs link JOIN intake.batches b ON b."Id"=link."BatchId"
                        CROSS JOIN LATERAL jsonb_array_elements(b."Payload"->'Issues') issue
                        WHERE link."SnapshotId"=p_snapshot AND issue->>'Source'='mkt_daily'
                            AND issue->>'Type' IN ('missing','invalid')
                            AND (issue->>'EffectiveDate' IS NULL OR (issue->>'EffectiveDate')::date BETWEEN p_from AND p_to))
                GROUP BY 1 ORDER BY 1;
                RETURN;
            END IF;
            IF p_scope = 'ORG' AND p_sql = 'SELECT date AS d, SUM(leads) AS value FROM mkt_daily GROUP BY date' THEN
                -- The complete canonical row (not just the measured column) defines key equality.
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.mkt_daily r ON r."BatchId" = link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT (payload->>'date')::date, sum((payload->>'leads')::numeric) FROM unique_facts
                WHERE (payload->>'date')::date BETWEEN p_from AND p_to
                    
                    AND NOT EXISTS (SELECT 1 FROM records GROUP BY key HAVING count(DISTINCT payload)>1)
                    AND NOT EXISTS (
                        SELECT 1 FROM snapshots.batch_refs link JOIN intake.batches b ON b."Id"=link."BatchId"
                        CROSS JOIN LATERAL jsonb_array_elements(b."Payload"->'Issues') issue
                        WHERE link."SnapshotId"=p_snapshot AND issue->>'Source'='mkt_daily'
                            AND issue->>'Type' IN ('missing','invalid')
                            AND (issue->>'EffectiveDate' IS NULL OR (issue->>'EffectiveDate')::date BETWEEN p_from AND p_to))
                GROUP BY 1 ORDER BY 1;
                RETURN;
            END IF;
            IF p_scope = 'ORG' AND p_sql = 'SELECT date AS d, SUM(spend_toman) AS value FROM mkt_daily GROUP BY date' THEN
                -- The complete canonical row (not just the measured column) defines key equality.
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.mkt_daily r ON r."BatchId" = link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT (payload->>'date')::date, sum((payload->>'spend_toman')::numeric) FROM unique_facts
                WHERE (payload->>'date')::date BETWEEN p_from AND p_to
                    
                    AND NOT EXISTS (SELECT 1 FROM records GROUP BY key HAVING count(DISTINCT payload)>1)
                    AND NOT EXISTS (
                        SELECT 1 FROM snapshots.batch_refs link JOIN intake.batches b ON b."Id"=link."BatchId"
                        CROSS JOIN LATERAL jsonb_array_elements(b."Payload"->'Issues') issue
                        WHERE link."SnapshotId"=p_snapshot AND issue->>'Source'='mkt_daily'
                            AND issue->>'Type' IN ('missing','invalid')
                            AND (issue->>'EffectiveDate' IS NULL OR (issue->>'EffectiveDate')::date BETWEEN p_from AND p_to))
                GROUP BY 1 ORDER BY 1;
                RETURN;
            END IF;
            IF p_scope = 'ORG' AND p_sql = 'SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM orders GROUP BY CAST(created_at AS date)' THEN
                -- The complete canonical row (not just the measured column) defines key equality.
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.orders r ON r."BatchId" = link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT ((payload->>'created_at')::timestamp)::date, count(*)::numeric FROM unique_facts
                WHERE ((payload->>'created_at')::timestamp)::date BETWEEN p_from AND p_to
                    
                    AND NOT EXISTS (SELECT 1 FROM records GROUP BY key HAVING count(DISTINCT payload)>1)
                    AND NOT EXISTS (
                        SELECT 1 FROM snapshots.batch_refs link JOIN intake.batches b ON b."Id"=link."BatchId"
                        CROSS JOIN LATERAL jsonb_array_elements(b."Payload"->'Issues') issue
                        WHERE link."SnapshotId"=p_snapshot AND issue->>'Source'='orders'
                            AND issue->>'Type' IN ('missing','invalid')
                            AND (issue->>'EffectiveDate' IS NULL OR (issue->>'EffectiveDate')::date BETWEEN p_from AND p_to))
                GROUP BY 1 ORDER BY 1;
                RETURN;
            END IF;
            IF p_scope <> 'ORG' AND p_sql = format('SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tickets WHERE team_id = %L GROUP BY CAST(created_at AS date)', p_scope) THEN
                -- The complete canonical row (not just the measured column) defines key equality.
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.tickets r ON r."BatchId" = link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT ((payload->>'created_at')::timestamp)::date, count(*)::numeric FROM unique_facts
                WHERE ((payload->>'created_at')::timestamp)::date BETWEEN p_from AND p_to
                    AND payload->>'team_id'=p_scope
                    AND NOT EXISTS (SELECT 1 FROM records GROUP BY key HAVING count(DISTINCT payload)>1)
                    AND NOT EXISTS (
                        SELECT 1 FROM snapshots.batch_refs link JOIN intake.batches b ON b."Id"=link."BatchId"
                        CROSS JOIN LATERAL jsonb_array_elements(b."Payload"->'Issues') issue
                        WHERE link."SnapshotId"=p_snapshot AND issue->>'Source'='tickets'
                            AND issue->>'Type' IN ('missing','invalid')
                            AND (issue->>'EffectiveDate' IS NULL OR (issue->>'EffectiveDate')::date BETWEEN p_from AND p_to))
                GROUP BY 1 ORDER BY 1;
                RETURN;
            END IF;
            IF p_scope <> 'ORG' AND p_sql = format('SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tasks WHERE team_id = %L GROUP BY CAST(created_at AS date)', p_scope) THEN
                -- The complete canonical row (not just the measured column) defines key equality.
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.tasks r ON r."BatchId" = link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT ((payload->>'created_at')::timestamp)::date, count(*)::numeric FROM unique_facts
                WHERE ((payload->>'created_at')::timestamp)::date BETWEEN p_from AND p_to
                    AND payload->>'team_id'=p_scope
                    AND NOT EXISTS (SELECT 1 FROM records GROUP BY key HAVING count(DISTINCT payload)>1)
                    AND NOT EXISTS (
                        SELECT 1 FROM snapshots.batch_refs link JOIN intake.batches b ON b."Id"=link."BatchId"
                        CROSS JOIN LATERAL jsonb_array_elements(b."Payload"->'Issues') issue
                        WHERE link."SnapshotId"=p_snapshot AND issue->>'Source'='tasks'
                            AND issue->>'Type' IN ('missing','invalid')
                            AND (issue->>'EffectiveDate' IS NULL OR (issue->>'EffectiveDate')::date BETWEEN p_from AND p_to))
                GROUP BY 1 ORDER BY 1;
                RETURN;
            END IF;
            RAISE EXCEPTION 'Unsupported native aggregate' USING ERRCODE='22023';
        END $body$;
        REVOKE ALL ON FUNCTION kpi.preview_native_daily(text,text,text,date,date) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.preview_native_daily(text,text,text,date,date) TO orgpilot_api;

        CREATE FUNCTION kpi.read_scoped_native_catalog(p_snapshot text,p_scope text,p_after text,p_limit int)
        RETURNS TABLE(kpi_id text,definition_id text,name_fa text,unit text,display_precision int,
            target numeric,warn numeric,crit numeric)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $body$
            SELECT d."KpiId",d."Id"::text,d."Name",d."Unit",d."Precision",d."Target",d."Warn",d."Crit"
            FROM snapshots.snapshots s JOIN scoped_evidence.projections p ON p.snapshot_id=s."Id"
            CROSS JOIN LATERAL jsonb_array_elements(s."Payload"->'Versions'->'KpiVersions') v
            JOIN kpi.definitions d ON d."Id"=v->>'DefinitionId' AND d."KpiId"=v->>'KpiId'
            WHERE s."Id"=p_snapshot AND d."EntityId"=p_scope AND kpi.valid_native_definition(to_jsonb(d))
                AND scoped_evidence.has_grant(p_snapshot,'metrics','monitor-performance',p_scope)
                AND coalesce((v->>'Disabled')::boolean,false)=false
                AND EXISTS (
                    SELECT 1 FROM jsonb_array_elements(s."Payload"->'Versions'->'ActiveConfiguration'->'KpiVersions') a
                    JOIN kpi.product_threshold_bases b ON b."Id"=a->'ThresholdProof'->>'CertifiedDefinitionId'
                        AND b."ReceiptId"=a->'ThresholdProof'->>'CertifiedReceiptId'
                        AND b."EntityId"=p_scope AND b."KpiId"=d."KpiId"
                    WHERE a=v AND a->'ThresholdProof'->>'EntityId'=p_scope
                        AND (b."Id"=d."Id" OR EXISTS (
                            SELECT 1 FROM kpi.product_threshold_derivations x
                            WHERE x."BaseDefinitionId"=b."Id" AND x."BaseReceiptId"=b."ReceiptId"
                                AND x."DefinitionId"=d."Id" AND x."EntityId"=p_scope)))
                AND (p_after IS NULL OR d."KpiId" COLLATE "C">p_after COLLATE "C")
                AND p_limit BETWEEN 1 AND 11
            ORDER BY d."KpiId" COLLATE "C" LIMIT greatest(0,least(coalesce(p_limit,0),11))
        $body$;
        REVOKE ALL ON FUNCTION kpi.read_scoped_native_catalog(text,text,text,int) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.read_scoped_native_catalog(text,text,text,int) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION kpi.read_scoped_native_catalog(text,text,text,int);
        DROP FUNCTION kpi.preview_native_daily(text,text,text,date,date);
        CREATE OR REPLACE FUNCTION kpi.valid_native_definition(p jsonb) RETURNS boolean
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
        """);
}
