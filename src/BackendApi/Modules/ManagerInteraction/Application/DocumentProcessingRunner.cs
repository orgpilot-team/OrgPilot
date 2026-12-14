using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.PublicationDelivery;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed record DocumentReceipt(string ReceiptRef, string RootRef, string RequestKey,
    string ActorId, string ScopeId, EvidenceSnapshot Snapshot, string ConfigurationVersion, string? RunId,
    string ReportId, string RequestText, string? ParentJobId, string? RevisionFeedback,
    DocumentParseResult Parse);

internal sealed record DocumentAdmission(string ReceiptRef, string ParseStatus, string? JobId);
internal sealed record DocumentFragmentRef(int Ordinal, string Sha256);
internal sealed record DocumentAnalysisResult(string DocumentRef, string Kind,
    IReadOnlyList<DocumentFragmentRef> Fragments, DecisionDraft? Draft, string? Limitation);
internal sealed record DocumentStatusView(string State, DocumentAnalysisResult? Result,
    string? ValidationReceiptRef, string? FailureCode);
internal sealed record DocumentSelection(string Kind, int[] FragmentOrdinals, string? Action,
    string? TargetRef, string? GuardrailRef, int? MeasurementDays, int? DeadlineDays);
internal sealed record DocumentMetric(string Ref, string KpiId, string ScopeId, string Label,
    string DefinitionId, int Direction, decimal? Target, decimal? Guardrail);

