using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Npgsql;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.PublicationDelivery;
using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Serialization;
using OrgPilot.ChartPresentation.Validation;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed record ManagerQuestionRequest(string? QuestionId, string? ConversationId,
    string? Text, string? ScopeId, string? Resource, string? Mode, string? Measure, ChartIntent? ChartIntent = null,
    string? ExpectedSnapshotId = null, string? ExpectedHistoricalSnapshotId = null, string? DocumentJobId = null,
    string? ReportVersionRef = null, string? ReportSelectedText = null);

internal sealed record QuestionInput(string QuestionId, string Text, string Mode, string Resource,
    string ScopeId, string? Measure, string Cutoff, QuestionDocumentContext? Document = null,
    ChartIntent? ChartIntent = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] QuestionMetricCatalog? RegisteredMetrics = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReferenceDate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] QuestionReportContext? Report = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool WeeklyReview = false);

internal sealed record QuestionReportContext(string VersionRef, string DataThrough, string Summary,
    IReadOnlyList<string> Findings, string? SelectedText);

internal sealed record QuestionDocumentContext(string JobId, string ReceiptRef, string ValidationReceiptRef,
    IReadOnlyList<string> Fragments);

internal sealed record QuestionStatusView(string State, string? ResultRef, string? ValidationReceiptRef,
    string? FailureCode, JsonElement? Answer,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    PresentationResponse<JsonElement>? Presentation = null);

