using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

public sealed partial class RelationalIntakeAndKpis
{
    // Keep these shapes fixed so this migration can replay after later source-schema changes.
    private static readonly (string Table, string[] Fields)[] Sources =
    [
        ("orders", ["order_id:text", "created_at:timestamp without time zone", "channel:text", "city:text", "category:text", "items:bigint", "order_value_toman:bigint", "customer_id:text", "campaign_id:text?", "promised_by:timestamp without time zone?"]),
        ("order_events", ["order_id:text", "event:text", "at:timestamp without time zone", "actor_team:text", "amount_toman:bigint?"]),
        ("web_sessions", ["date:date", "channel:text", "sessions:bigint"]),
        ("tickets", ["ticket_id:text", "created_at:timestamp without time zone", "category:text", "team_id:text", "order_id:text?", "channel:text", "text_fa:text"]),
        ("ticket_events", ["ticket_id:text", "event:text", "at:timestamp without time zone", "staff_id:text?"]),
        ("csat", ["ticket_id:text", "answered_at:timestamp without time zone", "score:bigint"]),
        ("crm_leads", ["lead_id:text", "source:text", "created_at:timestamp without time zone"]),
        ("crm_lead_events", ["lead_id:text", "event:text", "at:timestamp without time zone", "contract_value_toman:numeric?"]),
        ("mkt_daily", ["date:date", "source:text", "spend_toman:bigint", "impressions:bigint", "clicks:bigint", "leads:bigint"]),
        ("tasks", ["task_id:text", "team_id:text", "owner_id:text", "created_at:timestamp without time zone", "due_date:date", "title_fa:text", "blocker_fa:text?"]),
        ("task_events", ["task_id:text", "event:text", "at:timestamp without time zone"]),
        ("staff_availability", ["date:date", "staff_id:text", "team_id:text", "status:text"]),
    ];

    private static void MoveCanonicalFacts(MigrationBuilder migrationBuilder)
    {
        foreach (var (table, fields) in Sources)
        {
            var columns = fields.Select(field => field.TrimEnd('?').Split(':', 2)).ToArray();
            var names = string.Join(", ", columns.Select(column => Quote(column[0])));
            var types = columns.Select(column => $"{Quote(column[0])} {column[1]}").ToArray();
            var tableColumns = string.Join(", ", types.Select((type, index) =>
                type + (fields[index].EndsWith('?') ? "" : " NOT NULL")));
            migrationBuilder.Sql($"""
                CREATE TABLE intake.{Quote(table)} (
                    "BatchId" varchar(64) NOT NULL REFERENCES intake.batches ("Id"),
                    "RecordNumber" integer NOT NULL CHECK ("RecordNumber" > 0),
                    "Key" text NOT NULL,
                    "EffectiveDate" date NOT NULL,
                    "SchemaVersion" text NOT NULL,
                    "ArchiveSha256" varchar(64) NOT NULL,
                    "ArchiveSize" bigint NOT NULL CHECK ("ArchiveSize" >= 0),
                    {tableColumns},
                    PRIMARY KEY ("BatchId", "RecordNumber")
                );
                CREATE INDEX ON intake.{Quote(table)} ("EffectiveDate", "Key");
                INSERT INTO intake.{Quote(table)} ("BatchId", "RecordNumber", "Key", "EffectiveDate", "SchemaVersion",
                    "ArchiveSha256", "ArchiveSize", {names})
                SELECT b."Id", f."RecordNumber", f."Key", f."EffectiveDate", f."SchemaVersion",
                    f."Archive"->>'Sha256', (f."Archive"->>'Size')::bigint, v.*
                FROM intake.batches b
                CROSS JOIN LATERAL jsonb_to_recordset(b."Payload"->'Facts') AS f(
                    "Source" text, "RecordNumber" integer, "Key" text, "EffectiveDate" date,
                    "SchemaVersion" text, "Archive" jsonb, "ValuesJson" text)
                CROSS JOIN LATERAL jsonb_to_record(CAST(f."ValuesJson" AS jsonb)) AS v({string.Join(", ", types)})
                WHERE f."Source" = '{table}';
                GRANT SELECT, INSERT ON intake.{Quote(table)} TO orgpilot_worker;
                """);
        }

        var counts = string.Join(" + ", Sources.Select(source => $"(SELECT count(*) FROM intake.{Quote(source.Table)})"));
        migrationBuilder.Sql($"""
            DO $migration$
            BEGIN
                IF (SELECT COALESCE(sum(jsonb_array_length("Payload"->'Facts')), 0) FROM intake.batches) <> {counts}
                THEN
                    RAISE EXCEPTION 'The migration did not preserve all canonical intake records';
                END IF;
            END $migration$;

            UPDATE intake.batches SET "Payload" = "Payload" - 'Facts' - 'Id';
            """);
    }

    private static string Quote(string name) => "\"" + name + "\"";
}
