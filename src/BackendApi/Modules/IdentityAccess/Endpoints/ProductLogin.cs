using OrgPilot.Foundation.Configuration;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.HttpResults;
using Npgsql;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.BackendApi.Modules.PublicationDelivery;
using OrgPilot.BackendApi.Persistence;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal static class ProductLogin
{
    internal const string SessionOperation = "GetAccountSession";
    internal const string SessionScheme = "OrgPilotSession";
    private const string LoginScheme = "OrgPilotLogin";
    private const string AccountAdmin = "AccountAdministration";
    private const string AccountPath = "/api/account";
    private const string SessionPath = AccountPath + "/session";
    private const string IssuerClaim = "orgpilot:verified-issuer";
    private const string AdminClaim = "orgpilot:account-administrator";
    private const string DisplayNameClaim = "orgpilot:display-name";
    private const string ProviderRoleClaim = "orgpilot_account_roles";

    internal static bool AddProductLogin(this WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration.GetSection("ProductLogin");
        if (!configuration.GetValue<bool>("Enabled"))
        {
            return false;
        }

        var settings = ProductLoginOptions.Read(configuration, builder.Environment.IsDevelopment());
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
        builder.Services.AddSingleton(settings);
        builder.Services.AddScoped(services =>
            new ManagerIdentityStore(services.GetRequiredKeyedService<NpgsqlDataSource>("scoped-evidence")));
        builder.Services.AddScoped<IManagerIdentityResolver>(services => services.GetRequiredService<ManagerIdentityStore>());
        builder.Services.AddHttpClient<KeycloakAccountProvisioner>(client => client.Timeout = TimeSpan.FromSeconds(10));
        builder.Services.AddScoped<FirstInstallStore>();
        builder.Services.AddScoped<FirstInstallProvisioning>();
        builder.Services.AddScoped<FirstInstallAuthorization>();
        builder.Services.AddScoped(services => new FirstInstallAudit(
            services.GetRequiredKeyedService<NpgsqlDataSource>("scoped-evidence")));
        builder.Services.AddScoped<FirstInstallApplication>();
        builder.Services.AddScoped<CurrentConfigurationAuthorization>();
        builder.Services.AddScoped(services => new ProductKpiScopeReader(
            services.GetRequiredKeyedService<NpgsqlDataSource>("scoped-evidence")));
        builder.Services.AddScoped<IProductKpiScopeReader>(services => services.GetRequiredService<ProductKpiScopeReader>());
        builder.Services.AddScoped<IProductConfigurationPersistence>(services =>
            new ProductConfigurationPersistence(services.GetRequiredService<ConfigurationDbContext>(),
                services.GetRequiredKeyedService<NpgsqlDataSource>("scoped-evidence")));
        builder.Services.AddScoped<ProductPriorityService>();
        builder.Services.AddScoped<ProductThresholdService>();
        builder.Services.AddScoped<ProductManagementService>();
        builder.Services.AddScoped<ProductVisualizationService>();
        builder.Services.AddScoped<ProductNativePreviewService>();
        builder.Services.AddScoped(services => new ProductManagementReadService(
            services.GetRequiredService<IProductConfigurationPersistence>(),
            services.GetRequiredService<IConfigurationVersionReader>(),
            services.GetRequiredService<CurrentConfigurationAuthorization>(),
            services.GetRequiredService<IKpiVersionCatalog>(),
            services.GetRequiredService<IManagedKpiRegistry>(),
            services.GetRequiredService<AuditService>(),
            services.GetRequiredService<IConfiguration>(),
            services.GetRequiredService<TimeProvider>()));
        builder.Services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-OrgPilot-Antiforgery";
            options.Cookie.SecurePolicy = settings.CookieSecurity;
        });
        builder.Services.AddAuthentication().AddCookie(SessionScheme, options =>
        {
            options.Cookie.Name = "OrgPilot.Session";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = settings.CookieSecurity;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = TimeSpan.FromHours(2);
            options.SlidingExpiration = false;
            options.ForwardChallenge = null;
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        }).AddOpenIdConnect(LoginScheme, options =>
        {
            options.SignInScheme = SessionScheme;
            options.Authority = settings.Issuer;
            options.ClientId = settings.ClientId;
            options.ClientSecret = settings.ClientSecret;
            options.RequireHttpsMetadata = settings.CookieSecurity == CookieSecurePolicy.Always;
            options.ResponseType = "code";
            options.ResponseMode = "query";
            options.UsePkce = true;
            options.MapInboundClaims = false;
            options.SaveTokens = false;
            options.SignedOutRedirectUri = settings.FrontendOrigin?.AbsoluteUri ?? SessionPath;
            options.NonceCookie.SecurePolicy = settings.CookieSecurity;
            options.CorrelationCookie.SecurePolicy = settings.CookieSecurity;
            options.NonceCookie.SameSite = SameSiteMode.Lax;
            options.CorrelationCookie.SameSite = SameSiteMode.Lax;
            options.Events.OnRedirectToIdentityProvider = context =>
            {
                context.ProtocolMessage.UiLocales = "fa";
                return Task.CompletedTask;
            };
            options.Events.OnTokenValidated = context =>
            {
                var subject = context.Principal?.FindFirst("sub")?.Value;
                var isAdmin = context.Principal?.HasClaim(ProviderRoleClaim, "orgpilot-account-admin") == true;
                if (string.IsNullOrWhiteSpace(subject) || subject.Length > 255 || context.SecurityToken.Issuer != settings.Issuer)
                {
                    context.Fail("The identity provider did not supply a valid account identity.");
                    return Task.CompletedTask;
                }

                var identity = new ClaimsIdentity([
                    new Claim("sub", subject), new Claim(IssuerClaim, settings.Issuer)
                ], SessionScheme);
                if (isAdmin)
                {
                    identity.AddClaim(new Claim(AdminClaim, "true"));
                }

                var displayName = context.Principal?.FindFirst("name")?.Value.Trim();
                if (string.IsNullOrEmpty(displayName))
                {
                    displayName = context.Principal?.FindFirst("preferred_username")?.Value.Trim();
                }
                if (displayName is { Length: > 0 })
                {
                    identity.AddClaim(new Claim(DisplayNameClaim, displayName));
                }

                context.Principal = new ClaimsPrincipal(identity);
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToIdentityProviderForSignOut = context =>
            {
                context.ProtocolMessage.ClientId = settings.ClientId;
                return Task.CompletedTask;
            };
        });
        builder.Services.AddAuthorization(options => options.AddPolicy(AccountAdmin, policy =>
            policy.AddAuthenticationSchemes(SessionScheme).RequireAuthenticatedUser().RequireClaim(AdminClaim, "true")));
        return true;
    }

    internal static void MapProductLogin(this WebApplication app)
    {
        var frontend = app.Services.GetRequiredService<ProductLoginOptions>().FrontendOrigin;
        var loginReturn = frontend is null ? SessionPath : new Uri(frontend, "/dashboard").AbsoluteUri;
        var logoutReturn = frontend?.AbsoluteUri ?? SessionPath;
        var accounts = app.MapGroup(AccountPath);
        accounts.MapDecisionFollowUp();
        accounts.MapManagerQuestions();
        accounts.MapManagerDocuments();
        accounts.MapProductReports();
        accounts.MapProductDashboard();
        accounts.MapProductHome();
        accounts.MapGet("/login", () => Results.Challenge(
            new AuthenticationProperties { RedirectUri = loginReturn }, [LoginScheme]));
        accounts.MapGet("/session", ReadSessionAsync)
            .WithName(SessionOperation)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(policy => policy.AddAuthenticationSchemes(SessionScheme).RequireAuthenticatedUser());
        accounts.MapPost("/logout", async (HttpContext context, IAntiforgery antiforgery) =>
            await antiforgery.IsRequestValidAsync(context)
                ? Results.SignOut(new AuthenticationProperties { RedirectUri = logoutReturn }, [SessionScheme, LoginScheme])
                : Results.BadRequest()).RequireAuthorization(policy =>
            policy.AddAuthenticationSchemes(SessionScheme).RequireAuthenticatedUser());

        accounts.MapGet("/managers", async (HttpContext context, PostgreSqlScopedQuery query,
            CancellationToken cancellationToken) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var projection = await query.ReadLatestProjectionAsync(cancellationToken);
            return projection is null ? Results.Conflict() : Results.Ok(projection.Organization.Managers);
        }).RequireAuthorization(AccountAdmin);

        accounts.MapPost("/managers", CreateManagerAsync).RequireAuthorization(AccountAdmin);
        // Replay and product first-install must not mutate the same installation concurrently.
        if (string.IsNullOrWhiteSpace(app.Configuration["Replay:ControlKey"]))
        {
            accounts.MapGet("/first-install", ReadFirstInstallAccessAsync).RequireAuthorization(AccountAdmin);
            accounts.MapPost("/first-install", ConfirmFirstInstallAsync).RequireAuthorization(AccountAdmin);
            accounts.MapGet("/configuration-access", async (HttpContext context,
                CurrentConfigurationAuthorization authorization, IConfiguration configuration, TimeProvider time,
                CancellationToken cancellationToken) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                var (_, _, day) = ProductBusinessCalendar.Resolve(configuration, time);
                return await authorization.CanManageAsync(ReadLogin(context.User), day, cancellationToken)
                    ? Results.NoContent()
                    : Results.StatusCode(StatusCodes.Status403Forbidden);
            }).WithName("GetConfigurationAccess").Produces(204).Produces(401).Produces(403)
                .RequireAuthorization(policy =>
                policy.AddAuthenticationSchemes(SessionScheme).RequireAuthenticatedUser());
            accounts.MapProductPriority();
            accounts.MapProductThreshold();
            accounts.MapProductManagement();
        }
        accounts.MapGet("/evidence", ReadEvidenceAsync).WithName("GetScopedEvidence")
            .Produces<EvidenceRead>().Produces(401).Produces(403).Produces(409).RequireAuthorization(policy =>
            policy.AddAuthenticationSchemes(SessionScheme).RequireAuthenticatedUser());
        accounts.MapGet("/evidence/source", ReadPinnedSourceAsync).WithName("GetPinnedEvidenceSource")
            .Produces<PinnedEvidenceSource>().Produces(401).Produces(403).RequireAuthorization(policy =>
            policy.AddAuthenticationSchemes(SessionScheme).RequireAuthenticatedUser());
    }

    // A manager may open a pinned input of their own snapshot. The reference name is matched against
    // the snapshot's pinned set, so there is no path, directory or arbitrary object access.
    private static async Task<IResult> ReadPinnedSourceAsync(string reference, HttpContext context,
        PostgreSqlScopedQuery query, AccessPolicy policy, IManagerIdentityResolver identities,
        ArchiveEvidenceService archive, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var login = ReadLogin(context.User);
        var manager = await identities.ResolveAsync(login, cancellationToken);
        var projection = manager is null ? null : await query.ReadLatestProjectionAsync(cancellationToken);
        if (manager is null || projection is null)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (policy.AuthorizeArchive(manager, projection) is not { } grant)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var result = await archive.ReadAsync(grant, reference, cancellationToken);
        return result.Outcome == "available"
            ? Results.Ok(new PinnedEvidenceSource(result.ReferenceName!, result.ContentHash!))
            : Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    private static async Task<Ok<AccountSessionResponse>> ReadSessionAsync(
        HttpContext context, IManagerIdentityResolver identities,
        PostgreSqlScopedQuery query, AccessPolicy policy, IAntiforgery antiforgery, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var manager = await identities.ResolveAsync(ReadLogin(context.User), cancellationToken);
        var projection = manager is null ? null : await query.ReadLatestProjectionAsync(cancellationToken);
        var pageAccess = policy.DescribeProductPageAccess(manager, projection);
        var dashboard = pageAccess.Dashboard;
        return TypedResults.Ok(new AccountSessionResponse(manager?.Id, context.User.HasClaim(AdminClaim, "true"),
            antiforgery.GetAndStoreTokens(context).RequestToken, pageAccess.State, pageAccess.Capabilities,
            dashboard is null ? null : new DashboardSessionResponse(
                dashboard.Role switch
                {
                    ManagementRole.SeniorManager => "seniorManager",
                    ManagementRole.UnitManager => "unitManager",
                    ManagementRole.TeamSupervisor => "teamSupervisor",
                    _ => throw new ArgumentOutOfRangeException(nameof(dashboard.Role))
                },
                dashboard.ManagedScopeType switch
                {
                    ManagedScopeType.Organization => "organization",
                    ManagedScopeType.Unit => "unit",
                    ManagedScopeType.Team => "team",
                    _ => throw new ArgumentOutOfRangeException(nameof(dashboard.ManagedScopeType))
                },
                dashboard.ScopeId,
                dashboard.Snapshot.OrganizationVersion,
                dashboard.Snapshot.PolicyVersion,
                dashboard.Snapshot.Id,
                dashboard.VisibleScopes, dashboard.OrganizationHierarchy?.ManagedLevelId,
                dashboard.OrganizationHierarchy?.PresentationClassification),
            context.User.FindFirst(DisplayNameClaim)?.Value));
    }

    internal sealed record PinnedEvidenceSource(string Reference, string Sha256);

    internal sealed record AccountSessionResponse(string? ManagerId, bool CanManageAccounts, string? AntiforgeryToken,
        string PageAccess, IReadOnlyList<string> Capabilities, DashboardSessionResponse? Dashboard,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        string? DisplayName = null);

    internal sealed record DashboardSessionResponse(string Role, string ManagedScopeType, string ScopeId,
        string OrganizationVersion, string PolicyVersion, string SnapshotId, IReadOnlyList<DashboardScope> VisibleScopes,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        string? ManagedLevelId = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        string? PresentationClassification = null);

    private static async Task<IResult> ReadFirstInstallAccessAsync(HttpContext http,
        FirstInstallAuthorization authorization, FirstInstallStore store, CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (ReadLogin(http.User) is not { } administrator || !await authorization.IsEligibleAsync(administrator, token))
            return Results.StatusCode(403);
        var access = await store.ReadAvailablePlanAsync(administrator, token);
        return access is null ? Results.StatusCode(403) : Results.Ok(access);
    }

    private static async Task<IResult> ConfirmFirstInstallAsync(ConfirmFirstInstallRequest request,
        HttpContext context, IAntiforgery antiforgery, FirstInstallApplication application,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await antiforgery.IsRequestValidAsync(context) || ReadLogin(context.User) is not { } administrator)
        {
            return Results.BadRequest();
        }

        var plan = new FirstInstallPlan(request.OperationId, administrator.Issuer, administrator.Subject,
            request.OrganizationName, request.ManagerName, request.Username);
        var outcome = await application.ConfirmAsync(administrator, plan, request.Confirmed,
            request.TemporaryPassword, cancellationToken);
        return outcome switch
        {
            FirstInstallOutcome.Completed => Results.NoContent(),
            FirstInstallOutcome.Invalid => Results.BadRequest(),
            FirstInstallOutcome.Forbidden => Results.StatusCode(StatusCodes.Status403Forbidden),
            FirstInstallOutcome.Conflict => Results.Conflict(),
            FirstInstallOutcome.RetryRequired => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
            _ => throw new InvalidOperationException("Unknown first-install outcome.")
        };
    }

    internal sealed record ConfirmFirstInstallRequest(Guid OperationId, string OrganizationName, string ManagerName,
        string Username, string TemporaryPassword, bool Confirmed);

    private static async Task<IResult> CreateManagerAsync(CreateManagerAccount request, HttpContext context,
        IAntiforgery antiforgery, PostgreSqlScopedQuery query, ManagerIdentityStore identityStore,
        KeycloakAccountProvisioner provider, CancellationToken cancellationToken)
    {
        if (!await antiforgery.IsRequestValidAsync(context) || ReadLogin(context.User) is not { } administrator ||
            string.IsNullOrWhiteSpace(request.Username) || request.Username.Length > 100 ||
            request.Username.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-')) ||
            request.TemporaryPassword is null || request.TemporaryPassword.Length is < 12 or > 128)
        {
            return Results.BadRequest();
        }

        var projection = await query.ReadLatestProjectionAsync(cancellationToken);
        if (projection is null || !projection.Organization.Managers.Any(manager => manager.Id == request.ManagerId))
        {
            return Results.Conflict();
        }

        var account = await provider.PrepareAsync(request, cancellationToken);
        if (account is null)
        {
            return Results.Conflict();
        }

        var linked = account.Created
            ? await identityStore.BindAsync(account.Login, request.ManagerId, administrator.Subject, cancellationToken)
            : (await identityStore.ResolveAsync(account.Login, cancellationToken))?.Id == request.ManagerId;
        if (!linked)
        {
            return Results.Conflict();
        }

        await provider.EnableAsync(account.Login.Subject, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> ReadEvidenceAsync(EvidenceResource resource, EvidencePurpose purpose, string scopeId,
        string? measure, string? expectedSnapshotId, HttpContext context, PostgreSqlScopedQuery query,
        ScopedEvidenceService evidence, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var projection = await query.ReadLatestProjectionAsync(cancellationToken);
        if (projection is null || expectedSnapshotId is not null && projection.Snapshot.Id != expectedSnapshotId)
        {
            return Results.Conflict();
        }

        return Results.Ok(await evidence.ReadAsync(ReadLogin(context.User),
            projection.Snapshot, new(resource, purpose, scopeId, measure), cancellationToken));
    }

    internal static VerifiedLogin? ReadLogin(ClaimsPrincipal principal) =>
        principal.FindFirst(IssuerClaim)?.Value is { } issuer && principal.FindFirst("sub")?.Value is { } subject
            ? new(issuer, subject)
            : null;

    internal sealed record CreateManagerAccount(string Username, string TemporaryPassword, string ManagerId);
}
