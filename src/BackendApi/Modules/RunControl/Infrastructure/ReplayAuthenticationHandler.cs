using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.RunControl;

internal sealed class ReplayAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder, ReplayControlSignature signature, IWebHostEnvironment environment,
    TimeProvider time) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "EvaluationReplay";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if ((!Request.IsHttps && !environment.IsDevelopment()) || Request.QueryString.HasValue ||
            !Request.Headers.TryGetValue(ReplayControlSignature.Header, out var header) || header.Count != 1 ||
            !signature.Verify(header.ToString(), Request.Method, Request.Path.Value ?? "", time.GetUtcNow()))
        {
            return Task.FromResult(AuthenticateResult.Fail("Replay control signature is invalid."));
        }

        // The scheduler is a service identity with no organization scope of its own. It carries only
        // the replay-control capability; every manager-scoped command it issues is authorized against
        // the pinned scripted grant through AccessPolicy.
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, ReplayPrincipal),
            new Claim(ReplayScopeClaim, ReplayControlScope),
            new Claim(ReplayPurposeClaim, ReplayControlPurpose)
        ], SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }

    internal const string ReplayPrincipal = "evaluation-scheduler";
    internal const string ReplayScopeClaim = "orgpilot:scope";
    internal const string ReplayPurposeClaim = "orgpilot:purpose";
    internal const string ReplayControlScope = "replay-control";
    internal const string ReplayControlPurpose = "operate-replay";
}
