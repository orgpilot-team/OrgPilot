using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Migrations;

[DbContext(typeof(AgentJobDbContext))]
[Migration("20261207160000_ConversationStorage")]
public sealed class ConversationStorage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE agent_jobs.conversation_sessions (
            session_id text NOT NULL CHECK (length(session_id) BETWEEN 1 AND 500),
            manager_id text NOT NULL CHECK (length(manager_id) BETWEEN 1 AND 500),
            scope_id text NOT NULL CHECK (length(scope_id) BETWEEN 1 AND 500),
            scope_fingerprint text NOT NULL CHECK (length(scope_fingerprint) BETWEEN 1 AND 500),
            organization_version text NOT NULL CHECK (length(organization_version) BETWEEN 1 AND 500),
            policy_version text NOT NULL CHECK (length(policy_version) BETWEEN 1 AND 500),
            created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            PRIMARY KEY (session_id, manager_id, scope_id, scope_fingerprint, organization_version, policy_version)
        );
        CREATE TABLE agent_jobs.conversation_turns (
            session_id text NOT NULL,
            manager_id text NOT NULL,
            scope_id text NOT NULL,
            scope_fingerprint text NOT NULL,
            organization_version text NOT NULL,
            policy_version text NOT NULL,
            turn_id text NOT NULL CHECK (length(turn_id) BETWEEN 1 AND 500),
            ordinal bigint NOT NULL CHECK (ordinal > 0),
            validation_receipt_ref text NOT NULL CHECK (length(validation_receipt_ref) BETWEEN 1 AND 500),
            role text NOT NULL CHECK (role IN ('manager','assistant')),
            content text NOT NULL CHECK (length(content) BETWEEN 1 AND 16000),
            recorded_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            PRIMARY KEY (session_id, manager_id, scope_id, scope_fingerprint, organization_version, policy_version, turn_id),
            UNIQUE (session_id, manager_id, scope_id, scope_fingerprint, organization_version, policy_version, ordinal),
            FOREIGN KEY (session_id, manager_id, scope_id, scope_fingerprint, organization_version, policy_version)
                REFERENCES agent_jobs.conversation_sessions
                (session_id, manager_id, scope_id, scope_fingerprint, organization_version, policy_version)
        );
        -- Storage-only increment: neither Runtime nor API gets table access.
        -- Open only fenced functions once the accepted-turn receipt binding is implemented.
        REVOKE ALL ON agent_jobs.conversation_sessions, agent_jobs.conversation_turns
            FROM PUBLIC, orgpilot_agent_runtime, orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE agent_jobs.conversation_turns, agent_jobs.conversation_sessions;
        """);
}