internal sealed class InteractiveQuestionService(AgentRuntimeGateway gateway, IAgentJobRepository jobs,
    IQuestionStore store, IQuestionEvidencePort query, AccessPolicy policy,
    IConfigurationVersionReader versions, IConfiguration configuration, TimeProvider time,
    ScopedEvidenceService registered, AdHocEvidenceService adHoc, SubmissionSchemas schemas,
    SubmissionExporter exporter, DocumentProcessingRunner documents, ProductReplayContext? replay = null,
    ReportPresentationService? reports = null, ReportEvidenceService? metricEvidence = null)
{
    internal const string JobType = "AnswerManagerQuestion";
    private const string LegacyPromptVersion = "interactive-question-v1";
    internal const string PromptVersion = "interactive-question-v2";
    internal const string ContractVersion = "1.0";

    internal async Task<string> SubmitAsync(DecisionActor actor, ManagerQuestionRequest request,
        CancellationToken cancellationToken)
    {
        var projection = await query.ReadLatestProjectionAsync(cancellationToken);
        if (projection is null || projection.Snapshot.OrganizationVersion != actor.OrganizationVersion ||
            policy.DescribeDashboardAccess(new(actor.Id), projection)?.ScopeId != actor.ScopeId)
        {
            throw new UnauthorizedAccessException("No current authorized evidence projection is available.");
        }

        if (request.ExpectedSnapshotId is not null && request.ExpectedSnapshotId != projection.Snapshot.Id)
            throw new QuestionSnapshotConflictException();

        string? authorityOrganizationVersion = null;
        // A historical product request must name both the current authority fence and
        // the preferred immutable dashboard revision; never fall back to current data.
        if (request.ReportVersionRef is { } reportRef)
        {
            if (!ValidReportRequest(request) || request.ExpectedSnapshotId is null ||
                request.ScopeId != actor.ScopeId || reports is null ||
                await reports.ResolveQuestionVersionAsync(actor.Id, actor.ScopeId, projection, reportRef,
                    cancellationToken) is not { } version ||
                (version.SnapshotId == projection.Snapshot.Id
                    ? request.ExpectedHistoricalSnapshotId is not null
                    : request.ExpectedHistoricalSnapshotId != version.SnapshotId) ||
                await query.ReadProjectionAsync(version.SnapshotId, cancellationToken) is not { } pinned ||
                pinned.Snapshot != new EvidenceSnapshot(version.SnapshotId, version.OrganizationVersion, version.PolicyVersion) ||
                await query.ReadCutoffAsync(projection.Snapshot.Id, cancellationToken) is not { } reportCurrentCutoff ||
                version.DataThrough > reportCurrentCutoff ||
                await query.ReadCutoffAsync(pinned.Snapshot.Id, cancellationToken) != version.DataThrough ||
                await reports.ReadQuestionContextAsync(actor.Id, actor.ScopeId, projection, reportRef,
                    pinned.Snapshot.Id, request.ReportSelectedText, cancellationToken) is null)
            {
                throw new UnauthorizedAccessException("The published report is not available in the authorized scope.");
            }

            projection = pinned;
        }
        else if (request.ReportSelectedText is not null)
        {
            throw new InvalidOperationException("Selected text requires a published report.");
        }
        else if (request.ExpectedHistoricalSnapshotId is { } historicalId)
        {
            if (request.ExpectedSnapshotId is null || request.Resource != "metrics" ||
                !DecisionFollowUpPolicy.HasText(historicalId, 200) ||
                await query.ReadCutoffAsync(projection.Snapshot.Id, cancellationToken) is not { } currentCutoff ||
                await query.ReadCutoffAsync(historicalId, cancellationToken) is not { } cutoff || cutoff > currentCutoff ||
                await query.ReadProjectionAtCutoffAsync(cutoff, cancellationToken) is not { } historical ||
                historical.Snapshot.Id != historicalId)
                throw new QuestionSnapshotConflictException();
            var manager = new AuthenticatedManager(actor.Id);
            var resource = Request("metrics", request.ScopeId ?? actor.ScopeId, request.Measure);
            if (historical.Snapshot.PolicyVersion != projection.Snapshot.PolicyVersion ||
                policy.DescribeDashboardAccess(manager, projection) is not { } currentAccess ||
                policy.DescribeDashboardAccess(manager, historical) is not { } historicalAccess ||
                historicalAccess.ScopeId != currentAccess.ScopeId ||
                historicalAccess.Role != currentAccess.Role ||
                resource is null || policy.Authorize(manager, projection, resource) is null ||
                policy.Authorize(manager, historical, resource) is null)
                throw new UnauthorizedAccessException();
            if (historical.Snapshot.OrganizationVersion != projection.Snapshot.OrganizationVersion)
                authorityOrganizationVersion = projection.Snapshot.OrganizationVersion;
            projection = historical;
        }

        var configurationVersion = replay is not null
            ? (await replay.ReadAsync(cancellationToken))?.Run.Configuration.Version ?? throw new UnauthorizedAccessException()
            : actor.BusinessDay is { } day
            ? (await versions.ResolveAsync(day, cancellationToken)).Version
            : ConfigurationFingerprint.Of(new[] { actor.OrganizationVersion });
        // Operational deadline only. Business evidence remains pinned to the snapshot.
        return await AdmitAsync(new(actor.Id), projection, request, null, configurationVersion,
            time.GetUtcNow().AddMinutes(5), cancellationToken, authorityOrganizationVersion: authorityOrganizationVersion,
            calendarDate: request is { DocumentJobId: null, ChartIntent: null, ReportVersionRef: null,
                Measure: null, Mode: null or "adhoc", Resource: null or "metrics" }
                ? CalendarWeekTargetQuestion.ResolveAnchor(request.Text, actor.Today) : null,
            referenceDate: request.ReportVersionRef is null ? actor.Today :
                (await query.ReadCutoffAsync(projection.Snapshot.Id, cancellationToken))?.AddDays(1));
    }

    // Trusted replay callers can supply the actual run, pinned projection and day deadline.
    // Product HTTP requests cannot choose replay run references or deadlines.
    internal async Task<string> AdmitAsync(AuthenticatedManager actor, EvidenceProjection projection,
        ManagerQuestionRequest request, string? runId, string configurationVersion, DateTimeOffset deadline,
        CancellationToken cancellationToken, string? replayDocumentJobId = null,
        string? authorityOrganizationVersion = null, DateOnly? calendarDate = null, DateOnly? referenceDate = null)
    {
        if (!IsId(request.QuestionId) || !IsId(request.ConversationId) ||
            !DecisionFollowUpPolicy.HasText(request.Text, 4000) || request.Text!.Contains('\0') ||
            string.IsNullOrWhiteSpace(configurationVersion) ||
            projection.Snapshot.PolicyVersion != EvidenceProjectionVersion.Current)
        {
            throw new InvalidOperationException("A question needs a bounded text and valid question and session references.");
        }

        if (policy.DescribeDashboardAccess(actor, projection) is not { } access)
        {
            throw new UnauthorizedAccessException();
        }

        if ((request.ReportVersionRef is not null &&
            (runId is not null || !ValidReportRequest(request) || request.ScopeId != access.ScopeId)) ||
            (request.ReportVersionRef is null && request.ReportSelectedText is not null))
        {
            throw new InvalidOperationException("Invalid published report question context.");
        }

        var mode = request.Mode ?? (request.Measure is null ? "adhoc" : "registered");
        var resource = request.Resource ?? (request.DocumentJobId is null && calendarDate is null &&
            request.Text!.Contains("تصمیم", StringComparison.Ordinal) && request.Text.Contains("اثر", StringComparison.Ordinal)
            ? "decision-effects" : "metrics");
        if (resource == "decision-effects" || calendarDate is not null)
        {
            mode = "registered";
        }
        var scope = request.ScopeId ?? access.ScopeId;
        var measure = request.Measure;
        if (mode is not ("registered" or "adhoc") ||
            !DecisionFollowUpPolicy.HasText(scope, 100) || scope.Contains('\0') ||
            measure is not null && (!DecisionFollowUpPolicy.HasText(measure, 100) || measure.Contains('\0') ||
                mode != "registered" || resource != "metrics"))
        {
            throw new InvalidOperationException("Invalid question scope or query mode.");
        }

        if (resource == "individual-data")
        {
            // Individual performance data is not an approved evidence resource.
            mode = "refused-individual";
            resource = "metrics";
            scope = access.ScopeId;
            measure = null;
        }

        if (replay is not null && configuration.GetValue<bool>("ProductApi:WeeklyReview") && runId is null &&
            access.ScopeId == "U_SUP" && scope == access.ScopeId && mode == "adhoc" && resource == "metrics" &&
            request.DocumentJobId is null && request.ReportVersionRef is null && authorityOrganizationVersion is null &&
            request.ChartIntent is null && WeeklyReview.RequestsSales(request.Text!) &&
            policy.Authorize(actor, projection, new(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, "U_SAL")) is null)
            scope = "U_SAL";

        var requested = Request(resource, scope, measure)
            ?? throw new InvalidOperationException("Unsupported evidence resource.");
        var purpose = Purpose(requested.Resource);
        if (mode != "refused-individual" && policy.Authorize(actor, projection, requested) is null)
        {
            mode = "refused";
            calendarDate = null;
        }

        QuestionDateBounds? unavailablePeriod = null;
        if (runId is null && referenceDate is { } today && mode == "adhoc" && resource == "metrics" &&
            request is { DocumentJobId: null, ChartIntent: null, ReportVersionRef: null } &&
            ExplicitQuestionPeriod.Resolve(request.Text!, today) is { } interval &&
            await query.ReadCutoffAsync(projection.Snapshot.Id, cancellationToken) is { } evidenceCutoff &&
            interval.From > evidenceCutoff)
        {
            unavailablePeriod = interval;
            mode = "registered";
        }

        // The optional intent is an untrusted presentation request, never a scope or query grant.
        // Pin the effective policy together with the intent so retries cannot change its meaning.
        var intent = request.ChartIntent;
        ChartPolicy? chartPolicy = null;
        if (intent is not null && !ValidChartIntent(intent))
        {
            throw new InvalidOperationException("Invalid chart intent.");
        }
        if (intent is not null || (runId is null && mode == "adhoc" && resource == "metrics"))
        {
            chartPolicy = configuration.GetSection("ChartPresentation").Get<ChartPolicy>() ?? new ChartPolicy();
            chartPolicy.Validate();
        }

        var snapshot = projection.Snapshot;
        QuestionDocumentContext? document = null;
        if (request.DocumentJobId is { } productDocumentJobId)
        {
            if (runId is not null || !IsId(productDocumentJobId) || resource != "metrics" ||
                request.Measure is not null || request.Mode is not (null or "adhoc"))
            {
                throw new InvalidOperationException("A product question accepts one validated metric document reference.");
            }
            if (mode != "adhoc" || scope != access.ScopeId ||
                await documents.ReadQuestionReferenceAsync(actor, snapshot, scope, null, productDocumentJobId,
                    cancellationToken) is not { } attached)
            {
                throw new UnauthorizedAccessException();
            }
            document = attached;
        }
        else if (replayDocumentJobId is not null && mode is not ("refused" or "refused-individual"))
        {
            if (runId is null || mode != "adhoc" ||
                await documents.ReadQuestionReferenceAsync(actor, snapshot, access.ScopeId, runId,
                    replayDocumentJobId, cancellationToken) is not { } attached)
            {
                throw new InvalidDataException("A validated replay document in the same manager scope is required.");
            }

            document = attached;
        }

        IReadOnlyList<string> evidenceRefs = document is null ? [] : [document.JobId];
        IReadOnlyList<AgentJobDependency> dependencies = document is null ? [] :
            [new(document.JobId, AgentDependencyKind.RequiresSuccess)];
        if (authorityOrganizationVersion is not null &&
            (runId is not null || resource != "metrics" || mode is not ("registered" or "adhoc")))
            throw new UnauthorizedAccessException();
        var fingerprint = Fingerprint(actor.Id, snapshot, scope, resource, purpose, runId, mode, authorityOrganizationVersion,
            request.ReportVersionRef);
        var context = new TrustedAgentJobContext(actor.Id, resource, purpose, scope, fingerprint,
            snapshot.Id, snapshot.OrganizationVersion, snapshot.PolicyVersion, configurationVersion,
            ContractVersion, LegacyPromptVersion, evidenceRefs, request.QuestionId, request.ConversationId, request.Text,
            mode, measure, runId, intent, chartPolicy, authorityOrganizationVersion, calendarDate,
            QuestionUnavailablePeriod: unavailablePeriod, QuestionReportVersionRef: request.ReportVersionRef,
            QuestionReportSelectedText: request.ReportSelectedText);
        AgentJobRequest Job(TrustedAgentJobContext input) => new(JobType, request.QuestionId!, runId,
            "question/" + ConfigurationFingerprint.Of(input), input, deadline, dependencies);

        if (mode == "adhoc")
        {
            // An identical submission after deployment must keep the original job and prompt version.
            if (await FindCommittedAsync(context) is { } previousId)
                return previousId;

            context = context with { PromptVersion = PromptVersion };
            if (referenceDate is not null && runId is null && resource == "metrics" && document is null)
            {
                if (await FindCommittedAsync(context) is { } previousV2Id)
                    return previousV2Id;

                context = context with { QuestionReferenceDate = referenceDate };
            }
            if (await FindCommittedAsync(context) is { } currentId)
                return currentId;
        }
        else if (unavailablePeriod is not null && await FindCommittedAsync(context) is { } periodId)
        {
            return periodId;
        }

        try
        {
            var committed = await gateway.CommitAsync([Job(context)], cancellationToken);
            return committed.Single();
        }
        catch (PostgresException ex) when ((context.QuestionReferenceDate is not null || unavailablePeriod is not null) &&
            ex.SqlState == PostgresErrorCodes.InvalidParameterValue)
        {
            // A simultaneous submission can have sealed the same request with its original deadline.
            if (await FindCommittedAsync(context) is { } committedId)
                return committedId;
            throw;
        }

        async Task<string?> FindCommittedAsync(TrustedAgentJobContext input)
        {
            var id = AgentRuntimeGateway.GetJobId(Job(input));
            return await store.ReadStatusAsync(id, actor.Id, authorityOrganizationVersion ?? snapshot.OrganizationVersion,
                snapshot.PolicyVersion, cancellationToken) is not null ? id : null;
        }
    }

    internal async Task<QuestionInput?> InputAsync(AgentJobFence fence, CancellationToken cancellationToken)
    {
        var leased = await jobs.ReadLeasedContextAsync(fence, cancellationToken);
        if (leased?.JobType != JobType ||
            await ResolveAsync(leased.Context, cancellationToken) is not { } authorized ||
            await query.ReadCutoffAsync(authorized.Projection.Snapshot.Id, cancellationToken) is not { } cutoff ||
            await jobs.ReadLeasedContextAsync(fence, cancellationToken) is null)
        {
            return null;
        }

        var ctx = leased.Context;
        QuestionMetricCatalog? discovered = null;
        var weekly = IsWeeklyReview(ctx);
        if (!weekly && ctx.QuestionMode == "adhoc" && ctx.Resource == "metrics" &&
            (ctx.PromptVersion == PromptVersion || ctx.QuestionRunId is null) &&
            policy.Authorize(new AuthenticatedManager(ctx.ActorId), authorized.Projection,
                new(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, ctx.ScopeId)) is { } catalogGrant)
        {
            if (ctx.PromptVersion == PromptVersion)
            {
                discovered = await QuestionMetricCatalog.ReadVerifiedAsync(query, catalogGrant, cutoff, cancellationToken);
            }
            if (ctx.QuestionRunId is null && (discovered is null || discovered.Items.Length == 0))
            {
                var native = await NativeQuestionCatalog.ReadAsync(query, catalogGrant, cancellationToken);
                discovered = native with { Dimensions = discovered?.Dimensions };
            }
            // The extra metadata read cannot extend the lifetime of a revoked
            // lease or a changed current organization/authorization.
            if (await ResolveAsync(ctx, cancellationToken) is null ||
                await jobs.ReadLeasedContextAsync(fence, cancellationToken) is null)
            {
                return null;
            }
        }
        QuestionReportContext? report = null;
        if (ctx.QuestionReportVersionRef is { } reportRef)
        {
            if (reports is null || await query.ReadLatestProjectionAsync(cancellationToken) is not { } current ||
                await reports.ReadQuestionContextAsync(ctx.ActorId, ctx.ScopeId, current, reportRef, ctx.SnapshotId!,
                    ctx.QuestionReportSelectedText, cancellationToken) is not { } attached ||
                await jobs.ReadLeasedContextAsync(fence, cancellationToken) is null)
            {
                return null;
            }
            report = attached;
        }
        return new(ctx.SubjectRef!, ctx.QuestionText!, ctx.QuestionMode!, ctx.Resource, ctx.ScopeId,
            ctx.QuestionMeasure, cutoff.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), authorized.Document,
            ctx.QuestionChartIntent, discovered,
            // Replay admission verifies that the pinned cutoff is the day before the scripted request.
            (ctx.PromptVersion == PromptVersion && ctx.QuestionRunId is not null
                ? cutoff.AddDays(1) : ctx.QuestionReferenceDate)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), report, weekly);
    }

    private bool IsWeeklyReview(TrustedAgentJobContext ctx)
    {
        return replay is not null && configuration.GetValue<bool>("ProductApi:WeeklyReview") && EligibleForReview(ctx);
    }

    private static bool EligibleForReview(TrustedAgentJobContext ctx)
    {
        return ctx.QuestionRunId is null && WeeklyReview.AppliesTo(ctx.QuestionText!) &&
            ctx.QuestionReferenceDate is not null && ctx.QuestionMode == "adhoc" && ctx.Resource == "metrics" &&
            ctx.ScopeId is "ORG" or "U_SUP" && ctx.QuestionChartIntent is null && ctx.QuestionReportVersionRef is null &&
            ctx.EvidenceRefs.Count == 0 && ctx.QuestionAuthorityOrganizationVersion is null;
    }

    internal async Task<AcceptedQuestion?> AcceptAsync(AgentJobFence fence, string candidateRef,
        CancellationToken cancellationToken)
    {
        var leased = await jobs.ReadLeasedContextAsync(fence, cancellationToken);
        if (leased is null)
        {
            // A lost response after commit can recover the original receipt, not install another answer.
            return await store.ReadAcceptedAsync(fence, candidateRef, cancellationToken);
        }

        if (leased.JobType != JobType ||
            await ResolveAsync(leased.Context, cancellationToken) is not { } authorized ||
            await store.ReadCandidateAsync(fence, candidateRef, cancellationToken) is not { } stored ||
            QuestionCandidateRules.Parse(leased.Context.QuestionMode!, stored.PayloadJson, stored.ModelResponseContent)
                is not { } candidate)
        {
            return null;
        }

        var ctx = leased.Context;
        if (candidate.Tool is not null && (replay is null || !EligibleForReview(ctx)))
            return null;

        var actor = new AuthenticatedManager(ctx.ActorId);
        Guid? queryId = null;
        var chartRowsUnavailable = false;
        ScopedQuestionAnswer answer;
        if (candidate.Tool == "deny")
        {
            answer = new(ctx.SubjectRef!, actor.Id, "clarification_requested",
                "دسترسی به اطلاعات درخواستی در محدودهٔ شما مجاز نیست. دربارهٔ عملکرد حوزهٔ خود بپرسید.", null);
        }
        else if (candidate.Tool is not null && (candidate.Tool is "clarify" or "action" or "period" ||
            WeeklyReview.RequestsInterfaceAction(ctx.QuestionText!)))
        {
            answer = new(ctx.SubjectRef!, actor.Id, "clarification_requested", (WeeklyReview.RequestsInterfaceAction(ctx.QuestionText!) ? "action" : candidate.Tool) switch
            {
                "action" => "نمی‌توانم تنظیمات صفحه را تغییر دهم یا تصمیمی ثبت کنم. از کنترل‌های برنامه استفاده کنید.",
                "period" => "برای این بازه نمی‌توانم مقایسه کنم. دربارهٔ آخرین هفتهٔ کامل بپرسید.",
                _ => "برای این پرسش تحلیل معتبری ندارم. می‌توانید دربارهٔ تحقق هدف‌های هفتهٔ گذشته بپرسید."
            }, null);
        }
        else if (candidate.Kind == "clarification")
        {
            answer = ScopedQuestionAnswerService.Clarification(ctx.SubjectRef!, actor, authorized.Document is not null,
                ctx.QuestionRunId is null ? ctx.QuestionText : null);
        }
        else if (candidate.Kind == "refused-individual")
        {
            answer = new(ctx.SubjectRef!, actor.Id, "refused_individual_data",
                "ارائه اطلاعات عملکرد فردی در این محدوده مجاز نیست.", null);
        }
        else
        {
            var snapshot = authorized.Projection.Snapshot;
            MetricQuestionRead? beyondCutoff = null;
            if (ctx.QuestionUnavailablePeriod is { } period)
            {
                if (await query.ReadCutoffAsync(snapshot.Id, cancellationToken) is not { } lastDate ||
                    period.From <= lastDate)
                    return null;

                beyondCutoff = new(new(period.From, period.Through), lastDate, false, 0, false);
            }
            var week = ctx.QuestionCalendarDate is { } date &&
                await query.ReadCutoffAsync(snapshot.Id, cancellationToken) is { } cutoff
                ? CalendarWeekSelection.At(date, cutoff) : null;
            if (ctx.QuestionCalendarDate is not null && week is null)
            {
                return null;
            }
            var metricMode = ctx.QuestionReferenceDate is null
                ? MetricQuestionReadMode.None : CalendarWeekTargetQuestion.ReadMode(ctx.QuestionText!);
            if (candidate.Tool is not null) metricMode = MetricQuestionReadMode.None;
            var read = candidate.Kind == "adhoc"
                ? await adHoc.ReadForActorAsync(actor, snapshot, authorized.Request, ctx.SubjectRef!,
                    candidate.Sql!, cancellationToken, fence, metricMode,
                    preserveChartRows: ctx.QuestionChartIntent is not null || candidate.ProposedChart is not null)
                : await registered.ReadForActorAsync(actor, snapshot, authorized.Request, cancellationToken, fence,
                    ctx.QuestionRunId, calendarWeek: week, beyondCutoff: beyondCutoff);
            queryId = read.QueryId;
            chartRowsUnavailable = read.MetricQuestion?.ChartRowsUnavailable == true;
            var definitions = authorized.Document is null && ctx.QuestionRunId is null &&
                read is { Outcome: "available", MetricQuestion.CompareTarget: false }
                ? await ReadAnswerDefinitionsAsync(actor, authorized.Projection, authorized.Request, read,
                    cancellationToken)
                : null;
            answer = authorized.Document is null
                ? ScopedQuestionAnswerService.FromAuthorizedRead(ctx.SubjectRef!, actor, read, definitions)
                : ScopedQuestionAnswerService.FromDocumentRead(ctx.SubjectRef!, actor, read);

            if (candidate.Tool is { } tool && answer.AnswerStatus == "answered")
            {
                if (metricEvidence is null || ctx.QuestionReferenceDate is not { } morning) return null;
                answer = await WeeklyReview.DescribeAsync(answer, tool, ctx.QuestionText!, actor, authorized.Projection,
                    authorized.Request, morning, policy, query, metricEvidence, fence, cancellationToken);
            }

            if ((candidate.Kind == "refused") != (answer.AnswerStatus == "refused_out_of_scope"))
            {
                return null;
            }
        }

        // Reauthorize before acceptance. The model never supplies numbers, recipients or answer prose.
        var payload = JsonSerializer.SerializeToElement(answer);
        if (!schemas.IsValid("qa_answer_schema.json", payload) ||
            await ResolveAsync(ctx, cancellationToken) is null ||
            await jobs.ReadLeasedContextAsync(fence, cancellationToken) is null)
        {
            return null;
        }

        // An explicit manager intent always wins. A model proposal is optional and
        // can use only the policy pinned at admission, never a new grant.
        var chartContext = ctx.QuestionChartIntent is null && ctx.QuestionChartPolicy is not null &&
            ctx.QuestionMode == "adhoc" && ctx.Resource == "metrics" && candidate.ProposedChart is not null
            ? ctx with { QuestionChartIntent = candidate.ProposedChart } : ctx;
        var charts = await BuildChartBundleAsync(chartContext, actor, authorized.Projection, authorized.Request,
            answer, queryId, fence.JobId + "/answer", cancellationToken, chartRowsUnavailable);
        // Optional chart construction may have performed additional bounded reads. Check access
        // and the live lease again before the atomic acceptance function checks its own fence.
        if (await ResolveAsync(ctx, cancellationToken) is null ||
            await jobs.ReadLeasedContextAsync(fence, cancellationToken) is null)
        {
            return null;
        }
        return await store.AcceptAsync(fence, candidateRef, queryId, payload.GetRawText(), cancellationToken, charts);
    }

    internal async Task<QuestionHistoryPage> ReadHistoryAsync(DecisionActor actor, DateTimeOffset? beforeCreatedAt,
        string? beforeJobId, int? requestedLimit, CancellationToken token)
    {
        var limit = requestedLimit ?? 20;
        if (limit is < 1 or > 50 || (beforeCreatedAt is null) != (beforeJobId is null) ||
            beforeJobId is not null && !DecisionFollowUpPolicy.HasText(beforeJobId, 200))
            throw new ArgumentException("Invalid conversation history cursor.");

        var saved = await store.ReadHistoryAsync(actor.Id, actor.OrganizationVersion, EvidenceProjectionVersion.Current,
            beforeCreatedAt, beforeJobId, limit + 1, token);
        var page = saved.Take(limit).ToArray();
        var items = new List<QuestionHistoryItem>();
        foreach (var row in page)
        {
            var ctx = row.Context;
            if (ctx.ActorId != actor.Id || (ctx.QuestionAuthorityOrganizationVersion ?? ctx.OrganizationVersion) != actor.OrganizationVersion ||
                ctx.PolicyVersion != EvidenceProjectionVersion.Current || ctx.QuestionRunId is not null ||
                await ResolveAsync(ctx, token) is not { } allowed ||
                policy.DescribeDashboardAccess(new(actor.Id), allowed.Projection)?.ScopeId != actor.ScopeId)
                continue;
            items.Add(new(row.JobId, ctx.SubjectRef!, ctx.ConversationRef!, ctx.QuestionText!,
                ctx.QuestionMode == "refused" ? actor.ScopeId : ctx.ScopeId, ctx.SnapshotId!, row.CreatedAt, ctx.Resource, ctx.QuestionReportVersionRef, ctx.QuestionReportSelectedText));
        }
        var cursor = saved.Count > limit ? page[^1] : null;
        return new(actor.Id, actor.OrganizationVersion, EvidenceProjectionVersion.Current, items,
            cursor?.CreatedAt, cursor?.JobId);
    }

    internal async Task<QuestionStatusView?> ReadStatusAsync(DecisionActor actor, string jobId,
        CancellationToken cancellationToken)
    {
        if (!DecisionFollowUpPolicy.HasText(jobId, 200) ||
            await store.ReadStatusAsync(jobId, actor.Id, actor.OrganizationVersion,
                EvidenceProjectionVersion.Current, cancellationToken) is not { } stored ||
            stored.Context.QuestionRunId is not null ||
            await ResolveAsync(stored.Context, cancellationToken) is not { } authorized ||
            policy.DescribeDashboardAccess(new(actor.Id), authorized.Projection)?.ScopeId != actor.ScopeId)
        {
            return null;
        }

        var answer = stored.PayloadJson is { } payload ? JsonSerializer.Deserialize<JsonElement>(payload) : (JsonElement?)null;
        if (stored.State == "succeeded" && (answer is null || !schemas.IsValid("qa_answer_schema.json", answer.Value)))
        {
            return null;
        }

        PresentationResponse<JsonElement>? presentation = null;
        if (answer is { } weekly && stored.ResultRef is { } version && stored.Context.QuestionChartIntent is null &&
            stored.Context.QuestionChartPolicy is { } pinned && EligibleForReview(stored.Context) &&
            WeeklyReview.Evidence(weekly) is { } review)
        {
            var source = new ChartSource("answer", stored.Context.SubjectRef!, version, stored.Context.ScopeId,
                authorized.Projection.Snapshot.Id);
            if (review.Metrics.Any(m => policy.Authorize(new(actor.Id), authorized.Projection,
                authorized.Request with { ScopeId = m.Scope, Measure = m.Measure }) is null)) return null;
            if (WeeklyReview.Charts(review, source, pinned) is { } bundle)
            {
                var response = Presentation(source, weekly, bundle);
                if (ChartSpecValidator.ValidateResponse(response, pinned) is null) presentation = response;
            }
        }
        else if (answer is { } content && stored.ResultRef is { } resultRef &&
            stored.Context.QuestionChartIntent is { } intent && stored.Context.QuestionChartPolicy is { } chartPolicy)
        {
            var source = new ChartSource("answer", stored.Context.SubjectRef!, resultRef, stored.Context.ScopeId,
                authorized.Projection.Snapshot.Id);
            var bundle = UnavailableChart(intent, chartPolicy, "chart_unavailable");
            if (stored.ChartBundleJson is { } chartJson)
            {
                try
                {
                    var candidate = ChartSpecSerializer.DeserializeBundle(chartJson);
                    var canReadChart = authorized.Request.Resource == EvidenceResource.Metrics &&
                        policy.Authorize(new(actor.Id), authorized.Projection, new(EvidenceResource.Metrics,
                            EvidencePurpose.MonitorPerformance, source.ScopeRef, intent.MeasureRef)) is not null;
                    if (candidate.Policy == chartPolicy && (candidate.Charts.IsEmpty || canReadChart) &&
                        ChartSpecValidator.ValidateResponse(Presentation(source, content, candidate), chartPolicy) is null)
                    {
                        bundle = candidate;
                    }
                }
                catch (Exception ex) when (ex is JsonException or ArgumentOutOfRangeException or InvalidDataException)
                {
                    // The canonical answer remains available when an optional stored chart is invalid.
                }
            }
            presentation = Presentation(source, content, bundle);
        }

        return new(stored.State, stored.ResultRef, stored.ValidationReceiptRef, stored.FailureCode, answer, presentation);
    }

    private async Task<IReadOnlyDictionary<string, ScopedReportDefinition>> ReadAnswerDefinitionsAsync(
        AuthenticatedManager actor, EvidenceProjection projection, EvidenceRequest request, EvidenceRead read,
        CancellationToken cancellationToken)
    {
        var definitions = new Dictionary<string, ScopedReportDefinition>(StringComparer.Ordinal);
        if (request.Resource != EvidenceResource.Metrics)
        {
            return definitions;
        }

        // Resolve only the bounded set of descriptions used by the answer, from verified source references.
        var references = read.Rows
            .Where(row => row.TryGetProperty("measure", out var measure) && measure.ValueKind == JsonValueKind.String &&
                row.TryGetProperty("source_query_id", out var source) && source.ValueKind == JsonValueKind.String &&
                row.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Number)
            .Select(row => (Measure: row.GetProperty("measure").GetString()!,
                Source: row.GetProperty("source_query_id").GetString()!))
            .Distinct().Take(3);
        foreach (var reference in references)
        {
            if (policy.Authorize(actor, projection, new(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance,
                request.ScopeId, reference.Measure)) is not { } grant)
            {
                continue;
            }

            try
            {
                if (await query.ReadReportDefinitionAsync(grant, reference.Source, cancellationToken) is { } definition &&
                    definition.KpiId == reference.Measure && definition.ScopeId == request.ScopeId)
                {
                    definitions.TryAdd(reference.Source, definition);
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
                ex is NpgsqlException or TimeoutException or JsonException or InvalidDataException)
            {
                // Missing optional presentation metadata must not suppress an authorized numeric answer.
            }
        }
        return definitions;
    }

    private async Task<ChartBundle?> BuildChartBundleAsync(TrustedAgentJobContext ctx, AuthenticatedManager actor,
        EvidenceProjection projection, EvidenceRequest request, ScopedQuestionAnswer answer, Guid? queryId,
        string version, CancellationToken cancellationToken, bool chartRowsUnavailable)
    {
        if (ctx.QuestionChartIntent is not { } intent || ctx.QuestionChartPolicy is not { } chartPolicy)
        {
            return null;
        }
        ChartBundle Unavailable(string code) => UnavailableChart(intent, chartPolicy, code);
        if (chartRowsUnavailable)
            return Unavailable("chart_unavailable");
        if (answer.AnswerStatus != "answered" || queryId is not { } receipt ||
            answer.Rows is not { Count: > 0 } rows || request.Resource != EvidenceResource.Metrics ||
            request.Measure is { } measure && measure != intent.MeasureRef ||
            policy.Authorize(actor, projection, new(EvidenceResource.Metrics,
                EvidencePurpose.MonitorPerformance, request.ScopeId, intent.MeasureRef)) is not { } grant)
        {
            return Unavailable("data_unavailable");
        }

        try
        {
            if (rows.Count > chartPolicy.MaxPointsPerChart || rows.Count > chartPolicy.MaxCategories ||
                rows.Count > chartPolicy.MaxPointsPerSeries)
            {
                return Unavailable("chart_limit");
            }
            if (rows.Any(row => !row.TryGetValue("source_query_id", out var id) ||
                id.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(id.GetString())))
            {
                return Unavailable("invalid_lineage");
            }

            var groups = rows.GroupBy(row => row["source_query_id"].GetString()!, StringComparer.Ordinal).ToArray();
            if (groups.Length > chartPolicy.MaxLineageReferences)
            {
                return Unavailable("chart_limit");
            }
            var definitions = new Dictionary<string, ScopedReportDefinition>(StringComparer.Ordinal);
            foreach (var group in groups)
            {
                if (await query.ReadReportDefinitionAsync(grant, group.Key, cancellationToken) is not { } definition)
                {
                    return Unavailable("invalid_lineage");
                }
                definitions.Add(group.Key, definition);
            }

            if (await query.ReadCutoffAsync(projection.Snapshot.Id, cancellationToken) is not { } cutoff)
            {
                return Unavailable("data_unavailable");
            }
            var source = new ChartSource("answer", answer.QuestionId, version, request.ScopeId, projection.Snapshot.Id);
            var result = QuestionChartProjection.Build(intent, source, answer, receipt, definitions, cutoff, chartPolicy);
            if (result.Chart is not { } chart)
            {
                return Unavailable(result.Code ?? "chart_unavailable");
            }
            foreach (var group in groups)
            {
                if (!await query.VerifyQuestionChartRowsAsync(grant, group.Key, group.ToArray(), cancellationToken))
                {
                    return Unavailable("invalid_lineage");
                }
            }

            var bundle = new ChartBundle(chartPolicy, [chart], []);
            return ChartSpecValidator.ValidateResponse(Presentation(source, JsonSerializer.SerializeToElement(answer), bundle),
                chartPolicy) is null ? bundle : Unavailable("invalid_chart");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
            ex is NpgsqlException or TimeoutException or JsonException or InvalidDataException or ArgumentOutOfRangeException)
        {
            return Unavailable("chart_unavailable");
        }
    }

    private static ChartBundle UnavailableChart(ChartIntent intent, ChartPolicy policy, string code) =>
        new(policy, [], [new("answer-chart/" + intent.MeasureRef, code, "نمودار در دسترس نیست.")]);

    private static PresentationResponse<JsonElement> Presentation(ChartSource source, JsonElement content, ChartBundle bundle) =>
        new(ChartSpecValidator.SchemaVersion, source.Kind, source.Id, source.Version, source.ScopeRef,
            source.SnapshotId, "available", content, bundle.Charts, bundle.UnavailableCharts);

    internal async Task<string?> ReplayStateAsync(AuthenticatedManager actor, EvidenceSnapshot snapshot,
        string runId, string jobId, CancellationToken token)
    {
        var saved = await store.ReadStatusAsync(jobId, actor.Id, snapshot.OrganizationVersion, snapshot.PolicyVersion, token);
        return saved is not null && saved.Context.QuestionRunId == runId && saved.Context.SnapshotId == snapshot.Id &&
            await ResolveAsync(saved.Context, token) is not null ? saved.State : null;
    }

    // Export is independently recoverable after atomic acceptance. A failed file write
    // must not replace the validated answer or create a second conversation turn.
    internal async Task<ExportReceipt?> ExportForReplayAsync(AuthenticatedManager actor, EvidenceSnapshot snapshot,
        string runId, string jobId, CancellationToken cancellationToken)
    {
        if (await store.ReadStatusAsync(jobId, actor.Id, snapshot.OrganizationVersion, snapshot.PolicyVersion,
                cancellationToken) is not { State: "succeeded", ResultRef: { } result, PayloadJson: { } payload } stored ||
            stored.Context.QuestionRunId != runId || stored.Context.SnapshotId != snapshot.Id ||
            await ResolveAsync(stored.Context, cancellationToken) is null)
        {
            return null;
        }

        return await exporter.ExportAnswerAsync(result, stored.Context.SubjectRef!, payload,
            stored.TraceId, cancellationToken);
    }

    private async Task<(EvidenceProjection Projection, EvidenceRequest Request, QuestionDocumentContext? Document)?> ResolveAsync(
        TrustedAgentJobContext ctx, CancellationToken cancellationToken)
    {
        if (ctx.ContractVersion != ContractVersion || ctx.PromptVersion is not (LegacyPromptVersion or PromptVersion) ||
            ctx.QuestionMode is not ("registered" or "adhoc" or "refused" or "refused-individual") ||
            !IsId(ctx.SubjectRef) || !IsId(ctx.ConversationRef) ||
            !DecisionFollowUpPolicy.HasText(ctx.QuestionText, 4000) ||
            (ctx.QuestionCalendarDate is not null &&
                (ctx.QuestionRunId is not null || ctx.Resource != "metrics" || ctx.QuestionMode != "registered" ||
                    ctx.QuestionMeasure is not null || ctx.EvidenceRefs.Count != 0 || ctx.QuestionChartIntent is not null)) ||
            (ctx.QuestionReferenceDate is not null &&
                (ctx.QuestionRunId is not null || ctx.Resource != "metrics" || ctx.QuestionMode != "adhoc" ||
                    ctx.PromptVersion != PromptVersion || ctx.EvidenceRefs.Count != 0)) ||
            (ctx.QuestionUnavailablePeriod is { } interval &&
                (ctx.QuestionRunId is not null || ctx.Resource != "metrics" || ctx.QuestionMode != "registered" ||
                    ctx.QuestionMeasure is not null || ctx.EvidenceRefs.Count != 0 || ctx.QuestionChartIntent is not null ||
                    ctx.QuestionCalendarDate is not null || interval.From > interval.Through)) ||
            !ValidPinnedChartRequest(ctx.QuestionChartIntent, ctx.QuestionChartPolicy) ||
            (ctx.QuestionChartIntent is null && ctx.QuestionChartPolicy is not null &&
                (ctx.QuestionMode != "adhoc" || ctx.Resource != "metrics" || ctx.QuestionRunId is not null)) ||
            ctx.SnapshotId is not { } snapshotId || ctx.PolicyVersion != EvidenceProjectionVersion.Current ||
            await query.ReadProjectionAsync(snapshotId, cancellationToken) is not { } projection ||
            projection.Snapshot != new EvidenceSnapshot(snapshotId, ctx.OrganizationVersion, ctx.PolicyVersion) ||
            Request(ctx.Resource, ctx.ScopeId, ctx.QuestionMeasure) is not { } request ||
            ctx.Purpose != Purpose(request.Resource) ||
            ctx.ScopeFingerprint != Fingerprint(ctx.ActorId, projection.Snapshot, ctx.ScopeId,
                ctx.Resource, ctx.Purpose, ctx.QuestionRunId, ctx.QuestionMode, ctx.QuestionAuthorityOrganizationVersion,
                ctx.QuestionReportVersionRef))
        {
            return null;
        }

        var actor = new AuthenticatedManager(ctx.ActorId);
        if (policy.DescribeDashboardAccess(actor, projection) is not { } access ||
            ctx.QuestionRunId is null && !await IsCurrentProductOrganizationAsync(
                ctx.QuestionAuthorityOrganizationVersion ?? ctx.OrganizationVersion, cancellationToken))
        {
            return null;
        }
        if (replay is not null && ctx.QuestionRunId is null && ctx.QuestionReportVersionRef is null &&
            (await query.ReadCutoffAsync(snapshotId, cancellationToken) is not { } cutoff ||
                (await query.ReadProjectionAtCutoffAsync(cutoff, cancellationToken))?.Snapshot != projection.Snapshot))
        {
            return null;
        }

        if (ctx.QuestionAuthorityOrganizationVersion is { } authority &&
            (ctx.QuestionRunId is not null || ctx.Resource != "metrics" ||
                ctx.QuestionMode is not ("registered" or "adhoc") ||
                await query.ReadLatestProjectionAsync(cancellationToken) is not { } current ||
                current.Snapshot.OrganizationVersion != authority ||
                current.Snapshot.PolicyVersion != ctx.PolicyVersion ||
                policy.DescribeDashboardAccess(actor, current) is not { } currentAccess ||
                currentAccess.ScopeId != access.ScopeId || currentAccess.Role != access.Role ||
                policy.Authorize(actor, current, request) is null))
            return null;

        if (ctx.QuestionReportVersionRef is { } reportRef)
        {
            if (ctx.QuestionRunId is not null || ctx.QuestionMode != "adhoc" || ctx.Resource != "metrics" ||
                ctx.QuestionMeasure is not null || ctx.ScopeId != access.ScopeId ||
                !ValidSelectedText(ctx.QuestionReportSelectedText) || reports is null ||
                await query.ReadLatestProjectionAsync(cancellationToken) is not { } live ||
                await reports.ResolveQuestionVersionAsync(ctx.ActorId, ctx.ScopeId, live, reportRef,
                    cancellationToken) is not { } version || version.SnapshotId != snapshotId ||
                version.OrganizationVersion != ctx.OrganizationVersion || version.PolicyVersion != ctx.PolicyVersion)
            {
                return null;
            }
        }
        else if (ctx.QuestionReportSelectedText is not null)
        {
            return null;
        }

        var grant = policy.Authorize(actor, projection, request);
        var authorized = ctx.QuestionMode switch
        {
            "refused" => grant is null,
            "refused-individual" => ctx.ScopeId == access.ScopeId && ctx.Resource == "metrics" && ctx.QuestionMeasure is null,
            "adhoc" => grant is not null && ctx.QuestionMeasure is null,
            "registered" => grant is not null,
            _ => false
        };
        if (!authorized)
        {
            return null;
        }

        QuestionDocumentContext? document = null;
        if (ctx.EvidenceRefs.Count > 0)
        {
            if (ctx.EvidenceRefs.Count != 1 || ctx.QuestionMode != "adhoc" ||
                (ctx.QuestionRunId is null &&
                    (ctx.PromptVersion != PromptVersion || ctx.ScopeId != access.ScopeId || ctx.Resource != "metrics")) ||
                await documents.ReadQuestionReferenceAsync(actor, projection.Snapshot, access.ScopeId, ctx.QuestionRunId,
                    ctx.EvidenceRefs[0], cancellationToken) is not { } attached)
            {
                return null;
            }

            document = attached;
        }

        return (projection, request, document);
    }

    private async Task<bool> IsCurrentProductOrganizationAsync(string version, CancellationToken cancellationToken)
    {
        if (replay is not null)
            return (await replay.ReadAsync(cancellationToken))?.Projection.Snapshot.OrganizationVersion == version;

        var (_, _, day) = ProductBusinessCalendar.Resolve(configuration, time);
        return (await versions.ReadCurrentOrganizationAsync(day, cancellationToken))?.Id == version;
    }

    private static bool ValidSelectedText(string? text) => text is null ||
        text.Length is > 0 and <= 1200 && !string.IsNullOrWhiteSpace(text) && !text.Contains('\0');

    private static bool ValidReportRequest(ManagerQuestionRequest request) =>
        request.ReportVersionRef is { Length: > 15 and <= 420 } version &&
        version.StartsWith("report-version/", StringComparison.Ordinal) && !version.Any(char.IsControl) &&
        request.Resource == "metrics" && request.Mode is null or "adhoc" && request.Measure is null &&
        request.ChartIntent is null && ValidSelectedText(request.ReportSelectedText);

    internal static bool ValidChartIntent(ChartIntent intent) =>
        DecisionFollowUpPolicy.HasText(intent.Type, 50) && !intent.Type.Any(char.IsControl) &&
        DecisionFollowUpPolicy.HasText(intent.MeasureRef, 100) && !intent.MeasureRef.Any(char.IsControl) &&
        (intent.Grouping is null || DecisionFollowUpPolicy.HasText(intent.Grouping, 100) &&
            !intent.Grouping.Any(char.IsControl)) &&
        (intent.From is null || intent.Through is null || intent.From <= intent.Through);

    private static bool ValidPinnedChartRequest(ChartIntent? intent, ChartPolicy? chartPolicy)
    {
        if (chartPolicy is null)
        {
            return intent is null;
        }
        if (intent is not null && !ValidChartIntent(intent))
        {
            return false;
        }
        try
        {
            chartPolicy.Validate();
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static bool IsId(string? value) =>
        value is { Length: >= 1 and <= 100 } && value.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    private static string Purpose(EvidenceResource resource) => resource switch
    {
        EvidenceResource.Workflow => "monitor-workflows",
        EvidenceResource.Workload => "manage-workload",
        _ => "monitor-performance"
    };

    private static EvidenceRequest? Request(string resource, string scope, string? measure)
    {
        var kind = resource switch
        {
            "metrics" => EvidenceResource.Metrics,
            "workflow" => EvidenceResource.Workflow,
            "workload" => EvidenceResource.Workload,
            "workload-totals" => EvidenceResource.WorkloadTotals,
            "sales-target" => EvidenceResource.SalesTarget,
            "decision-effects" => EvidenceResource.DecisionEffects,
            _ => (EvidenceResource?)null
        };
        if (kind is null || measure is not null && kind != EvidenceResource.Metrics)
        {
            return null;
        }

        var purpose = kind switch
        {
            EvidenceResource.Workflow => EvidencePurpose.MonitorWorkflows,
            EvidenceResource.Workload => EvidencePurpose.ManageWorkload,
            _ => EvidencePurpose.MonitorPerformance
        };
        return new(kind.Value, purpose, scope, measure);
    }

    private static string Fingerprint(string actor, EvidenceSnapshot snapshot, string scope, string resource,
        string purpose, string? runId, string mode, string? authorityOrganizationVersion = null,
        string? reportVersionRef = null)
    {
        var baseline = ConfigurationFingerprint.Of(new
        {
            actor, scope, resource, purpose, snapshot.OrganizationVersion, snapshot.PolicyVersion, runId,
            Access = mode.StartsWith("refused", StringComparison.Ordinal) ? mode : "authorized"
        });
        var authority = authorityOrganizationVersion is null ? baseline :
            ConfigurationFingerprint.Of(new { baseline, authorityOrganizationVersion });
        return reportVersionRef is null ? authority : ConfigurationFingerprint.Of(new { authority, reportVersionRef });
    }
}
