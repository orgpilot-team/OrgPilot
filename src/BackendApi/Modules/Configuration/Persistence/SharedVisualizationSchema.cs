namespace OrgPilot.BackendApi.Modules.Configuration;

internal static class SharedVisualizationSchema
{
    internal const string EffectiveDayConstraint = """
        ("Kind" = 3 AND "SubmittedDay" >= 1 AND "EffectiveDay" = "SubmittedDay" AND "CommandId" LIKE 'product:visualization:%') OR ("Kind" <> 3 AND (("SubmittedDay" >= 1 AND "EffectiveDay" = "SubmittedDay" + 1 AND "CommandId" <> 'bootstrap:initial-organization') OR ("SubmittedDay" = 0 AND "EffectiveDay" = 1 AND "Kind" = 1 AND "Key" = 'ORG' AND "CommandId" = 'bootstrap:initial-organization')))
        """;
}
