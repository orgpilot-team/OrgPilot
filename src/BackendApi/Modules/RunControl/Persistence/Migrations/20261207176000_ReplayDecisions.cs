using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.RunControl.Migrations;

[DbContext(typeof(ReplayDbContext))]
[Migration("20261207176000_ReplayDecisions")]
public sealed class ReplayDecisions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE run_control.replay_decision_history (
            replay_id text NOT NULL,
            input_id text NOT NULL,
            decision_id uuid NOT NULL,
            business_day int NOT NULL CHECK(business_day>0),
            grant_hash text NOT NULL,
            state jsonb NOT NULL CHECK(jsonb_typeof(state)='object'),
            PRIMARY KEY(replay_id,input_id,business_day)
        );
        CREATE TABLE run_control.replay_effect_assessments (
            replay_id text NOT NULL,
            assessment_id text NOT NULL,
            decision_id uuid NOT NULL,
            scope_id text NOT NULL,
            execution_ref text NOT NULL,
            snapshot_id text NOT NULL,
            evaluated_through date NOT NULL,
            status text NOT NULL CHECK(status IN ('too_early','insufficient_data','not_isolatable','improved','worsened','no_change')),
            assessment jsonb NOT NULL CHECK(jsonb_typeof(assessment)='object'),
            PRIMARY KEY(replay_id,assessment_id)
        );
        REVOKE ALL ON run_control.replay_decision_history,run_control.replay_effect_assessments FROM PUBLIC;
        GRANT SELECT,INSERT ON run_control.replay_decision_history TO orgpilot_api;
        GRANT SELECT ON run_control.replay_decision_history TO orgpilot_worker;
        GRANT SELECT,INSERT ON run_control.replay_effect_assessments TO orgpilot_worker;
        """);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE run_control.replay_effect_assessments,run_control.replay_decision_history;
        """);
}
