#!/usr/bin/env bash
set -euo pipefail
source deploy/ci/common.sh
load_env

# Only the disposable GitHub-hosted test installation is touched. Reuse the
# genuine approved organization; use clearly synthetic eligible KPI metadata and an
# internal report without numbers or published content. Never claim real analytics.
# The preceding HTTP checks exercise the completely empty analytical state.
product exec -T postgresql psql -X -q -v ON_ERROR_STOP=1 -U orgpilot_admin -d orgpilot <<'SQL'
BEGIN;
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM scoped_evidence.projections)
        OR EXISTS (SELECT 1 FROM agent_jobs.jobs)
        OR (SELECT count(*) FROM configuration.first_install WHERE completed_at IS NOT NULL) <> 1
        OR (SELECT count(*) FROM configuration.candidates) <> 1
        OR (SELECT count(*) FROM configuration.approvals) <> 1 THEN
        RAISE EXCEPTION 'HTTP admission fixture requires a completed empty disposable installation';
    END IF;
END $$;
INSERT INTO scoped_evidence.projections
    (snapshot_id, policy_version, organization_version, cutoff, organization, content_hash)
SELECT 'http-command-fixture', 'manager-read-projections-v1', c."Id",
    date '2026-11-30', c."PayloadJson"::jsonb, 'synthetic-http-admission-fixture'
FROM configuration.first_install f JOIN configuration.candidates c ON c."Id"=f.candidate_id
WHERE f.completed_at IS NOT NULL;
-- This fixture tests HTTP transport and domain lifecycle, not KPI parity.
-- Two synthetic definitions/receipts have the exact expected SQL digest, using
-- the same persisted shape as ExtendedEvidenceChecks. No business points exist.
INSERT INTO snapshots.snapshots ("Id","ReportDay","Payload","TraceId")
VALUES ('http-command-fixture',1,'{}'::jsonb,repeat('1',32));
INSERT INTO kpi.definitions
    ("Id","KpiId","EntityId","Name","Unit","Direction","Rule","Target","Warn","Crit",
    "EscalateAfterDays","Owner","ReferenceSql","PostgreSql","Dependencies","Window","DictionaryHash","Precision")
SELECT CASE WHEN v.key='HTTP_TARGET' THEN encode(sha256(convert_to(
    format('{"Id":"","KpiId":"HTTP_TARGET","EntityId":"ORG","Name":"HTTP_TARGET","Unit":"count","Direction":1,"Rule":"threshold","Target":20,"Warn":18,"Crit":15,"EscalateAfterDays":0,"Dimension":null,"Owner":%s,"Precision":0,"ReferenceSql":"SELECT 1","PostgreSql":"SELECT 1","Dependencies":["http-fixture"],"Window":0,"DictionaryHash":"%s"}',
        to_json(f.manager_id)::text,repeat('a',64)),'UTF8')),'hex')
    ELSE 'http-def-'||v.key END,v.key,'ORG',v.key,'count',v.direction,'threshold',20,18,15,0,
    f.manager_id,'SELECT 1','SELECT 1',ARRAY['http-fixture'],0,repeat('a',64),0
FROM configuration.first_install f
CROSS JOIN (VALUES ('HTTP_TARGET',1),('HTTP_GUARD',-1)) v(key,direction);
INSERT INTO kpi.parity_receipts
    ("Id","DefinitionId","TraceId","SnapshotId","ProjectionHash","ReferenceSqlHash","PostgreSqlHash",
    "ReferenceCount","ProductCount","Passed","Differences","ReferenceResultHash","ProductResultHash")
SELECT 'http-parity-'||d."KpiId",d."Id",repeat('1',32),'http-command-fixture','fixture',
    encode(sha256(convert_to('"SELECT 1"','UTF8')),'hex'),
    encode(sha256(convert_to('"SELECT 1"','UTF8')),'hex'),1,1,true,ARRAY[]::text[],'fixture','fixture'
FROM kpi.definitions d WHERE d."KpiId" IN ('HTTP_TARGET','HTTP_GUARD');
INSERT INTO configuration.candidates
    ("Id","CommandId","EffectiveDay","Kind","Key","SubmittedDay","ActorId","PayloadJson","TraceId")
SELECT 'http-config-'||d."KpiId",'http-config:'||d."KpiId",2,0,d."KpiId",1,f.manager_id,
    json_build_object('KpiId',d."KpiId",'DefinitionVersion',d."Id",
        'ParityReceiptId','http-parity-'||d."KpiId")::text,repeat('1',32)
FROM kpi.definitions d CROSS JOIN configuration.first_install f
WHERE d."KpiId" IN ('HTTP_TARGET','HTTP_GUARD');
INSERT INTO configuration.approvals ("CandidateId","ApprovedDay","ActorId","ValidationReference","TraceId")
SELECT c."Id",1,c."ActorId",'http-fixture-validation',repeat('1',32)
FROM configuration.candidates c WHERE c."CommandId" LIKE 'http-config:%';
INSERT INTO report_evidence.daily_results
    ("Id","SnapshotId","PolicyVersion","ReportDay","Cutoff","ContentHash","TraceId")
VALUES ('http-command-fixture','http-command-fixture','manager-read-projections-v1',1,date '2026-11-30',
    'fixture',repeat('1',32));
INSERT INTO report_evidence.internal_reports
    ("ResultId","ManagerId","ScopeId","OrganizationVersion","ReportId","EvidenceId","Candidate","Evidence","TraceId")
SELECT 'http-command-fixture',f.manager_id,'ORG',f.candidate_id,'http-internal-report','http-report-evidence',
    jsonb_build_object('Id','http-internal-report','EvidenceId','http-report-evidence','Scope',v.scope,
        'Numbers','[]'::jsonb,'Items',jsonb_build_array(
            jsonb_build_object('EpisodeIds',jsonb_build_array('http-close-episode','http-refer-episode')))),
    jsonb_build_object('Id','http-report-evidence','SnapshotId','http-command-fixture','Scope',v.scope,
        'Versions',jsonb_build_object('Organization',f.candidate_id),'QueryIds','[]'::jsonb,
        'WorkflowObservationIds','[]'::jsonb,'Signals',jsonb_build_array(
            jsonb_build_object('EpisodeId','http-close-episode','Condition',jsonb_build_object('ScopeId','ORG')),
            jsonb_build_object('EpisodeId','http-refer-episode','Condition',jsonb_build_object('ScopeId','ORG')),
            jsonb_build_object('EpisodeId','http-unselected-episode','Condition',jsonb_build_object('ScopeId','ORG')))),
    repeat('1',32)
FROM configuration.first_install f CROSS JOIN LATERAL
    (SELECT jsonb_build_object('ManagerId',f.manager_id,'EntityId','ORG','OrganizationVersion',f.candidate_id) scope) v;
COMMIT;
SQL
