using System.Diagnostics;
using System.Text.Json;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

// The signed replay status path is the durable handoff from the fixed Worker's
// report-evidence receipt. Repeated polling can recover a missed enqueue or export.
internal sealed class ScheduledReportCompletion(PostgreSqlScheduledReportStore store,
    ReportEvidenceService evidence, AgentRuntimeGateway gateway, SubmissionExporter exporter,
    IConfiguration configuration, TimeProvider time, ILogger<ScheduledReportCompletion> logger,
    WriterEvidenceAuthorization writerEvidence, ReportPublisher publisher)
{
    internal async Task<ReplayStatus> ApplyAsync(ReplayStatus status, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>("AgentReports:Enabled") || status.State != "succeeded")
        {
            return status;
        }

        var reports = await store.ReadReportsAsync(status.RunId, cancellationToken);
        if (reports.Count == 0)
        {
            return WithPublicationStatus(status, "incomplete", "canonical-report-unavailable");
        }

        var reserve = configuration.GetValue<int>("AgentReports:PublicationReserveSeconds");
        if (reserve is <= 0 or >= DurableJobPolicy.DaySeconds)
        {
            throw new InvalidOperationException("Scheduled reports require a publication reserve within the run budget.");
        }

        var published = 0;
        foreach (var report in reports)
        {
            try
            {
                if (report.Exported || await CompleteReportAsync(status.RunId, report, reserve, cancellationToken))
                {
                    published++;
                }
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException or InvalidOperationException or Npgsql.PostgresException)
            {
                logger.LogWarning("Scheduled report {ReportId} could not be published.", report.Id);
            }
        }

        var expectedRestatements = await store.ExpectedRestatementsAsync(status.RunId,cancellationToken);
        var restatements = await store.ReadRestatementsAsync(status.RunId,cancellationToken);
        var restated = 0;
        foreach (var historical in restatements)
        {
            try
            {
                if (historical.Report.Exported || await CompleteRestatementAsync(status.RunId,historical,cancellationToken))
                    restated++;
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException or InvalidOperationException or Npgsql.PostgresException)
            {
                logger.LogWarning("Historical report {ReportId} could not be restated.", historical.Report.Id);
            }
        }

        if (published == reports.Count && published == reports[0].ExpectedManagers && restated == expectedRestatements && restatements.Count == expectedRestatements)
        {
            return status;
        }

        return time.GetUtcNow() < reports[0].Deadline
            ? WithPublicationStatus(status, "queued", null)
            : WithPublicationStatus(status, "incomplete", "required-report-coverage-incomplete");
    }

    private async Task<bool> CompleteReportAsync(string runId, ScheduledReport report, int reserve,
        CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (now >= report.Deadline)
        {
            return false;
        }

        var read = await evidence.ReadForActorAsync(new(report.ActorId), report.Snapshot, report.ScopeId,
            report.Id, null, cancellationToken, includeCanonical: true);
        if (read.Canonical is not { } source)
        {
            return false;
        }

        var context = new TrustedAgentJobContext(report.ActorId, "report-package", "monitor-performance",
            report.ScopeId, ReportAnalysisProjection.ScopeFingerprint(report.Snapshot, report.ScopeId,
                source.VisibleScopeIds), report.Snapshot.Id, report.Snapshot.OrganizationVersion,
            report.Snapshot.PolicyVersion, report.ConfigurationVersion, "1.0", "report-v1", [report.Id], report.Id);
        var deadline = new DateTimeOffset(report.Deadline, TimeSpan.Zero).AddSeconds(-reserve);
        var writer = MakeJob("WriteManagerReport", runId, report.Id, context, deadline, []);
        var writerId = AgentRuntimeGateway.GetJobId(writer);
        var current = await store.ReadWriterAsync(runId, writerId, cancellationToken);
        var job = new LeasedAgentContext(writerId, writer.JobType, writer.InputContextRef, context,
            Activity.Current?.TraceId.ToHexString() ?? ActivityTraceId.CreateRandom().ToHexString());
        if (current is null && time.GetUtcNow() < deadline)
        {
            if (configuration.GetValue<bool>("AgentReports:ModelEnabled"))
            {
                var plan = BuildPlan(runId, report.Id, context, deadline, read, writer);
                await gateway.CommitAsync(plan, cancellationToken);
                return false;
            }
        }
        else if (current is { State: "ready" or "leased" })
        {
            return false;
        }

        var authorizedEvidence = await writerEvidence.VerifyAsync(context, read, current?.Insights ?? [], null,
            cancellationToken);
        var projection = ReportWriterProjection.Build(job, read, authorizedEvidence.Insights,
            authorizedEvidence.AdditionalNumbers);
        if (projection is null || !await VerifyNumbersAsync(report, projection, cancellationToken))
        {
            return false;
        }

        var accepted = current is { State: "succeeded", Input: not null, Narrative: not null }
            && SameJson(current.Input, projection.InputJson) ? current.Narrative : null;
        var brief = FormalReportRenderer.Render(projection, accepted);
        var remaining = new DateTimeOffset(report.Deadline, TimeSpan.Zero) - time.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
        {
            return false;
        }

        using var timeout = new CancellationTokenSource(remaining, time);
        using var delivery = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        try
        {
            var published = await publisher.ReadAsync(runId, report.Id, delivery.Token)
                ?? await publisher.PublishAsync(runId, report, brief.Payload, job.TraceId, projection.Evidence.Numbers,
                    delivery.Token, selectedOptions: brief.SelectedOptions);
            _ = await exporter.ExportBriefAsync("canonical-report/" + report.Id, report.ReportDay, report.ActorId,
                published.Payload, published.TraceId, projection.Evidence.Numbers, delivery.Token);
            return time.GetUtcNow() <= report.Deadline;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task<bool> CompleteRestatementAsync(string runId,ScheduledRestatement historical,CancellationToken token)
    {
        var report = historical.Report;
        if (time.GetUtcNow() >= report.Deadline) return false;
        var read = await evidence.ReadForActorAsync(new(report.ActorId),report.Snapshot,report.ScopeId,
            report.Id,null,token,includeCanonical:true);
        if (read.Canonical is not { } source) return false;
        var context = new TrustedAgentJobContext(report.ActorId,"report-package","monitor-performance",report.ScopeId,
            ReportAnalysisProjection.ScopeFingerprint(report.Snapshot,report.ScopeId,source.VisibleScopeIds),
            report.Snapshot.Id,report.Snapshot.OrganizationVersion,report.Snapshot.PolicyVersion,
            report.ConfigurationVersion,"1.0","report-v1",[report.Id],report.Id);
        var request = MakeJob("WriteManagerReport",runId,report.Id,context,new DateTimeOffset(report.Deadline,TimeSpan.Zero),[]);
        var job = new LeasedAgentContext(AgentRuntimeGateway.GetJobId(request),request.JobType,request.InputContextRef,
            context,Activity.Current?.TraceId.ToHexString() ?? ActivityTraceId.CreateRandom().ToHexString());
        var projection = ReportWriterProjection.Build(job,read,[]);
        if (projection is null || !await VerifyNumbersAsync(report,projection,token)) return false;
        // A rebuilt report has fresh validated deterministic evidence. An earlier narrative
        // is not automatically transferred, and the original formal export is never overwritten.
        var brief = FormalReportRenderer.Render(projection,null);
        await publisher.PublishAsync(runId,report,brief.Payload,job.TraceId,projection.Evidence.Numbers,token,historical.PreviousRef);
        return time.GetUtcNow() <= report.Deadline;
    }

    private async Task<bool> VerifyNumbersAsync(ScheduledReport report, PreparedWriterInput projection,
        CancellationToken cancellationToken)
    {
        var queries = projection.Metrics.Select(metric => (metric.ScopeId, metric.QueryId)).Distinct().ToArray();
        return queries.Length == 0 || await evidence.VerifyReportQueriesForActorAsync(new(report.ActorId),
            report.Snapshot, queries, cancellationToken);
    }

    private static IReadOnlyList<AgentJobRequest> BuildPlan(string runId, string reportId,
        TrustedAgentJobContext context, DateTimeOffset deadline, ReportEvidenceRead read, AgentJobRequest writer)
    {
        var canonical = read.Canonical!.Report;
        var hasRecipientContext = canonical.Evidence.TryGetProperty("RecipientContext", out var recipient) &&
            recipient.ValueKind == JsonValueKind.Object;
        var episodes = canonical.Candidate.GetProperty("Items").EnumerateArray()
            .Where(item => hasRecipientContext || item.GetProperty("Status").GetString() is "new" or "escalated")
            .SelectMany(item => item.GetProperty("EpisodeIds").EnumerateArray().Select(id => id.GetString()!))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        var analyzers = episodes.Select(episode => MakeJob("AnalyzeSignal", runId, reportId,
                context with { SubjectRef = episode }, deadline, []))
            .Where(job => ReportAnalysisProjection.Select(new(AgentRuntimeGateway.GetJobId(job), job.JobType,
                job.InputContextRef, job.Context, ""), read) is not null).ToArray();
        var dependencies = analyzers.Select(job =>
            new AgentJobDependency(AgentRuntimeGateway.GetJobId(job), AgentDependencyKind.RequiresCompletion)).ToArray();
        return [.. analyzers, writer with { Dependencies = dependencies }];
    }

    private static AgentJobRequest MakeJob(string type, string runId, string reportId, TrustedAgentJobContext context,
        DateTimeOffset deadline, IReadOnlyList<AgentJobDependency> dependencies) =>
        new(type, reportId, runId, "report-context/" + ConfigurationFingerprint.Of(new { type, runId, context }),
            context, deadline, dependencies);

    private static bool SameJson(string left, string right)
    {
        using var first = JsonDocument.Parse(left);
        using var second = JsonDocument.Parse(right);
        return JsonElement.DeepEquals(first.RootElement, second.RootElement);
    }

    private static ReplayStatus WithPublicationStatus(ReplayStatus status, string state, string? failure) =>
        status with
        {
            State = state,
            Stages = [.. status.Stages, new("report-publication", failure is null ? "ready" : "failed", null, failure, 0)]
        };
}