internal sealed class DocumentProcessingRunner(IProtectedFileArchive archive, ArchivedDocumentParser parser,
    PostgreSqlDocumentStore store, AgentRuntimeGateway gateway, IAgentJobRepository jobs,
    PostgreSqlScopedQuery query, ReportEvidenceService evidence, AccessPolicy policy,
    ConfigurationVersionReader versions, IConfiguration configuration, TimeProvider time,
    ProductReplayContext? replay = null)
{
    internal const string JobType = "AnalyzeDocument";
    private const string PromptVersion = "document-selection-v1";
    private const string ContractVersion = "1.0";

    internal DocumentParsePolicy ParsePolicy()
    {
        // Conservative configurable first-version bounds. Unsupported content is not guessed.
        var maxBytes = configuration.GetValue("DocumentProcessing:MaximumBytes", 64 * 1024);
        var maxFragments = configuration.GetValue("DocumentProcessing:MaximumFragments", 32);
        var maxCharacters = configuration.GetValue("DocumentProcessing:MaximumFragmentCharacters", 2048);
        var maxColumns = configuration.GetValue("DocumentProcessing:MaximumCsvColumns", 64);
        if (maxBytes is < 1 or > 1024 * 1024 || maxFragments is < 1 or > 256 ||
            maxCharacters is < 1 or > 16000 || maxColumns is < 1 or > 256)
        {
            throw new InvalidOperationException("Invalid document processing bounds.");
        }

        return new(new HashSet<DocumentFormat> { DocumentFormat.Markdown, DocumentFormat.Csv },
            maxBytes, maxFragments, maxCharacters, maxColumns);
    }

    internal async Task<DocumentAdmission> SubmitAsync(DecisionActor actor, string requestKey, string reportId,
        string requestText, IFormFile file, CancellationToken token)
    {
        var projection = await ProductProjectionAsync(actor, token);
        var configVersion = await ProductConfigurationAsync(actor, token);
        await RequireReportAsync(new(actor.Id), projection, actor.ScopeId, reportId, token);
        ValidateRequest(requestKey, requestText);
        var bounds = ParsePolicy();
        if (file.Length > bounds.MaximumBytes)
        {
            throw new InvalidDataException("The document exceeds its configured size bound.");
        }

        await using var input = file.OpenReadStream();
        var reference = await archive.StoreAsync(input, token);
        return await AdmitArchivedAsync(new(actor.Id), projection, reportId, requestKey, requestText,
            reference, Format(file.FileName), null, configVersion, time.GetUtcNow().AddMinutes(5), token);
    }

    internal async Task<DocumentAdmission> AdmitArchivedAsync(AuthenticatedManager actor, EvidenceProjection projection,
        string reportId, string requestKey, string requestText, ArchiveReference reference, DocumentFormat format,
        string? runId, string configurationVersion, DateTimeOffset deadline, CancellationToken token,
        string? rootRef = null, string? parentJobId = null, string? feedback = null)
    {
        ValidateRequest(requestKey, requestText);
        if (policy.DescribeDashboardAccess(actor, projection) is not { } access ||
            projection.Snapshot.PolicyVersion != EvidenceProjectionVersion.Current ||
            !DecisionFollowUpPolicy.HasText(reportId, 200) || !DecisionFollowUpPolicy.HasText(configurationVersion, 200))
        {
            throw new UnauthorizedAccessException();
        }

        await RequireReportAsync(actor, projection, access.ScopeId, reportId, token);
        var parse = await parser.ParseAsync(reference, format, ParsePolicy(), token);
        var receiptRef = "document/" + ConfigurationFingerprint.Of(new { actor.Id, runId, requestKey });
        var receipt = new DocumentReceipt(receiptRef, rootRef ?? receiptRef, requestKey, actor.Id, access.ScopeId,
            projection.Snapshot, configurationVersion, runId, reportId, requestText, parentJobId, feedback, parse);
        await store.RecordAsync(receipt, token);
        if (parse.Status != "parsed")
        {
            return new(receiptRef, parse.Status, null);
        }

        var ctx = new TrustedAgentJobContext(actor.Id, "document", "decision-proposal", access.ScopeId,
            Fingerprint(receipt), projection.Snapshot.Id, projection.Snapshot.OrganizationVersion,
            projection.Snapshot.PolicyVersion, configurationVersion, ContractVersion, PromptVersion,
            [receiptRef, reportId], receiptRef);
        var request = new AgentJobRequest(JobType, receiptRef, runId, "document-context/" +
            ConfigurationFingerprint.Of(ctx), ctx, deadline, []);
        var id = (await gateway.CommitAsync([request], token)).Single();
        return new(receiptRef, parse.Status, id);
    }

    internal async Task<DocumentAdmission> ReviseAsync(DecisionActor actor, string priorJobId, string requestKey,
        string feedback, CancellationToken token)
    {
        if (!DecisionFollowUpPolicy.HasText(feedback, 2000) ||
            await ReadProductStatusAsync(actor, priorJobId, token) is not { State: "succeeded", Result: not null } previous)
        {
            throw new InvalidOperationException("Only a validated document result may be revised.");
        }

        var receipt = previous.Receipt;
        var projection = await query.ReadProjectionAsync(receipt.Snapshot.Id, token);
        if (projection is null || projection.Snapshot != receipt.Snapshot)
        {
            throw new UnauthorizedAccessException();
        }

        return await AdmitArchivedAsync(new(actor.Id), projection, receipt.ReportId, requestKey, receipt.RequestText,
            receipt.Parse.Archive, receipt.Parse.Format, null, receipt.ConfigurationVersion,
            time.GetUtcNow().AddMinutes(5), token, receipt.RootRef, priorJobId, feedback);
    }

    internal async Task<string?> InputAsync(AgentJobFence fence, CancellationToken token)
    {
        if (await PrepareAsync(fence, token) is not { } input)
        {
            return null;
        }

        return BuildModelInput(input.Receipt, input.Metrics);
    }

    private string? BuildModelInput(DocumentReceipt receipt, IReadOnlyList<DocumentMetric> metrics)
    {
        // Send only bounded, verified fragments and references to eligible scoped KPI definitions.
        // Document text and revision feedback are untrusted data; there is no execution tool.
        var modelInput = JsonSerializer.Serialize(new
        {
            request = receipt.RequestText,
            revision_feedback = receipt.RevisionFeedback,
            fragments = receipt.Parse.Fragments.Select(fragment => new
            {
                ordinal = fragment.Ordinal, text = fragment.Text
            }),
            metrics = metrics.OrderBy(metric => metric.Ref, StringComparer.Ordinal).Select(metric => new
            {
                reference = metric.Ref, kpi_id = metric.KpiId, scope_id = metric.ScopeId, label = metric.Label
            })
        });
        return Encoding.UTF8.GetByteCount(modelInput) <= configuration.GetValue("DocumentProcessing:MaximumContextBytes", 24000)
            ? modelInput : null;
    }

    internal async Task<AcceptedQuestion?> AcceptAsync(AgentJobFence fence, string candidateRef,
        string modelRequest, CancellationToken token)
    {
        if (await jobs.ReadLeasedContextAsync(fence, token) is null)
        {
            return await store.AcceptAsync(fence, candidateRef, null, token);
        }

        if (await PrepareAsync(fence, token) is not { } input ||
            BuildModelInput(input.Receipt, input.Metrics) is not { } expectedInput ||
            await store.ReadCandidateAsync(fence, candidateRef, token) is not { } candidate ||
            !ReportModelRequestBinding.VerifyExactInput(modelRequest, candidate.RequestHash, candidate.Model,
                candidate.OutputBound, ReportModelRequestBinding.LoadPrompt("document-selection-v1.txt"), expectedInput) ||
            ParseSelection(candidate.PayloadJson, candidate.ModelCompletion) is not { } selection ||
            Project(input.Receipt, input.Metrics, input.BusinessDate, selection) is not { } result ||
            await jobs.ReadLeasedContextAsync(fence, token) is null)
        {
            return null;
        }

        return await store.AcceptAsync(fence, candidateRef, result, token);
    }

    internal async Task<DocumentStatusView?> StatusAsync(DecisionActor actor, string jobId, CancellationToken token)
    {
        var saved = await ReadProductStatusAsync(actor, jobId, token);
        return saved is null ? null : new(saved.State, saved.Result, saved.ValidationReceiptRef, saved.FailureCode);
    }

    internal async Task<StoredDocumentStatus?> ReplayStatusAsync(AuthenticatedManager actor, EvidenceSnapshot snapshot,
        string runId, string jobId, CancellationToken token)
    {
        var saved = await store.ReadStatusAsync(jobId, actor.Id, snapshot.OrganizationVersion,
            snapshot.PolicyVersion, runId, token);
        return saved?.Receipt.Snapshot == snapshot ? saved : null;
    }

    internal async Task<QuestionDocumentContext?> ReadQuestionReferenceAsync(AuthenticatedManager actor,
        EvidenceSnapshot snapshot, string scope, string? runId, string jobId, CancellationToken token)
    {
        var saved = await store.ReadStatusAsync(jobId, actor.Id, snapshot.OrganizationVersion,
            snapshot.PolicyVersion, runId, token);
        if (saved is not { State: "succeeded", Result: not null, ValidationReceiptRef: { } validation } ||
            saved.Receipt.ActorId != actor.Id || saved.Receipt.ScopeId != scope || saved.Receipt.RunId != runId ||
            saved.Receipt.Parse.Status != "parsed" ||
            (runId is not null && saved.Receipt.Snapshot != snapshot))
        {
            return null;
        }

        if (runId is null &&
            (replay is not null && !await IsSelectedReplaySnapshotAsync(saved.Receipt.Snapshot, token) ||
                await query.ReadProjectionAsync(saved.Receipt.Snapshot.Id, token) is not { } source ||
                source.Snapshot != saved.Receipt.Snapshot || policy.DescribeDashboardAccess(actor, source)?.ScopeId != scope))
        {
            return null;
        }

        var context = new QuestionDocumentContext(jobId, saved.Receipt.ReceiptRef, validation,
            saved.Receipt.Parse.Fragments.Select(fragment => fragment.Text).ToArray());
        return JsonSerializer.SerializeToUtf8Bytes(context).Length <=
            configuration.GetValue("DocumentProcessing:MaximumContextBytes", 24000) ? context : null;
    }

    internal async Task AdoptAsync(DecisionActor actor, string jobId, int? expectedCardVersion,
        DecisionFollowUpService decisions, CancellationToken token)
    {
        if (await ReadProductStatusAsync(actor, jobId, token) is not
            { State: "succeeded", Result.Draft: { } draft, ValidationReceiptRef: { } receipt } saved ||
            saved.Receipt.ParentJobId is null && expectedCardVersion is not null)
        {
            throw new InvalidOperationException("A validated document proposal and compatible revision are required.");
        }

        // Only the existing Decision and Follow-Up service can admit a reviewable card.
        // This does not confirm the decision, schedule tasks or execute an action.
        await decisions.ProposeAsync(actor, draft with { ExpectedCardVersion = expectedCardVersion }, token, receipt);
    }

    internal async Task<DecisionSourceDetails> ReadDecisionSourceAsync(DecisionActor actor, Guid decisionId,
        string receipt, CancellationToken token)
    {
        const string suffix = "/validation";
        if (!receipt.EndsWith(suffix, StringComparison.Ordinal) ||
            await ReadProductStatusAsync(actor, receipt[..^suffix.Length], token) is not { State: "succeeded" } saved ||
            saved.ValidationReceiptRef != receipt || saved.Result is not { Draft.Id: var draftId } result ||
            draftId != decisionId || result.DocumentRef != saved.Receipt.ReceiptRef)
        {
            return DecisionSourceDetails.Empty("unavailable");
        }
        return DecisionSourceDetails.Empty("available", "document") with
        {
            Reference = result.DocumentRef,
            DocumentRef = result.DocumentRef,
            DocumentFragments = result.Fragments
        };
    }

    private async Task<(DocumentReceipt Receipt, IReadOnlyList<DocumentMetric> Metrics, DateOnly BusinessDate)?> PrepareAsync(
        AgentJobFence fence, CancellationToken token)
    {
        var leased = await jobs.ReadLeasedContextAsync(fence, token);
        if (leased?.JobType != JobType || leased.Context.PromptVersion != PromptVersion ||
            leased.Context.ContractVersion != ContractVersion ||
            await store.ReadInputAsync(fence, token) is not { } receipt ||
            leased.Context.ScopeFingerprint != Fingerprint(receipt) ||
            await query.ReadProjectionAsync(receipt.Snapshot.Id, token) is not { } projection ||
            projection.Snapshot != receipt.Snapshot ||
            policy.DescribeDashboardAccess(new(receipt.ActorId), projection)?.ScopeId != receipt.ScopeId ||
            receipt.RunId is null && !await IsCurrentProductSnapshotAsync(receipt.Snapshot, token))
        {
            return null;
        }

        var read = await evidence.ReadForActorAsync(new(receipt.ActorId), receipt.Snapshot, receipt.ScopeId,
            receipt.ReportId, null, token, includeCanonical: true);
        if (read.Canonical is not { } canonical || read.Evidence is null ||
            canonical.Report.Evidence.GetProperty("Versions").GetProperty("Configuration").GetString() != receipt.ConfigurationVersion)
        {
            return null;
        }

        var metrics = new List<DocumentMetric>();
        foreach (var metric in ReportMetricProjection.Build(read).Where(metric => metric.DimensionValue is null))
        {
            if (await evidence.ReadDefinitionForActorAsync(new(receipt.ActorId), receipt.Snapshot, metric, token) is { } definition &&
                definition.Direction is 1 or -1 && (definition.Target ?? definition.Warn) is { } target &&
                (definition.Warn ?? definition.Crit ?? definition.Target) is { } guardrail)
            {
                metrics.Add(new(metric.Id, metric.KpiId, metric.ScopeId, metric.Label, definition.DefinitionId,
                    definition.Direction, target, guardrail));
            }
        }

        // A product document may use the latest authorized report even when its
        // evidence is old. Its proposed operational deadline must be anchored
        // to the immutable trusted admission date, not the age of the evidence.
        // Replay retains the original report-day calendar.
        var businessDate = canonical.Report.Cutoff.AddDays(1);
        if (receipt.RunId is null)
        {
            if (await store.ReadProductAdmissionTimeAsync(fence, token) is not { } admittedAt)
                return null;
            var zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["DecisionFollowUp:TimeZone"] ?? "Asia/Tehran");
            businessDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(admittedAt, zone).DateTime);
        }

        return (receipt, metrics, businessDate);
    }

    private async Task<StoredDocumentStatus?> ReadProductStatusAsync(DecisionActor actor, string jobId,
        CancellationToken token)
    {
        if (!DecisionFollowUpPolicy.HasText(jobId, 200) ||
            await store.ReadStatusAsync(jobId, actor.Id, actor.OrganizationVersion, EvidenceProjectionVersion.Current,
                null, token) is not { } saved || saved.Receipt.ScopeId != actor.ScopeId ||
            replay is not null && !await IsSelectedReplaySnapshotAsync(saved.Receipt.Snapshot, token) ||
            await query.ReadProjectionAsync(saved.Receipt.Snapshot.Id, token) is not { } projection ||
            projection.Snapshot != saved.Receipt.Snapshot ||
            policy.DescribeDashboardAccess(new(actor.Id), projection)?.ScopeId != actor.ScopeId)
        {
            return null;
        }

        return saved;
    }

    private async Task<EvidenceProjection> ProductProjectionAsync(DecisionActor actor, CancellationToken token)
    {
        var projection = await query.ReadLatestProjectionAsync(token);
        return projection is not null && projection.Snapshot.OrganizationVersion == actor.OrganizationVersion &&
            policy.DescribeDashboardAccess(new(actor.Id), projection)?.ScopeId == actor.ScopeId
            ? projection : throw new UnauthorizedAccessException();
    }

    private async Task<string> ProductConfigurationAsync(DecisionActor actor, CancellationToken token)
    {
        if (replay is not null)
            return (await replay.ReadAsync(token))?.Run.Configuration.Version ?? throw new UnauthorizedAccessException();

        if (actor.BusinessDay is not { } day)
        {
            throw new InvalidOperationException("A trusted business calendar is required for document proposals.");
        }

        return (await versions.ResolveAsync(day, token)).Version;
    }

    private async Task<bool> IsCurrentProductSnapshotAsync(EvidenceSnapshot snapshot, CancellationToken token)
    {
        if (replay is not null)
            return await IsSelectedReplaySnapshotAsync(snapshot, token);

        var (_, _, day) = ProductBusinessCalendar.Resolve(configuration, time);
        return (await versions.ReadCurrentOrganizationAsync(day, token))?.Id == snapshot.OrganizationVersion;
    }

    private async Task<bool> IsSelectedReplaySnapshotAsync(EvidenceSnapshot snapshot, CancellationToken token) =>
        replay is not null && (await replay.ReadAsync(token))?.Projection.Snapshot == snapshot;

    private async Task RequireReportAsync(AuthenticatedManager actor, EvidenceProjection projection, string scope,
        string reportId, CancellationToken token)
    {
        if (!DecisionFollowUpPolicy.HasText(reportId, 200) || policy.AuthorizeReport(actor, projection, scope) is null ||
            (await evidence.ReadForActorAsync(actor, projection.Snapshot, scope, reportId, null, token,
                includeCanonical: true)).Canonical is null)
        {
            throw new UnauthorizedAccessException();
        }
    }

    internal static DocumentFormat Format(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".md" or ".markdown" => DocumentFormat.Markdown,
        ".csv" => DocumentFormat.Csv,
        _ => (DocumentFormat)(-1)
    };

    private static void ValidateRequest(string key, string text)
    {
        if (!DecisionFollowUpPolicy.HasText(key, 100) || key.Any(character =>
            !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_')) ||
            !DecisionFollowUpPolicy.HasText(text, 4000) || text.Contains('\0'))
        {
            throw new InvalidOperationException("Invalid document request.");
        }
    }

    private static string Fingerprint(DocumentReceipt receipt) => ConfigurationFingerprint.Of(new
    {
        receipt.ReceiptRef, receipt.ActorId, receipt.ScopeId, receipt.Snapshot, receipt.ConfigurationVersion,
        receipt.ReportId, receipt.Parse.Archive, receipt.Parse.ParserVersion, receipt.ParentJobId
    });

    internal static DocumentSelection? ParseSelection(string candidateJson, string modelCompletion)
    {
        try
        {
            using var candidate = JsonDocument.Parse(candidateJson);
            using var completion = JsonDocument.Parse(modelCompletion);
            var wrapper = candidate.RootElement;
            if (wrapper.ValueKind != JsonValueKind.Object || wrapper.EnumerateObject().Count() != 2 ||
                !ReportMessageSchema.HasUniqueMembers(wrapper) || !ReportMessageSchema.HasUniqueMembers(completion.RootElement) ||
                !wrapper.TryGetProperty("model_call_id", out var call) || call.ValueKind != JsonValueKind.String ||
                !Guid.TryParse(call.GetString(), out var callId) || callId == Guid.Empty ||
                !wrapper.TryGetProperty("selection", out var selected) || selected.ValueKind != JsonValueKind.Object ||
                selected.EnumerateObject().Count() != 7 ||
                !new[] { "kind", "fragment_ordinals", "action", "target_ref", "guardrail_ref",
                    "measurement_days", "deadline_days" }.All(name => selected.TryGetProperty(name, out _)) ||
                !JsonElement.DeepEquals(selected, completion.RootElement))
            {
                return null;
            }

            return selected.Deserialize<DocumentSelection>(new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
            });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static DocumentAnalysisResult? Project(DocumentReceipt receipt, IReadOnlyList<DocumentMetric> metrics,
        DateOnly businessDate, DocumentSelection selection)
    {
        if (selection.FragmentOrdinals is not { Length: >= 1 and <= 32 } ordinals ||
            ordinals.Distinct().Count() != ordinals.Length ||
            ordinals.Any(ordinal => !receipt.Parse.Fragments.Any(fragment => fragment.Ordinal == ordinal)))
        {
            return null;
        }

        var fragments = receipt.Parse.Fragments.Where(fragment => ordinals.Contains(fragment.Ordinal))
            .Select(fragment => new DocumentFragmentRef(fragment.Ordinal, fragment.Sha256)).ToArray();
        if (selection.Kind == "no-proposal" && selection.Action is null && selection.TargetRef is null &&
            selection.GuardrailRef is null && selection.MeasurementDays is null && selection.DeadlineDays is null)
        {
            return new(receipt.ReceiptRef, selection.Kind, fragments, null, "no-supported-proposal");
        }

        if (selection.Kind != "proposal" || selection.MeasurementDays is not (>= 3 and <= 5) ||
            selection.DeadlineDays is not (>= 1 and <= 5) ||
            metrics.SingleOrDefault(metric => metric.Ref == selection.TargetRef) is not { Target: { } target } targetMetric ||
            metrics.SingleOrDefault(metric => metric.Ref == selection.GuardrailRef) is not { Guardrail: { } guardrail } guardrailMetric)
        {
            return null;
        }

        // The model selects a bounded review action, never instructions or business values from an upload.
        var action = selection.Action switch
        {
            "verify-discrepancy" => "بررسی مغایرت سند با داده‌های معتبر سامانه",
            "review-process" => "بررسی فرایند مرتبط با شواهد سند",
            "review-workload" => "بررسی توزیع بار کاری بر اساس شواهد مجاز",
            "review-quality" => "بررسی کیفیت داده و اعتبار منبع سند",
            _ => null
        };
        if (action is null)
        {
            return null;
        }

        var id = new Guid(Convert.FromHexString(ConfigurationFingerprint.Of(receipt.RootRef)[..32]));
        var criterion = new DecisionSuccessCriterion(Metric(targetMetric, target), selection.MeasurementDays.Value,
            Metric(guardrailMetric, guardrail));
        var draft = new DecisionDraft(id, action,
            new[] { targetMetric.ScopeId, guardrailMetric.ScopeId }.Distinct(StringComparer.Ordinal).ToArray(),
            businessDate.AddDays(selection.DeadlineDays.Value), criterion);
        return new(receipt.ReceiptRef, selection.Kind, fragments, draft, null);

        static DecisionMetricCriterion Metric(DocumentMetric metric, decimal value) => new(metric.KpiId,
            metric.ScopeId, value, metric.Direction == 1 ? DecisionMetricComparison.AtLeast : DecisionMetricComparison.AtMost,
            metric.DefinitionId);
    }
}
