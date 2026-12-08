using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction.Migrations;

[DbContext(typeof(DecisionFollowUpDbContext))]
[Migration("20261207150000_SignalDispositions")]
public sealed class SignalDispositionsMigration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE decision_follow_up.signal_dispositions (
            command_id uuid PRIMARY KEY,
            episode_id text NOT NULL CHECK (length(episode_id) BETWEEN 1 AND 500),
            scope_id text NOT NULL CHECK (length(scope_id) > 0),
            organization_version text NOT NULL CHECK (length(organization_version) > 0),
            actor_id text NOT NULL CHECK (length(actor_id) > 0),
            action text NOT NULL CHECK (action IN ('Close', 'Refer')),
            recipient_id text,
            recorded_at timestamptz NOT NULL,
            CHECK ((action = 'Close' AND recipient_id IS NULL) OR
                   (action = 'Refer' AND recipient_id IS NOT NULL AND length(recipient_id) > 0))
        );
        CREATE INDEX signal_dispositions_by_episode
            ON decision_follow_up.signal_dispositions (episode_id, recorded_at, command_id);
        REVOKE ALL ON decision_follow_up.signal_dispositions FROM PUBLIC;
        GRANT SELECT, INSERT ON decision_follow_up.signal_dispositions TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE decision_follow_up.signal_dispositions;
        """);
}
