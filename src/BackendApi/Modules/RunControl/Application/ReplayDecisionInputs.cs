using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.BackendApi.Modules.PublicationDelivery;
using OrgPilot.Foundation.Configuration;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.RunControl;

// Called inside the same transaction that commits the pinned replay day.
// Human review and execution records are supplied explicitly by the trusted
// evaluation profile. The product decision tables are never modified.
internal sealed class ReplayDecisionInputs(ConfigurationDbContext db, ConfigurationVersionReader versions,
    ReplayOrganization organizations, PostgreSqlScheduledReportStore reports, ReportEvidenceService evidence,
    IConfiguration configuration)
{
    internal async Task<IReadOnlyDictionary<string,string>> ApplyAsync(EvaluationInputs inputs,int day,CancellationToken token)
    {
        var applied = new Dictionary<string,string>(StringComparer.Ordinal);
        var replay = inputs.Calendar.ReplayId;
        var synthetic = inputs.CommandProfile?.Synthetic == true;
        var date = inputs.Calendar.CutoffFor(day);
        var active = await versions.ResolveAsync(day,replay,token);
        var org = await organizations.ResolveAsync(inputs.Sources,active,Math.Max(1,day-1),token);
        var orgVersion = ConfigurationVersionReader.References(active).OrganizationRevisionId ?? inputs.Sources.OrganizationHash();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["DecisionFollowUp:TimeZone"] ?? "Asia/Tehran");
        DateOnly LocalDate(DateTimeOffset value) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(value,zone).DateTime);

        foreach (var grant in (inputs.CommandProfile?.Grants ?? []).Where(g => g.Kind=="decision" && g.Day<=day))
        {
            var plan = grant.Decision ?? throw new InvalidDataException("A trusted decision grant needs explicit review and task records.");
            var entry = inputs.Events.SingleOrDefault(x => x.Id==grant.InputId && x.Kind=="decision" &&
                x.Day==grant.Day && x.ManagerId==grant.Actor && x.DecisionId==plan.DecisionId)
                ?? throw new UnauthorizedAccessException("Decision grant does not match the pinned script.");
            var hash = ConfigurationFingerprint.Of(grant);
            var id = new Guid(Convert.FromHexString(ConfigurationFingerprint.Of(new { replay,entry.Id })[..32]));
            var saved = await db.Database.SqlQuery<string>($"""
                SELECT state::text AS "Value" FROM run_control.replay_decision_history
                WHERE replay_id={replay} AND input_id={entry.Id} AND business_day<{day}
                    AND grant_hash={hash} AND decision_id={id}
                ORDER BY business_day DESC LIMIT 1
                """).SingleOrDefaultAsync(token);
            DecisionFollowUp state;
            if (grant.Day==day)
            {
                if (saved is not null || !DecisionFollowUpPolicy.HasAssignment(org,grant.Actor,grant.Scope) ||
                    plan.AffectedScopes is not { Length: >=1 and <=50 } scopes ||
                    !scopes.Any(scope => DecisionFollowUpPolicy.Covers(org,grant.Scope,scope)) ||
                    DecisionFollowUpPolicy.ResolveAuthority(org,scopes) is not { } authority ||
                    plan.ConfirmedBy!=authority.ManagerId || !DecisionFollowUpPolicy.HasAssignment(org,plan.ConfirmedBy,authority.Id) ||
                    plan.ConfirmationCommandId==Guid.Empty || LocalDate(plan.ConfirmedAt)!=date ||
                    plan.MeasurementDays is <3 or >5 || plan.Deadline<date ||
                    plan.Tasks is null || plan.Receipts is null ||
                    plan.Receipts.Any(receipt => receipt.RecordedAt<plan.ConfirmedAt ||
                        LocalDate(receipt.RecordedAt)>inputs.Calendar.CutoffFor(inputs.Calendar.LastDropDay)))
                    throw new UnauthorizedAccessException("Invalid explicit replay decision authority or business time.");

                var previous = await db.Database.SqlQuery<string>($"""
                    SELECT id AS "Value" FROM run_control.runs WHERE replay_id={replay} AND drop_day={day-1}
                      AND state='succeeded'
                    """).SingleOrDefaultAsync(token) ?? throw new InvalidDataException("Missing prior decision evidence.");
                var report = (await reports.ReadReportsAsync(previous,token))
                    .SingleOrDefault(row => row.ActorId==plan.ConfirmedBy && row.ScopeId==authority.Id &&
                        row.Snapshot.OrganizationVersion==orgVersion)
                    ?? throw new UnauthorizedAccessException("No pinned evidence for the confirming manager.");
                var read = await evidence.ReadForActorAsync(new(plan.ConfirmedBy),report.Snapshot,authority.Id,report.Id,
                    null,token,includeCanonical:true);
                if (read.Canonical is null) throw new UnauthorizedAccessException();
                var metrics = ReportMetricProjection.Build(read);
                async Task<ScopedReportDefinition> Definition(string kpi,string scope,string version)
                {
                    if (!scopes.Any(affected => DecisionFollowUpPolicy.Covers(org,affected,scope)) ||
                        !DecisionFollowUpPolicy.Covers(org,authority.Id,scope))
                        throw new UnauthorizedAccessException("Criterion is outside the confirmed decision scope.");

                    // Only explicitly synthetic profiles may resolve a named KPI to the actual
                    // pinned definition instead of supplying a real historical approval's hash.
                    bool Matches(AuthorizedReportMetric item) => item.KpiId == kpi && item.ScopeId == scope &&
                        item.DimensionValue is null && (item.DefinitionId == version || synthetic && version == "@pinned");
                    var metric = metrics.FirstOrDefault(Matches);
                    if (metric is null && synthetic && version == "@pinned")
                    {
                        var history = await evidence.ReadRegisteredMetricsForActorAsync(new(plan.ConfirmedBy),
                            report.Snapshot, new(scope, [kpi], read.Canonical.Report.Cutoff.AddDays(-13),
                                read.Canonical.Report.Cutoff, null, null, RegisteredMetricSelection.MaximumRecords),
                            null, token);
                        metric = history.Rows.Select(row => row.Metric).Where(Matches)
                            .OrderByDescending(row => row.Period).FirstOrDefault();
                    }
                    if (metric is null || await evidence.ReadDefinitionForActorAsync(new(plan.ConfirmedBy),
                        report.Snapshot,metric,token) is not { } definition)
                        throw new UnauthorizedAccessException("Criterion lacks a pinned, scoped KPI definition.");
                    return definition;
                }
                async Task<DecisionMetricCriterion> Metric(ReplayDecisionMetric metric)
                {
                    var definition=await Definition(metric.KpiId,metric.EntityId,metric.DefinitionId);
                    if (!Enum.TryParse<DecisionMetricComparison>(metric.Comparison,false,out var comparison) ||
                        !Enum.IsDefined(comparison) || definition.Direction==1 && comparison is not
                            (DecisionMetricComparison.AtLeast or DecisionMetricComparison.GreaterThan) ||
                        definition.Direction==-1 && comparison is not (DecisionMetricComparison.AtMost or DecisionMetricComparison.LessThan))
                        throw new InvalidDataException("Criterion direction differs from the pinned definition.");
                    return new(metric.KpiId,metric.EntityId,metric.Value,comparison,definition.DefinitionId);
                }
                var target=await Metric(plan.Target);
                var guardrail=await Metric(plan.Guardrail);
                DecisionComparisonPlan? adjustment=null;
                if (plan.Comparison is { } cmp)
                {
                    var comparatorDefinition = await Definition(cmp.KpiId,cmp.EntityId,cmp.DefinitionId);
                    if (cmp.KpiId==target.KpiId || cmp.Method is not ("workload" or "comparable") ||
                        cmp.Method=="workload" && cmp.EntityId!=target.EntityId ||
                        cmp.Method=="comparable" && (DecisionFollowUpPolicy.Covers(org,cmp.EntityId,target.EntityId) ||
                            DecisionFollowUpPolicy.Covers(org,target.EntityId,cmp.EntityId)))
                        throw new InvalidDataException("Invalid approved effect comparator.");
                    adjustment=new(cmp.Method,cmp.KpiId,cmp.EntityId,comparatorDefinition.DefinitionId);
                }
                var criterion=new DecisionSuccessCriterion(target,plan.MeasurementDays,guardrail,adjustment);
                var cardHash=ConfigurationFingerprint.Of(new { replay,entry.Id,entry.Content,criterion,scopes,orgVersion,plan.Deadline });
                var card=new ReviewableDecisionCard(id.ToString(),1,authority.Id,cardHash,
                    (synthetic ? "synthetic-fixture/" : "replay-decision-validation/")+hash,
                    plan.ConfirmedBy,synthetic ? "آزمایشی — " + entry.Content : entry.Content,plan.Deadline,criterion);
                var review=new DecisionReviewCommand(plan.ConfirmationCommandId,1,cardHash,DecisionReviewAction.Confirm,null);
                var confirmed=DecisionReview.Apply(new(card,DecisionReviewStatus.Pending),review,
                    new(card.DecisionId,authority.Id,plan.ConfirmedBy,DecisionReviewAction.Confirm,"replay-grant/"+hash),
                    date,plan.ConfirmedAt);
                var tasks=DecisionFollowUpPolicy.Schedule(org,scopes,plan.Tasks.Select(t =>
                    new DecisionTaskPlan(t.Id,t.Action,t.ScopeId,t.AssigneeId,t.DueAt,t.PrerequisiteId,t.StartsMeasurement))
                    .ToArray(),plan.ConfirmedAt);
                state=new(confirmed,grant.Actor,orgVersion,scopes,tasks);
            }
            else
            {
                state=saved is null ? throw new InvalidDataException("Replay decision is missing its original approval.") :
                    JsonSerializer.Deserialize<DecisionFollowUp>(saved) ?? throw new InvalidDataException("Invalid persisted decision.");
            }
            var updates=plan.Receipts.Where(r => LocalDate(r.RecordedAt)==date)
                .OrderBy(r => r.RecordedAt).ThenBy(r => r.CommandId).ToArray();
            foreach (var receipt in updates)
            {
                if (state.OrganizationVersion!=orgVersion ||
                    state.Tasks.SingleOrDefault(t => t.Plan.Id==receipt.TaskId) is not { } task ||
                    !DecisionFollowUpPolicy.MayExecute(org,task.Plan,receipt.ActorId) ||
                    !Enum.TryParse<FollowUpTaskStatus>(receipt.Status,false,out var taskStatus) ||
                    !Enum.IsDefined(taskStatus) || receipt.ExecutedAt is { } actual && actual<plan.ConfirmedAt)
                    throw new UnauthorizedAccessException("Replay execution receipt is not authorized.");
                var prerequisite=state.Tasks.SingleOrDefault(t => t.Plan.Id==task.Plan.PrerequisiteId);
                var next=DecisionFollowUpPolicy.Record(task,
                    new(receipt.CommandId,taskStatus,receipt.ExecutedAt,receipt.EvidenceReference),
                    prerequisite,receipt.ActorId,receipt.RecordedAt);
                state=state with { Tasks=state.Tasks.Select(t => t.Plan.Id==task.Plan.Id?next:t).ToArray() };
            }
            if (day==grant.Day || updates.Length>0)
            {
                var json=JsonSerializer.Serialize(state);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO run_control.replay_decision_history(replay_id,input_id,decision_id,business_day,grant_hash,state)
                    VALUES({replay},{entry.Id},{id},{day},{hash},CAST({json} AS jsonb)) ON CONFLICT DO NOTHING
                    """,token);
                if (!await db.Database.SqlQuery<bool>($"""
                    SELECT EXISTS(SELECT 1 FROM run_control.replay_decision_history
                    WHERE replay_id={replay} AND input_id={entry.Id} AND decision_id={id}
                        AND business_day={day} AND grant_hash={hash} AND state=CAST({json} AS jsonb)) AS "Value"
                    """).SingleAsync(token))
                    throw new InvalidDataException("Replay decision conflicts with the pinned approval.");
            }
            if (day==grant.Day) applied.Add(entry.Id,id.ToString());
        }
        return applied;
    }
}
