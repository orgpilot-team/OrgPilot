using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Antiforgery;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;

namespace OrgPilot.BackendApi.Modules.Configuration;

// Exact decimal strings on the wire: the browser need not round a KPI threshold through
// IEEE-754. Both nullable fields are explicit; omission must not remove a threshold.
internal sealed record ThresholdPreviewCommand(Guid CommandId, string KpiId, string EntityId,
    string CurrentDefinitionId, [property: JsonRequired] string? Target, [property: JsonRequired] string? Warn);
internal sealed record ThresholdConfirmationCommand(string CandidateId, bool Confirmed);
internal sealed record ThresholdPreviewView(string CandidateId, string KpiId, string EntityId,
    string CurrentDefinitionId, string DefinitionId, string? PreviousTarget, string? PreviousWarn,
    string? Target, string? Warn, string? Crit, int Direction, int EffectiveDay, string OrganizationVersion);

internal static class ProductThresholdEndpoints
{
    internal static void MapProductThreshold(this RouteGroupBuilder accounts)
    {
        var group = accounts.MapGroup("/configuration/threshold")
            .RequireAuthorization(policy => policy.AddAuthenticationSchemes(ProductLogin.SessionScheme)
                .RequireAuthenticatedUser());
        group.MapPost("/preview", (ThresholdPreviewCommand request, HttpContext http, IAntiforgery antiforgery,
            ProductThresholdService service, CancellationToken cancellationToken) =>
            ProductPriorityEndpoints.WriteAsync(http, antiforgery, async login =>
            {
                var preview = await service.PreviewAsync(login, new(request.CommandId, request.KpiId,
                    request.EntityId, request.CurrentDefinitionId, Parse(request.Target), Parse(request.Warn)),
                    cancellationToken);
                return Results.Ok(new ThresholdPreviewView(preview.CandidateId, preview.KpiId, preview.EntityId,
                    preview.CurrentDefinitionId, preview.DefinitionId, Format(preview.PreviousTarget),
                    Format(preview.PreviousWarn), Format(preview.Target), Format(preview.Warn), Format(preview.Crit),
                    preview.Direction, preview.EffectiveDay, preview.OrganizationVersion));
            })).WithName("PreviewKpiThreshold").Produces<ThresholdPreviewView>()
            .Produces(400).Produces(401).Produces(403).Produces<ProductCommandError>(409);
        group.MapPost("/confirm", (ThresholdConfirmationCommand request, HttpContext http, IAntiforgery antiforgery,
            ProductThresholdService service, CancellationToken cancellationToken) =>
            ProductPriorityEndpoints.WriteAsync(http, antiforgery, async login =>
            {
                await service.ConfirmAsync(login, new(request.CandidateId, request.Confirmed), cancellationToken);
                return Results.NoContent();
            })).WithName("ConfirmKpiThreshold").Produces(204).Produces(400).Produces(401)
            .Produces(403).Produces<ProductCommandError>(409);
    }

    internal static decimal? Parse(string? value)
    {
        if (value is null)
        {
            return null;
        }

        // Limit to the exact range of decimal's guaranteed significant precision.
        // Exponents, separators, whitespace and inputs that would round are refused.
        if (value.Length > 32 || !System.Text.RegularExpressions.Regex.IsMatch(value,
                @"^-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?$") ||
            value.Count(char.IsAsciiDigit) > 28 ||
            !decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var parsed))
        {
            throw new ArgumentException("Threshold must be an exact decimal string.");
        }

        return parsed;
    }

    internal static string? Format(decimal? value) => value?.ToString(CultureInfo.InvariantCulture);
}
