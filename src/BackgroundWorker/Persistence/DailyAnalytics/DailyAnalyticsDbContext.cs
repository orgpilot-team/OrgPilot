using Microsoft.EntityFrameworkCore;
using OrgPilot.BackgroundWorker.Persistence.Models;
using OrgPilot.BackgroundWorker.Modules.Signals;

namespace OrgPilot.BackgroundWorker.Persistence;

internal sealed record StoredDailyAnalyticsRun(string Id, string SnapshotId, string? PredecessorId, string PolicyVersion,
    int ReportDay, DateOnly Cutoff, string ContentHash, string TraceId);
internal sealed record StoredWorkflowObservation(string ResultId, string ObservationId, string WorkflowId, string Name,
    int Stage, string Label, string ScopeId, string OwnerId, string WorkflowOwnerId, string OwnerKpiId, decimal? SlaHours,
    bool SlaByPromise, decimal? TargetMedianHours, int? Completed, decimal? MedianHours, int? WithinSla,
    int? SlaPopulation, int? Backlog, int? Overdue, int? Abandoned, bool Slow, bool HasOverdue, string SourceReferences);
internal sealed record StoredSignalEpisode(string ResultId, string EpisodeId, string Key, string OwnerId, string ScopeId,
    int OpenedDay, decimal FirstValue, decimal LastValue, SignalSeverity Severity, int WarningDays,
    EscalationReason EscalationHistory, int LastObservedDay);
internal sealed record StoredSignalOccurrence(string ResultId, string EpisodeId, string Key, string? KpiId, string? Dimension,
    string Kind, string ScopeId, string OwnerId, int Direction, decimal Value, decimal Deviation, SignalSeverity Severity,
    int EscalateAfterDays, bool ExecutiveWarning, int? Population, string? CauseReference, string? QueryId,
    string? WorkflowObservationId, string? FollowUpId, DateOnly? ObservedOn);
internal sealed record StoredSignalRecipient(string ResultId, string EpisodeId, string ManagerId, SignalStatus Status);
internal sealed record StoredSignalEscalation(string ResultId, string EpisodeId, string ManagerId, EscalationReason Reasons);
internal sealed record StoredSignalSuppression(string ResultId, string EpisodeId, string ManagerId, string Reason);
internal sealed record StoredReport(string ResultId, string ManagerId, string ScopeId, string OrganizationVersion,
    string ReportId, string EvidenceId, string Candidate, string Evidence, string? TraceId);

internal sealed record StoredReportChartSet(string ResultId, string ManagerId, string ReportId,
    string VersionRef, string ScopeId, string SnapshotId, string EvidenceId, string PolicyVersion,
    string ContentJson, string ContentHash);

public sealed class DailyAnalyticsDbContext(DbContextOptions<DailyAnalyticsDbContext> options) : DbContext(options)
{
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Conventions.Remove(typeof(Microsoft.EntityFrameworkCore.Metadata.Conventions.ForeignKeyIndexConvention));

