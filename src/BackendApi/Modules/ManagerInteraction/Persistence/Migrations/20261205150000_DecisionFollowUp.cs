using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction.Migrations;

[DbContext(typeof(DecisionFollowUpDbContext))]
[Migration("20261205150000_DecisionFollowUp")]
public sealed class DecisionFollowUpMigration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE SCHEMA decision_follow_up;
        CREATE TABLE decision_follow_up.decisions (
            id uuid PRIMARY KEY,
            author_id text NOT NULL,
            affected_scopes text[] NOT NULL CHECK (cardinality(affected_scopes) BETWEEN 1 AND 50),
            assignees text[] NOT NULL DEFAULT '{}',
            revision integer NOT NULL DEFAULT 1 CHECK (revision > 0),
            state jsonb NOT NULL CHECK (jsonb_typeof(state) = 'object'),
            changed_at timestamptz NOT NULL DEFAULT clock_timestamp()
        );
        CREATE INDEX decisions_by_author ON decision_follow_up.decisions (author_id);
        CREATE INDEX decisions_by_scope ON decision_follow_up.decisions USING gin (affected_scopes);
        CREATE INDEX decisions_by_assignee ON decision_follow_up.decisions USING gin (assignees);

        CREATE TABLE decision_follow_up.history (
            decision_id uuid NOT NULL REFERENCES decision_follow_up.decisions(id),
            revision integer NOT NULL CHECK (revision > 0),
            actor_id text NOT NULL,
            operation_id uuid NOT NULL,
            state jsonb NOT NULL CHECK (jsonb_typeof(state) = 'object'),
            recorded_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            PRIMARY KEY (decision_id, revision),
            UNIQUE (decision_id, operation_id)
        );
        REVOKE ALL ON SCHEMA decision_follow_up FROM PUBLIC;
        REVOKE ALL ON ALL TABLES IN SCHEMA decision_follow_up FROM PUBLIC;
        GRANT USAGE ON SCHEMA decision_follow_up TO orgpilot_api;
        GRANT SELECT, INSERT ON decision_follow_up.decisions TO orgpilot_api;
        GRANT UPDATE (revision, assignees, state, changed_at) ON decision_follow_up.decisions TO orgpilot_api;
        GRANT INSERT, SELECT ON decision_follow_up.history TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE decision_follow_up.history, decision_follow_up.decisions;
        DROP SCHEMA decision_follow_up;
        """);
}
