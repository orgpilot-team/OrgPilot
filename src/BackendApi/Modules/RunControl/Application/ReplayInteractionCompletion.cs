using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.BackendApi.Modules.PublicationDelivery;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.RunControl;

// Manager actions on business day D see the morning report from D-1's drop.
// All jobs and their model usage are charged to the current durable run.
internal sealed class ReplayInteractionCompletion(IReplayRunStore runs, PostgreSqlScheduledReportStore reports,
    PostgreSqlScopedQuery query, AccessPolicy policy, ReplayOrganization organization,
    InteractiveQuestionService questions, DocumentProcessingRunner documents,
    ReplayInteractionStore receipts, TimeProvider time)
{
    internal async Task<ReplayStatus> ApplyAsync(EvaluationInputs inputs, ReplayStatus status, CancellationToken token)
    {
        if (!inputs.RequiresManagerInteractions) return status;
        var events = inputs.Events.Where(x => x.Day == status.DropDay && x.Kind is "question" or "upload" or "decision")
            .OrderBy(x => x.Position).ToArray();
        if (events.Length == 0) return status;
        var current = await reports.ReadReportsAsync(status.RunId, token);
        var prior = await runs.ReadAsync(inputs.Calendar.ReplayId, status.DropDay - 1, token);
        var previous = prior is null ? [] : await reports.ReadReportsAsync(prior.RunId, token);
        var results = new Dictionary<string, ReplayInteractionReceipt>();
        foreach (var entry in events)
        {
            var saved = await receipts.ReadAsync(status.RunId, entry.Id, token);
            if (saved is not null && saved.State != "queued")
            {
                results[entry.Id] = saved;
                continue;
            }

            var job = saved?.JobId;
            ReplayInteractionReceipt result;
            try
            {
                if (entry.Kind == "decision")
                    result = status.Inputs.Any(input => input.Id == entry.Id && input.State == "applied" && input.CandidateId is not null)
                        ? new("applied", null, null) : new("failed", null, "confirmed-decision-criteria-required");
                else if (current.Count == 0 || previous.SingleOrDefault(x => x.ActorId == entry.ManagerId) is not { } report ||
                    await query.ReadProjectionAsync(report.Snapshot.Id, token) is not { } projection ||
                    projection.Snapshot != report.Snapshot ||
                    await query.ReadCutoffAsync(report.Snapshot.Id, token) != status.Cutoff.AddDays(-1) ||
                    policy.DescribeDashboardAccess(new(entry.ManagerId), projection) is not { } access ||
                    access.ScopeId != report.ScopeId)
                    result = new("failed", job, "pinned-manager-evidence-unavailable");
                else
                {
                    var actor = new AuthenticatedManager(entry.ManagerId);
                    var deadline = new DateTimeOffset(current[0].Deadline, TimeSpan.Zero);
                    if (job is null && time.GetUtcNow() >= deadline)
                        result = new("failed", null, "interaction-deadline");
                    else if (entry.Kind == "question")
                    {
                        if (job is null)
                        {
                            var labels = await organization.ReadScopeLabelsAsync(inputs.Sources, projection.Organization, token);
                            job = await questions.AdmitAsync(actor, projection, Route(entry, report.ScopeId, labels),
                                status.RunId, report.ConfigurationVersion, deadline, token);
                            await receipts.RecordAsync(status.RunId, entry, new("queued", job, null), token);
                        }
                        var state = await questions.ReplayStateAsync(actor, report.Snapshot, status.RunId, job, token);
                        if (state == "succeeded")
                        {
                            var exported = await questions.ExportForReplayAsync(actor, report.Snapshot, status.RunId, job, token);
                            result = exported is not null ? new("exported", job, null)
                                : new("artifact_failed", job, "qa-export-unavailable");
                        }
                        else result = PendingOrFailed(state, job, deadline);
                    }
                    else
                    {
                        if (job is null)
                        {
                            var admission = await documents.AdmitArchivedAsync(actor, projection, report.Id, entry.Id,
                                entry.Content ?? "", entry.Attachment ?? throw new InvalidDataException("Missing attachment."),
                                DocumentProcessingRunner.Format(entry.AttachmentName ?? ""), status.RunId,
                                report.ConfigurationVersion, deadline, token);
                            job = admission.JobId;
                            if (job is not null)
                                await receipts.RecordAsync(status.RunId, entry, new("queued", job, null), token);
                        }
                        var document = job is null ? null :
                            await documents.ReplayStatusAsync(actor, report.Snapshot, status.RunId, job, token);
                        result = document is { State: "succeeded", ValidationReceiptRef: not null }
                            ? new("applied", job, null) : PendingOrFailed(document?.State, job, deadline);
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or UnauthorizedAccessException or InvalidOperationException or IOException or Npgsql.PostgresException)
            {
                result = new("failed", job, "interaction-unavailable");
            }
            results[entry.Id] = await receipts.RecordAsync(status.RunId, entry, result, token);
        }
        var pending = results.Values.Any(x => x.State == "queued");
        var failed = results.Values.Any(x => x.State == "failed");
        var artifactFailed = results.Values.Any(x => x.State == "artifact_failed");
        var stages = status.Stages.ToList();
        stages.Add(new("manager-inputs", failed ? "failed" : pending ? "ready" : "succeeded",
            null, failed ? "manager-interaction-incomplete" : null, 0));
        if (artifactFailed) stages.Add(new("qa-export", "failed", null, "qa-coverage-incomplete", 0));
        return status with { State = pending ? "queued" : failed || artifactFailed ? "incomplete" : "succeeded",
            Stages = stages, Inputs = status.Inputs.Select(x => results.TryGetValue(x.Id, out var r)
                ? x with { State = r.State, CandidateId = r.JobId ?? x.CandidateId } : x).ToArray() };
    }

    private ReplayInteractionReceipt PendingOrFailed(string? state, string? job, DateTimeOffset deadline) =>
        state is "ready" or "leased" && time.GetUtcNow() < deadline ? new("queued", job, null)
            : new("failed", job, "interaction-not-accepted");

    private static ManagerQuestionRequest Route(ScriptedInput entry, string ownScope, IReadOnlyDictionary<string,string> labels)
    {
        var text = entry.Content ?? throw new InvalidDataException("Question text is absent.");
        static string Normalize(string s) => s.Replace('ي','ی').Replace('ك','ک').Replace('\u200c',' ');
        var normalized = Normalize(text);
        var scope = labels.SelectMany(x => new[] { (x.Key, Label: Normalize(x.Value)), (x.Key, Label: Normalize(x.Value)
                .Replace("تیم ", "").Replace("واحد ", "")) })
            .Where(x => x.Label.Length >= 3 && normalized.Contains(x.Label, StringComparison.Ordinal))
            .OrderByDescending(x => x.Label.Length).Select(x => x.Key).FirstOrDefault() ?? ownScope;
        if (normalized.Contains("کل شرکت") || normalized.Contains("کل سازمان")) scope = "ORG";
        var individual = new[] { "هر عضو", "هر نفر", "هر کارشناس", "هر کارمند" }.Any(normalized.Contains);
        var workload = normalized.Contains("بار کاری") || normalized.Contains("کارهای باز");
        var resource = normalized.Contains("ماه") && normalized.Contains("هدف") && normalized.Contains("تناسب")
            ? "sales-target" : individual ? workload ? "workload" : "individual-data" : workload ? "workload-totals" : "metrics";
        return new(entry.Id, "replay-" + entry.Id, text, scope, resource,
            resource == "metrics" ? "adhoc" : "registered", null);
    }
}
