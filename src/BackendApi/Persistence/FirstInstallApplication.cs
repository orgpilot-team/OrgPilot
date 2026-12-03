using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Persistence;

internal enum FirstInstallOutcome { Completed, Invalid, Forbidden, Conflict, RetryRequired }

// The HTTP adapter authenticates the account-administrator role and validates antiforgery.
// The application checks deployment identity, records confirmation before side effects, and
// delegates the durable one-time reservation and recovery to the provisioning workflow.
internal sealed class FirstInstallApplication(FirstInstallAuthorization authorization,
    FirstInstallProvisioning provisioning, FirstInstallAudit audit)
{
    internal async Task<FirstInstallOutcome> ConfirmAsync(VerifiedLogin administrator, FirstInstallPlan plan,
        bool confirmed, string temporaryPassword, CancellationToken cancellationToken)
    {
        if (!plan.IsValid() || administrator.Issuer != plan.Issuer ||
            administrator.Subject != plan.AdministratorSubject)
        {
            return FirstInstallOutcome.Invalid;
        }

        var attempt = Guid.NewGuid();
        var trace = AuditService.CurrentTraceId();
        await audit.AppendAsync(attempt, plan, confirmed, "requested", trace, cancellationToken);
        FirstInstallOutcome outcome;
        try
        {
            if (!confirmed || temporaryPassword is null || temporaryPassword.Length is < 12 or > 128 ||
                temporaryPassword.Any(char.IsControl))
            {
                outcome = FirstInstallOutcome.Invalid;
            }
            else if (!await authorization.IsEligibleAsync(administrator, cancellationToken))
            {
                outcome = FirstInstallOutcome.Forbidden;
            }
            else
            {
                outcome = await provisioning.ResumeAsync(plan, temporaryPassword, cancellationToken)
                    ? FirstInstallOutcome.Completed
                    : FirstInstallOutcome.Conflict;
            }
        }
        catch (HttpRequestException)
        {
            outcome = FirstInstallOutcome.RetryRequired;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            outcome = FirstInstallOutcome.RetryRequired;
        }

        await audit.AppendAsync(attempt, plan, confirmed, outcome switch
        {
            FirstInstallOutcome.Completed => "completed",
            FirstInstallOutcome.Invalid => "invalid",
            FirstInstallOutcome.Forbidden => "forbidden",
            FirstInstallOutcome.Conflict => "conflict",
            FirstInstallOutcome.RetryRequired => "retry_required",
            _ => throw new InvalidOperationException("Unknown first-install outcome.")
        }, trace, cancellationToken);
        return outcome;
    }
}
