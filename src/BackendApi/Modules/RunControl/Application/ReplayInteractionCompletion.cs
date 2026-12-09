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
        foreach (var entry in ReplayAttachmentRouting.Order(events))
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
                        var attachment = ReplayAttachmentRouting.FindAttachment(entry, events);
                        var upload = attachment is null ? null : results.GetValueOrDefault(attachment.Id);
                        if (job is null && ReplayAttachmentRouting.RequiresAttachment(entry) &&
                            upload?.State == "queued")
                        {
                            result = new("queued", null, null);
                        }
                        else if (job is null && ReplayAttachmentRouting.RequiresAttachment(entry) &&
                            (upload is not { State: "applied", JobId: not null }))
                        {
                            result = new("failed", null, "question-attachment-unavailable");
                        }
                        else
                        {
                            if (job is null)
                            {
                                var labels = await organization.ReadScopeLabelsAsync(
                                    inputs.Sources, projection.Organization, token);
                                var root = projection.Organization.Units.Single(unit => unit.ParentId is null).Id;
                                job = await questions.AdmitAsync(actor, projection,
                                    Route(entry, report.ScopeId, root, labels), status.RunId,
                                    report.ConfigurationVersion, deadline, token, upload?.JobId);
                                await receipts.RecordAsync(status.RunId, entry, new("queued", job, null), token);
                            }

                            var state = await questions.ReplayStateAsync(
                                actor, report.Snapshot, status.RunId, job, token);
                            result = state == "succeeded"
                                ? await ExportAnswerAsync(actor, report.Snapshot, status.RunId, job, deadline, token)
                                : PendingOrFailed(state, job, deadline);
                        }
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

    private async Task<ReplayInteractionReceipt> ExportAnswerAsync(AuthenticatedManager actor,
        EvidenceSnapshot snapshot, string runId, string job, DateTimeOffset deadline, CancellationToken token)
    {
        // A validated answer is already immutable. Retry only its formal export, never its model
        // call or conversation append. Missing coverage remains visible when the day expires.
        var remaining = deadline - time.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
        {
            return new("artifact_failed", job, "qa-export-deadline");
        }

        using var timeout = new CancellationTokenSource(remaining, time);
        using var delivery = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, token);
        try
        {
            var exported = await questions.ExportForReplayAsync(actor, snapshot, runId, job, delivery.Token);
            return exported is not null ? new("exported", job, null)
                : new("failed", job, "validated-answer-unavailable");
        }
        catch (IOException)
        {
            return time.GetUtcNow() < deadline ? new("queued", job, null)
                : new("artifact_failed", job, "qa-export-unavailable");
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !token.IsCancellationRequested)
        {
            return new("artifact_failed", job, "qa-export-deadline");
        }
        catch (Exception exception) when (exception is InvalidDataException or InvalidOperationException or Npgsql.PostgresException)
        {
            return new("artifact_failed", job, "qa-export-unavailable");
        }
    }

    private static ManagerQuestionRequest Route(ScriptedInput entry, string ownScope, string rootScope,
        IReadOnlyDictionary<string, string> labels)
    {
        var text = entry.Content ?? throw new InvalidDataException("Question text is absent.");
        static string Normalize(string value) => string.Join(' ', value.Replace('ي', 'ی').Replace('ك', 'ک')
            .Replace('\u200c', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var normalized = Normalize(text);

        // Resolve names from the pinned organization, not a table of dataset IDs.
        // Compound names can be shortened to their first named component only when unique.
        // For example, a reference to "تیم شکایات" must not silently become the caller's own team.
        var aliases = labels.SelectMany(pair => Aliases(Normalize(pair.Value))
                .Select(alias => (Scope: pair.Key, Label: alias)))
            .Where(item => item.Label.Length >= 3)
            .Distinct()
            .ToArray();
        var named = aliases.Where(item => normalized.Contains(item.Label, StringComparison.Ordinal))
            .GroupBy(item => item.Label, StringComparer.Ordinal)
            .Select(group => (Label: group.Key, Scopes: group.Select(item => item.Scope)
                .Distinct(StringComparer.Ordinal).ToArray()))
            .OrderByDescending(item => item.Label.Length)
            .ToArray();
        var scope = ownScope;
        if (normalized.Contains("کل شرکت", StringComparison.Ordinal) ||
            normalized.Contains("کل سازمان", StringComparison.Ordinal))
        {
            scope = rootScope;
        }
        else if (named.Length > 0)
        {
            // A shorter alias contained in a longer matching name describes the same mention.
            // Independent or ambiguous references cannot be safely collapsed into one scope.
            var mentions = named.Where(item => !named.Any(other => other.Label.Length > item.Label.Length &&
                other.Label.Contains(item.Label, StringComparison.Ordinal))).ToArray();
            var scopes = mentions.SelectMany(item => item.Scopes).Distinct(StringComparer.Ordinal).ToArray();
            if (scopes.Length != 1)
            {
                throw new InvalidDataException("The scripted question does not identify a unique scope.");
            }

            scope = scopes[0];
        }

        static IEnumerable<string> Aliases(string label)
        {
            yield return label;
            var prefix = label.StartsWith("تیم ", StringComparison.Ordinal) ? "تیم "
                : label.StartsWith("واحد ", StringComparison.Ordinal) ? "واحد " : "";
            var name = label[prefix.Length..];
            yield return name;
            var conjunction = name.IndexOf(" و ", StringComparison.Ordinal);
            if (conjunction > 0)
            {
                var shortened = name[..conjunction];
                yield return prefix + shortened;
                yield return shortened;
            }
        }
        var individual = new[] { "هر عضو", "هر نفر", "هر کارشناس", "هر کارمند" }.Any(normalized.Contains);
        var workload = normalized.Contains("بار کاری") || normalized.Contains("کارهای باز");
        var resource = normalized.Contains("تصمیم") && normalized.Contains("اثر")
            ? "decision-effects"
            : normalized.Contains("ماه") && normalized.Contains("هدف") && normalized.Contains("تناسب")
            ? "sales-target" : individual ? workload ? "workload" : "individual-data" : workload ? "workload-totals" : "metrics";
        return new(entry.Id, "replay-" + entry.Id, text, scope, resource,
            resource == "metrics" ? "adhoc" : "registered", null);
    }
}
