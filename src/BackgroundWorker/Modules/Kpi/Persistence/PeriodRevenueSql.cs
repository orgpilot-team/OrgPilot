namespace OrgPilot.BackgroundWorker.Modules.Kpi;

// These queries use the same canonical revenue_daily CTE as the registered daily
// KPI, but deliberately defer conversion to millions and rounding until aggregation.
public static class PeriodRevenueSql
{
    public static string? Resolve(KpiDefinition definition)
    {
        if (definition.Window != KpiWindow.Day || definition.Dimension is not null ||
            !BaselineKpiSql.IsKnown(definition))
        {
            return null;
        }

        return definition.KpiId switch
        {
            "K_ORG_NET_REV" => "SELECT d, (b2c+b2b)::numeric value FROM revenue_daily",
            "K_SAL_B2C_REV" => "SELECT d, b2c::numeric value FROM revenue_daily",
            "K_MKT_REV" => "SELECT d, marketplace::numeric value FROM revenue_daily WHERE marketplace<>0",
            _ => null
        };
    }

    public static decimal ToMillions(decimal toman) =>
        decimal.Round(toman / 1_000_000m, 1, MidpointRounding.AwayFromZero);
}
