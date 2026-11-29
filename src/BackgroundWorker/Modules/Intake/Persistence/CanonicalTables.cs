namespace OrgPilot.BackgroundWorker.Modules.Intake;

public sealed record SourceColumn(string Name, string PostgreSqlType, string SqliteType);
public sealed record SourceTable(string Name, IReadOnlyList<SourceColumn> Columns);

internal static class CanonicalTables
{
    internal static IReadOnlyList<SourceTable> Sources
    {
        get;
    } = Array.AsReadOnly<SourceTable>(
    [
        Table("orders", "order_id created_at:t channel city category items:n order_value_toman:n customer_id campaign_id promised_by:t"),
        Table("order_events", "order_id event at:t actor_team amount_toman:n"),
        Table("web_sessions", "date:d channel sessions:n"),
        Table("tickets", "ticket_id created_at:t category team_id order_id channel text_fa"),
        Table("ticket_events", "ticket_id event at:t staff_id"),
        Table("csat", "ticket_id answered_at:t score:n"),
        Table("crm_leads", "lead_id source created_at:t"),
        Table("crm_lead_events", "lead_id event at:t contract_value_toman:n"),
        Table("mkt_daily", "date:d source spend_toman:n impressions:n clicks:n leads:n"),
        Table("tasks", "task_id team_id owner_id created_at:t due_date:d title_fa blocker_fa"),
        Table("task_events", "task_id event at:t"),
        Table("staff_availability", "date:d staff_id team_id status"),
    ]);

    internal static SourceTable Table(string name, string specification) => new(name,
        Array.AsReadOnly(specification.Split(' ').Select(s =>
        {
            var parts = s.Split(':');
            return new SourceColumn(parts[0], parts.ElementAtOrDefault(1) switch
            {
                "n" => "numeric",
                "d" => "date",
                "t" => "timestamp without time zone",
                _ => "text"
            }, parts.ElementAtOrDefault(1) == "n" ? "NUMERIC" : "TEXT");
        }).ToArray()));
}