    protected override void OnModelCreating(ModelBuilder model)
    {
        DecisionEffectMapping.Configure(model);
        model.HasDefaultSchema("report_evidence");
        model.Entity<StoredDailyAnalyticsRun>(entity =>
        {
            entity.ToTable("daily_results");
            entity.HasKey(x => x.Id);
            entity.HasOne<StoredDailyAnalyticsRun>().WithMany().HasForeignKey(x => x.PredecessorId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x => x.PredecessorId);
            entity.HasIndex(x => new { x.SnapshotId, x.PredecessorId });
        });
        model.Entity<StoredWorkflowObservation>(entity =>
        {
            entity.ToTable("workflow_observations", "workflow");
            entity.HasKey(x => new { x.ResultId, x.ObservationId });
            entity.Property(x => x.SourceReferences).HasColumnType("jsonb");
            entity.HasOne<StoredDailyAnalyticsRun>().WithMany().HasForeignKey(x => x.ResultId);
        });
        model.Entity<StoredSignalEpisode>(entity =>
        {
            entity.ToTable("episodes", "signals");
            entity.HasKey(x => new { x.ResultId, x.EpisodeId });
            entity.HasIndex(x => x.EpisodeId);
            entity.HasOne<StoredDailyAnalyticsRun>().WithMany().HasForeignKey(x => x.ResultId);
        });
        model.Entity<StoredSignalOccurrence>(entity =>
        {
            entity.ToTable("occurrences", "signals");
            entity.HasKey(x => new { x.ResultId, x.EpisodeId });
            entity.HasOne<StoredSignalEpisode>().WithOne()
                .HasForeignKey<StoredSignalOccurrence>(x => new { x.ResultId, x.EpisodeId });
            entity.HasOne<StoredWorkflowObservation>().WithMany()
                .HasForeignKey(x => new { x.ResultId, x.WorkflowObservationId });
            entity.HasIndex(x => new { x.ResultId, x.WorkflowObservationId });
        });
        model.Entity<StoredSignalRecipient>(entity =>
        {
            entity.ToTable("recipients", "signals",
                table => table.HasCheckConstraint("CK_recipients_Status", "\"Status\" BETWEEN 1 AND 3"));
            entity.HasKey(x => new { x.ResultId, x.EpisodeId, x.ManagerId });
            entity.HasOne<StoredSignalOccurrence>().WithMany().HasForeignKey(x => new { x.ResultId, x.EpisodeId });
        });
        model.Entity<StoredSignalEscalation>(entity =>
        {
            entity.ToTable("escalations", "signals",
                table => table.HasCheckConstraint("CK_escalations_Reasons", "\"Reasons\" BETWEEN 1 AND 15"));
            entity.HasKey(x => new { x.ResultId, x.EpisodeId, x.ManagerId });
            entity.HasOne<StoredSignalRecipient>().WithOne()
                .HasForeignKey<StoredSignalEscalation>(x => new { x.ResultId, x.EpisodeId, x.ManagerId });
        });
        model.Entity<StoredSignalSuppression>(entity =>
        {
            entity.ToTable("suppressions", "signals");
            entity.HasKey(x => new { x.ResultId, x.EpisodeId, x.ManagerId });
            entity.HasOne<StoredSignalRecipient>().WithOne()
                .HasForeignKey<StoredSignalSuppression>(x => new { x.ResultId, x.EpisodeId, x.ManagerId });
        });
        model.Entity<StoredReportChartSet>(entity =>
        {
            entity.ToTable("report_chart_sets", table =>
            {
                table.HasCheckConstraint("CK_report_chart_sets_VersionRef", "\"VersionRef\" = 'report-version/' || \"ReportId\"");
                table.HasCheckConstraint("CK_report_chart_sets_ContentHash", "\"ContentHash\" ~ '^[0-9a-f]{64}
        {
            entity.ToTable("internal_reports", table => table.HasCheckConstraint("CK_internal_reports_TraceId",
                "\"TraceId\" IS NOT NULL AND \"TraceId\" ~ '^[0-9a-f]{32}$' AND \"TraceId\" <> repeat('0', 32)"));
            entity.HasKey(x => new { x.ResultId, x.ManagerId });
            entity.HasIndex(x => x.ReportId).IsUnique();
            entity.HasIndex(x => x.EvidenceId).IsUnique();
            entity.Property(x => x.Candidate).HasColumnType("jsonb");
            entity.Property(x => x.Evidence).HasColumnType("jsonb");
            entity.HasOne<StoredDailyAnalyticsRun>().WithMany().HasForeignKey(x => x.ResultId);
        });
    }
}
");
            });
            entity.HasKey(x => new { x.ResultId, x.ManagerId });
            entity.HasIndex(x => x.VersionRef).IsUnique();
            entity.HasOne<StoredReport>().WithOne().HasForeignKey<StoredReportChartSet>(x => new { x.ResultId, x.ManagerId })
                .OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<StoredReport>(entity =>
        {
            entity.ToTable("internal_reports", table => table.HasCheckConstraint("CK_internal_reports_TraceId",
                "\"TraceId\" IS NOT NULL AND \"TraceId\" ~ '^[0-9a-f]{32}$' AND \"TraceId\" <> repeat('0', 32)"));
            entity.HasKey(x => new { x.ResultId, x.ManagerId });
            entity.HasIndex(x => x.ReportId).IsUnique();
            entity.HasIndex(x => x.EvidenceId).IsUnique();
            entity.Property(x => x.Candidate).HasColumnType("jsonb");
            entity.Property(x => x.Evidence).HasColumnType("jsonb");
            entity.HasOne<StoredDailyAnalyticsRun>().WithMany().HasForeignKey(x => x.ResultId);
        });
    }
}
