using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261210000000_ExpandedNativeRegistry")]
public sealed class ExpandedNativeRegistry : Migration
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
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["orders"]'::jsonb AND p->>'PostgreSql'='SELECT CAST(created_at AS date) AS d, SUM(items) AS value FROM orders GROUP BY CAST(created_at AS date)' THEN true
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["orders"]'::jsonb AND p->>'PostgreSql'='SELECT CAST(created_at AS date) AS d, SUM(order_value_toman) AS value FROM orders GROUP BY CAST(created_at AS date)' THEN true
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["orders"]'::jsonb AND p->>'PostgreSql'='SELECT CAST(created_at AS date) AS d, AVG(order_value_toman) AS value FROM orders GROUP BY CAST(created_at AS date)' THEN true
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["orders"]'::jsonb AND p->>'PostgreSql'='SELECT CAST(created_at AS date) AS d, MIN(order_value_toman) AS value FROM orders GROUP BY CAST(created_at AS date)' THEN true
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["orders"]'::jsonb AND p->>'PostgreSql'='SELECT CAST(created_at AS date) AS d, MAX(order_value_toman) AS value FROM orders GROUP BY CAST(created_at AS date)' THEN true
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["web_sessions"]'::jsonb AND p->>'PostgreSql'='SELECT date AS d, AVG(sessions) AS value FROM web_sessions GROUP BY date' THEN true
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["mkt_daily"]'::jsonb AND p->>'PostgreSql'='SELECT date AS d, AVG(clicks) AS value FROM mkt_daily GROUP BY date' THEN true
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["mkt_daily"]'::jsonb AND p->>'PostgreSql'='SELECT date AS d, AVG(spend_toman) AS value FROM mkt_daily GROUP BY date' THEN true
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["crm_leads"]'::jsonb AND p->>'PostgreSql'='SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM crm_leads GROUP BY CAST(created_at AS date)' THEN true
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["crm_lead_events"]'::jsonb AND p->>'PostgreSql'='SELECT CAST(at AS date) AS d, SUM(contract_value_toman) AS value FROM crm_lead_events GROUP BY CAST(at AS date)' THEN true
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["order_events"]'::jsonb AND p->>'PostgreSql'='SELECT CAST(at AS date) AS d, SUM(amount_toman) AS value FROM order_events GROUP BY CAST(at AS date)' THEN true
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["csat"]'::jsonb AND p->>'PostgreSql'='SELECT CAST(answered_at AS date) AS d, AVG(score) AS value FROM csat GROUP BY CAST(answered_at AS date)' THEN true
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["tickets"]'::jsonb AND p->>'PostgreSql'='SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tickets GROUP BY CAST(created_at AS date)' THEN true
              WHEN p->>'EntityId'='ORG' AND p->'Dependencies'='["tasks"]'::jsonb AND p->>'PostgreSql'='SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tasks GROUP BY CAST(created_at AS date)' THEN true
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
        CREATE OR REPLACE VIEW kpi.product_management_bases AS
          SELECT d.*, encode(sha256(convert_to('product-native-v1:'||d."Id",'UTF8')),'hex')::varchar(64) AS "ReceiptId",
              NULL::varchar(64) AS "OriginalDefinitionId",NULL::varchar(64) AS "OriginalReceiptId"
          FROM kpi.definitions d WHERE kpi.valid_native_definition(to_jsonb(d))
          UNION ALL
          SELECT d.*, encode(sha256(convert_to('product-metadata-v1:'||d."Id"||':'||e."ReceiptId",'UTF8')),'hex')::varchar(64),
              b."Id",e."ReceiptId"
          FROM kpi.definitions b JOIN kpi.eligible_versions e ON e."DefinitionId"=b."Id"
          JOIN kpi.definitions d ON d."KpiId"=b."KpiId" AND d."EntityId"=b."EntityId"
            AND (to_jsonb(d)-'Id'-'Target'-'Warn'-'Crit'-'EscalateAfterDays'-'Owner') =
                (to_jsonb(b)-'Id'-'Target'-'Warn'-'Crit'-'EscalateAfterDays'-'Owner');
        CREATE OR REPLACE FUNCTION kpi.register_managed_definition(p_base text,p_receipt text,p_payload text)
        RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $body$
        DECLARE p jsonb; b kpi.definitions%ROWTYPE; n kpi.definitions%ROWTYPE; next_id text;
        BEGIN
          IF p_payload IS NULL OR octet_length(p_payload)>1048576 THEN
            RAISE EXCEPTION 'Invalid managed definition payload' USING ERRCODE='22023';
          END IF;
          p:=p_payload::jsonb; n:=jsonb_populate_record(NULL::kpi.definitions,p);
          IF p IS DISTINCT FROM to_jsonb(n) OR n."Id" IS DISTINCT FROM '' OR
             n."Owner" IS NULL OR n."Owner" !~ '^[A-Za-z0-9_-]{1,64}
             n."EscalateAfterDays" IS NULL OR n."EscalateAfterDays" NOT BETWEEN 0 AND 3650 OR
             (n."Warn" IS NULL)<>(n."Crit" IS NULL) OR
             (n."Warn" IS NOT NULL AND n."Crit" IS NOT NULL AND n."Direction"*(n."Warn"-n."Crit")<0) OR
             (n."Target" IS NOT NULL AND n."Warn" IS NOT NULL AND n."Direction"*(n."Target"-n."Warn")<0) THEN
            RAISE EXCEPTION 'Invalid managed KPI metadata' USING ERRCODE='22023';
          END IF;
          IF p_base IS NOT NULL THEN
            SELECT d.* INTO b FROM kpi.definitions d WHERE d."Id"=p_base AND EXISTS(
              SELECT 1 FROM kpi.product_threshold_bases e WHERE e."Id"=p_base AND e."ReceiptId"=p_receipt);
            IF NOT FOUND OR b."KpiId" IS DISTINCT FROM n."KpiId" OR (b."DictionaryHash"<>'product-native-v1' AND b."EntityId" IS DISTINCT FROM n."EntityId") THEN
              RAISE EXCEPTION 'Exact eligible management base required' USING ERRCODE='22023';
            END IF;
          END IF;
          IF p_base IS NULL OR b."DictionaryHash"='product-native-v1' THEN
            IF NOT kpi.valid_native_definition(p) THEN
              RAISE EXCEPTION 'SQL is outside the native aggregate grammar' USING ERRCODE='22023';
            END IF;
          ELSE
            IF (p-'Id'-'Target'-'Warn'-'Crit'-'EscalateAfterDays'-'Owner') IS DISTINCT FROM
               (to_jsonb(b)-'Id'-'Target'-'Warn'-'Crit'-'EscalateAfterDays'-'Owner') THEN
              RAISE EXCEPTION 'Certified calculation metadata must be preserved' USING ERRCODE='22023';
            END IF;
          END IF;
          next_id:=encode(sha256(convert_to(p_payload,'UTF8')),'hex'); n."Id":=next_id;
          INSERT INTO kpi.definitions SELECT (n).* ON CONFLICT ("Id") DO NOTHING;
          IF NOT EXISTS(SELECT 1 FROM kpi.definitions d WHERE d."Id"=next_id AND to_jsonb(d)=to_jsonb(n)) THEN
            RAISE EXCEPTION 'Managed definition identity mismatch' USING ERRCODE='22023';
          END IF;
          RETURN next_id;
        END $body$; OR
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
            IF NOT FOUND OR b."KpiId" IS DISTINCT FROM n."KpiId" OR (b."DictionaryHash"<>'product-native-v1' AND b."EntityId" IS DISTINCT FROM n."EntityId") THEN
              RAISE EXCEPTION 'Exact eligible management base required' USING ERRCODE='22023';
            END IF;
          END IF;
          IF p_base IS NULL OR b."DictionaryHash"='product-native-v1' THEN
            IF NOT kpi.valid_native_definition(p) THEN
              RAISE EXCEPTION 'SQL is outside the native aggregate grammar' USING ERRCODE='22023';
            END IF;
          ELSE
            IF (p-'Id'-'Target'-'Warn'-'Crit'-'EscalateAfterDays'-'Owner') IS DISTINCT FROM
               (to_jsonb(b)-'Id'-'Target'-'Warn'-'Crit'-'EscalateAfterDays'-'Owner') THEN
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
        CREATE OR REPLACE FUNCTION kpi.preview_native_daily(p_snapshot text,p_scope text,p_sql text,p_from date,p_to date)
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
            IF p_scope = 'ORG' AND p_sql = 'SELECT CAST(created_at AS date) AS d, SUM(items) AS value FROM orders GROUP BY CAST(created_at AS date)' THEN
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.orders r ON r."BatchId"=link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT ((payload->>'created_at')::timestamp)::date, sum((payload->>'items')::numeric) FROM unique_facts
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
            IF p_scope = 'ORG' AND p_sql = 'SELECT CAST(created_at AS date) AS d, SUM(order_value_toman) AS value FROM orders GROUP BY CAST(created_at AS date)' THEN
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.orders r ON r."BatchId"=link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT ((payload->>'created_at')::timestamp)::date, sum((payload->>'order_value_toman')::numeric) FROM unique_facts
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
            IF p_scope = 'ORG' AND p_sql = 'SELECT CAST(created_at AS date) AS d, AVG(order_value_toman) AS value FROM orders GROUP BY CAST(created_at AS date)' THEN
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.orders r ON r."BatchId"=link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT ((payload->>'created_at')::timestamp)::date, avg((payload->>'order_value_toman')::numeric) FROM unique_facts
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
            IF p_scope = 'ORG' AND p_sql = 'SELECT CAST(created_at AS date) AS d, MIN(order_value_toman) AS value FROM orders GROUP BY CAST(created_at AS date)' THEN
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.orders r ON r."BatchId"=link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT ((payload->>'created_at')::timestamp)::date, min((payload->>'order_value_toman')::numeric) FROM unique_facts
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
            IF p_scope = 'ORG' AND p_sql = 'SELECT CAST(created_at AS date) AS d, MAX(order_value_toman) AS value FROM orders GROUP BY CAST(created_at AS date)' THEN
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.orders r ON r."BatchId"=link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT ((payload->>'created_at')::timestamp)::date, max((payload->>'order_value_toman')::numeric) FROM unique_facts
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
            IF p_scope = 'ORG' AND p_sql = 'SELECT date AS d, AVG(sessions) AS value FROM web_sessions GROUP BY date' THEN
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.web_sessions r ON r."BatchId"=link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT (payload->>'date')::date, avg((payload->>'sessions')::numeric) FROM unique_facts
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
            IF p_scope = 'ORG' AND p_sql = 'SELECT date AS d, AVG(clicks) AS value FROM mkt_daily GROUP BY date' THEN
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.mkt_daily r ON r."BatchId"=link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT (payload->>'date')::date, avg((payload->>'clicks')::numeric) FROM unique_facts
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
            IF p_scope = 'ORG' AND p_sql = 'SELECT date AS d, AVG(spend_toman) AS value FROM mkt_daily GROUP BY date' THEN
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.mkt_daily r ON r."BatchId"=link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT (payload->>'date')::date, avg((payload->>'spend_toman')::numeric) FROM unique_facts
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
            IF p_scope = 'ORG' AND p_sql = 'SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM crm_leads GROUP BY CAST(created_at AS date)' THEN
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.crm_leads r ON r."BatchId"=link."BatchId"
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
                        WHERE link."SnapshotId"=p_snapshot AND issue->>'Source'='crm_leads'
                            AND issue->>'Type' IN ('missing','invalid')
                            AND (issue->>'EffectiveDate' IS NULL OR (issue->>'EffectiveDate')::date BETWEEN p_from AND p_to))
                GROUP BY 1 ORDER BY 1;
                RETURN;
            END IF;
            IF p_scope = 'ORG' AND p_sql = 'SELECT CAST(at AS date) AS d, SUM(contract_value_toman) AS value FROM crm_lead_events GROUP BY CAST(at AS date)' THEN
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.crm_lead_events r ON r."BatchId"=link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT ((payload->>'at')::timestamp)::date, sum((payload->>'contract_value_toman')::numeric) FROM unique_facts
                WHERE ((payload->>'at')::timestamp)::date BETWEEN p_from AND p_to
                    AND NOT EXISTS (SELECT 1 FROM records GROUP BY key HAVING count(DISTINCT payload)>1)
                    AND NOT EXISTS (
                        SELECT 1 FROM snapshots.batch_refs link JOIN intake.batches b ON b."Id"=link."BatchId"
                        CROSS JOIN LATERAL jsonb_array_elements(b."Payload"->'Issues') issue
                        WHERE link."SnapshotId"=p_snapshot AND issue->>'Source'='crm_lead_events'
                            AND issue->>'Type' IN ('missing','invalid')
                            AND (issue->>'EffectiveDate' IS NULL OR (issue->>'EffectiveDate')::date BETWEEN p_from AND p_to))
                GROUP BY 1 ORDER BY 1;
                RETURN;
            END IF;
            IF p_scope = 'ORG' AND p_sql = 'SELECT CAST(at AS date) AS d, SUM(amount_toman) AS value FROM order_events GROUP BY CAST(at AS date)' THEN
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.order_events r ON r."BatchId"=link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT ((payload->>'at')::timestamp)::date, sum((payload->>'amount_toman')::numeric) FROM unique_facts
                WHERE ((payload->>'at')::timestamp)::date BETWEEN p_from AND p_to
                    AND NOT EXISTS (SELECT 1 FROM records GROUP BY key HAVING count(DISTINCT payload)>1)
                    AND NOT EXISTS (
                        SELECT 1 FROM snapshots.batch_refs link JOIN intake.batches b ON b."Id"=link."BatchId"
                        CROSS JOIN LATERAL jsonb_array_elements(b."Payload"->'Issues') issue
                        WHERE link."SnapshotId"=p_snapshot AND issue->>'Source'='order_events'
                            AND issue->>'Type' IN ('missing','invalid')
                            AND (issue->>'EffectiveDate' IS NULL OR (issue->>'EffectiveDate')::date BETWEEN p_from AND p_to))
                GROUP BY 1 ORDER BY 1;
                RETURN;
            END IF;
            IF p_scope = 'ORG' AND p_sql = 'SELECT CAST(answered_at AS date) AS d, AVG(score) AS value FROM csat GROUP BY CAST(answered_at AS date)' THEN
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.csat r ON r."BatchId"=link."BatchId"
                    WHERE link."SnapshotId"=p_snapshot AND r."EffectiveDate"<=cutoff
                ), unique_facts AS (
                    SELECT key, min(payload::text)::jsonb AS payload FROM records
                    GROUP BY key HAVING count(DISTINCT payload)=1
                )
                SELECT ((payload->>'answered_at')::timestamp)::date, avg((payload->>'score')::numeric) FROM unique_facts
                WHERE ((payload->>'answered_at')::timestamp)::date BETWEEN p_from AND p_to
                    AND NOT EXISTS (SELECT 1 FROM records GROUP BY key HAVING count(DISTINCT payload)>1)
                    AND NOT EXISTS (
                        SELECT 1 FROM snapshots.batch_refs link JOIN intake.batches b ON b."Id"=link."BatchId"
                        CROSS JOIN LATERAL jsonb_array_elements(b."Payload"->'Issues') issue
                        WHERE link."SnapshotId"=p_snapshot AND issue->>'Source'='csat'
                            AND issue->>'Type' IN ('missing','invalid')
                            AND (issue->>'EffectiveDate' IS NULL OR (issue->>'EffectiveDate')::date BETWEEN p_from AND p_to))
                GROUP BY 1 ORDER BY 1;
                RETURN;
            END IF;
            IF p_scope = 'ORG' AND p_sql = 'SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tickets GROUP BY CAST(created_at AS date)' THEN
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.tickets r ON r."BatchId"=link."BatchId"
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
                        WHERE link."SnapshotId"=p_snapshot AND issue->>'Source'='tickets'
                            AND issue->>'Type' IN ('missing','invalid')
                            AND (issue->>'EffectiveDate' IS NULL OR (issue->>'EffectiveDate')::date BETWEEN p_from AND p_to))
                GROUP BY 1 ORDER BY 1;
                RETURN;
            END IF;
            IF p_scope = 'ORG' AND p_sql = 'SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tasks GROUP BY CAST(created_at AS date)' THEN
                RETURN QUERY
                WITH records AS MATERIALIZED (
                    SELECT r."Key" AS key,
                        to_jsonb(r) - ARRAY['BatchId','RecordNumber','Key','EffectiveDate','SchemaVersion','ArchiveSha256','ArchiveSize'] AS payload
                    FROM snapshots.batch_refs link JOIN intake.tasks r ON r."BatchId"=link."BatchId"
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
                        WHERE link."SnapshotId"=p_snapshot AND issue->>'Source'='tasks'
                            AND issue->>'Type' IN ('missing','invalid')
                            AND (issue->>'EffectiveDate' IS NULL OR (issue->>'EffectiveDate')::date BETWEEN p_from AND p_to))
                GROUP BY 1 ORDER BY 1;
                RETURN;
            END IF;
            RAISE EXCEPTION 'Unsupported native aggregate' USING ERRCODE='22023';
        END $body$;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $body$ BEGIN
            IF EXISTS (SELECT 1 FROM kpi.definitions d WHERE d."DictionaryHash"='product-native-v1'
                AND (d."PostgreSql" IN ('SELECT CAST(created_at AS date) AS d, SUM(items) AS value FROM orders GROUP BY CAST(created_at AS date)','SELECT CAST(created_at AS date) AS d, SUM(order_value_toman) AS value FROM orders GROUP BY CAST(created_at AS date)','SELECT CAST(created_at AS date) AS d, AVG(order_value_toman) AS value FROM orders GROUP BY CAST(created_at AS date)','SELECT CAST(created_at AS date) AS d, MIN(order_value_toman) AS value FROM orders GROUP BY CAST(created_at AS date)','SELECT CAST(created_at AS date) AS d, MAX(order_value_toman) AS value FROM orders GROUP BY CAST(created_at AS date)','SELECT date AS d, AVG(sessions) AS value FROM web_sessions GROUP BY date','SELECT date AS d, AVG(clicks) AS value FROM mkt_daily GROUP BY date','SELECT date AS d, AVG(spend_toman) AS value FROM mkt_daily GROUP BY date','SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM crm_leads GROUP BY CAST(created_at AS date)','SELECT CAST(at AS date) AS d, SUM(contract_value_toman) AS value FROM crm_lead_events GROUP BY CAST(at AS date)','SELECT CAST(at AS date) AS d, SUM(amount_toman) AS value FROM order_events GROUP BY CAST(at AS date)','SELECT CAST(answered_at AS date) AS d, AVG(score) AS value FROM csat GROUP BY CAST(answered_at AS date)','SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tickets GROUP BY CAST(created_at AS date)','SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tasks GROUP BY CAST(created_at AS date)')
                    OR EXISTS (SELECT 1 FROM kpi.definitions b WHERE b."KpiId"=d."KpiId" AND b."EntityId"<>d."EntityId"))) THEN
                RAISE EXCEPTION 'Expanded registry history prevents destructive downgrade';
            END IF;
        END $body$;
        CREATE OR REPLACE FUNCTION kpi.preview_native_daily(p_snapshot text,p_scope text,p_sql text,p_from date,p_to date)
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
        CREATE OR REPLACE FUNCTION kpi.register_managed_definition(p_base text,p_receipt text,p_payload text)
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
        CREATE OR REPLACE VIEW kpi.product_management_bases AS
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
        """);
}
