using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using OrgPilot.BackgroundWorker.Persistence;

#nullable disable

using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.DailyAnalyticsMigrations;

[DbContext(typeof(DailyAnalyticsDbContext))]
[Migration("20261208092000_DecisionEffectSchemaModel")]
public sealed class DecisionEffectSchemaModel : Migration
{
    // Adopt the existing schema without replacing tables or changing historical migration SQL.
    protected override void Up(MigrationBuilder migrationBuilder) { }

    protected override void Down(MigrationBuilder migrationBuilder) { }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildBaseline(modelBuilder);

    internal static void BuildBaseline(ModelBuilder modelBuilder)
    {
#pragma warning disable 612, 618
            modelBuilder
                .HasDefaultSchema("report_evidence")
                .HasAnnotation("ProductVersion", "10.0.11")
                .HasAnnotation("Relational:MaxIdentifierLength", 63);

            NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredReport", b =>
                {
                    b.Property<string>("ResultId")
                        .HasColumnType("text");

                    b.Property<string>("ManagerId")
                        .HasColumnType("text");

                    b.Property<string>("Candidate")
                        .IsRequired()
                        .HasColumnType("jsonb");

                    b.Property<string>("Evidence")
                        .IsRequired()
                        .HasColumnType("jsonb");

                    b.Property<string>("EvidenceId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("OrganizationVersion")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("ReportId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("ScopeId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("TraceId")
                        .HasColumnType("text");

                    b.HasKey("ResultId", "ManagerId");

                    b.HasIndex("EvidenceId")
                        .IsUnique();

                    b.HasIndex("ReportId")
                        .IsUnique();

                    b.ToTable("internal_reports", "report_evidence", t =>
                        {
                            t.HasCheckConstraint("CK_internal_reports_TraceId", "\"TraceId\" IS NOT NULL AND \"TraceId\" ~ '^[0-9a-f]{32}$' AND \"TraceId\" <> repeat('0', 32)");
                        });
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredSignalEpisode", b =>
                {
                    b.Property<string>("ResultId")
                        .HasColumnType("text");

                    b.Property<string>("EpisodeId")
                        .HasColumnType("text");

                    b.Property<int>("EscalationHistory")
                        .HasColumnType("integer");

                    b.Property<decimal>("FirstValue")
                        .HasColumnType("numeric");

                    b.Property<string>("Key")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<int>("LastObservedDay")
                        .HasColumnType("integer");

                    b.Property<decimal>("LastValue")
                        .HasColumnType("numeric");

                    b.Property<int>("OpenedDay")
                        .HasColumnType("integer");

                    b.Property<string>("OwnerId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("ScopeId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<int>("Severity")
                        .HasColumnType("integer");

                    b.Property<int>("WarningDays")
                        .HasColumnType("integer");

                    b.HasKey("ResultId", "EpisodeId");

                    b.HasIndex("EpisodeId");

                    b.ToTable("episodes", "signals");
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredSignalEscalation", b =>
                {
                    b.Property<string>("ResultId")
                        .HasColumnType("text");

                    b.Property<string>("EpisodeId")
                        .HasColumnType("text");

                    b.Property<string>("ManagerId")
                        .HasColumnType("text");

                    b.Property<int>("Reasons")
                        .HasColumnType("integer");

                    b.HasKey("ResultId", "EpisodeId", "ManagerId");

                    b.ToTable("escalations", "signals", t =>
                        {
                            t.HasCheckConstraint("CK_escalations_Reasons", "\"Reasons\" BETWEEN 1 AND 15");
                        });
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredSignalOccurrence", b =>
                {
                    b.Property<string>("ResultId")
                        .HasColumnType("text");

                    b.Property<string>("EpisodeId")
                        .HasColumnType("text");

                    b.Property<string>("CauseReference")
                        .HasColumnType("text");

                    b.Property<decimal>("Deviation")
                        .HasColumnType("numeric");

                    b.Property<string>("Dimension")
                        .HasColumnType("text");

                    b.Property<int>("Direction")
                        .HasColumnType("integer");

                    b.Property<int>("EscalateAfterDays")
                        .HasColumnType("integer");

                    b.Property<bool>("ExecutiveWarning")
                        .HasColumnType("boolean");

                    b.Property<string>("FollowUpId")
                        .HasColumnType("text");

                    b.Property<string>("Key")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("Kind")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("KpiId")
                        .HasColumnType("text");

                    b.Property<DateOnly?>("ObservedOn")
                        .HasColumnType("date");

                    b.Property<string>("OwnerId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<int?>("Population")
                        .HasColumnType("integer");

                    b.Property<string>("QueryId")
                        .HasColumnType("text");

                    b.Property<string>("ScopeId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<int>("Severity")
                        .HasColumnType("integer");

                    b.Property<decimal>("Value")
                        .HasColumnType("numeric");

                    b.Property<string>("WorkflowObservationId")
                        .HasColumnType("text");

                    b.HasKey("ResultId", "EpisodeId");

                    b.HasIndex("ResultId", "WorkflowObservationId");

                    b.ToTable("occurrences", "signals");
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredSignalRecipient", b =>
                {
                    b.Property<string>("ResultId")
                        .HasColumnType("text");

                    b.Property<string>("EpisodeId")
                        .HasColumnType("text");

                    b.Property<string>("ManagerId")
                        .HasColumnType("text");

                    b.Property<int>("Status")
                        .HasColumnType("integer");

                    b.HasKey("ResultId", "EpisodeId", "ManagerId");

                    b.ToTable("recipients", "signals", t =>
                        {
                            t.HasCheckConstraint("CK_recipients_Status", "\"Status\" BETWEEN 1 AND 3");
                        });
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredSignalSuppression", b =>
                {
                    b.Property<string>("ResultId")
                        .HasColumnType("text");

                    b.Property<string>("EpisodeId")
                        .HasColumnType("text");

                    b.Property<string>("ManagerId")
                        .HasColumnType("text");

                    b.Property<string>("Reason")
                        .IsRequired()
                        .HasColumnType("text");

                    b.HasKey("ResultId", "EpisodeId", "ManagerId");

                    b.ToTable("suppressions", "signals");
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredDailyAnalyticsRun", b =>
                {
                    b.Property<string>("Id")
                        .HasColumnType("text");

                    b.Property<string>("ContentHash")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<DateOnly>("Cutoff")
                        .HasColumnType("date");

                    b.Property<string>("PolicyVersion")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("PredecessorId")
                        .HasColumnType("text");

                    b.Property<int>("ReportDay")
                        .HasColumnType("integer");

                    b.Property<string>("SnapshotId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("TraceId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.HasKey("Id");

                    b.HasIndex("PredecessorId");

                    b.HasIndex("SnapshotId", "PredecessorId");

                    b.ToTable("daily_results", "report_evidence");
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredWorkflowObservation", b =>
                {
                    b.Property<string>("ResultId")
                        .HasColumnType("text");

                    b.Property<string>("ObservationId")
                        .HasColumnType("text");

                    b.Property<int?>("Abandoned")
                        .HasColumnType("integer");

                    b.Property<int?>("Backlog")
                        .HasColumnType("integer");

                    b.Property<int?>("Completed")
                        .HasColumnType("integer");

                    b.Property<bool>("HasOverdue")
                        .HasColumnType("boolean");

                    b.Property<string>("Label")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<decimal?>("MedianHours")
                        .HasColumnType("numeric");

                    b.Property<string>("Name")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<int?>("Overdue")
                        .HasColumnType("integer");

                    b.Property<string>("OwnerId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("OwnerKpiId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("ScopeId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<bool>("SlaByPromise")
                        .HasColumnType("boolean");

                    b.Property<decimal?>("SlaHours")
                        .HasColumnType("numeric");

                    b.Property<int?>("SlaPopulation")
                        .HasColumnType("integer");

                    b.Property<bool>("Slow")
                        .HasColumnType("boolean");

                    b.Property<string>("SourceReferences")
                        .IsRequired()
                        .HasColumnType("jsonb");

                    b.Property<int>("Stage")
                        .HasColumnType("integer");

                    b.Property<decimal?>("TargetMedianHours")
                        .HasColumnType("numeric");

                    b.Property<int?>("WithinSla")
                        .HasColumnType("integer");

                    b.Property<string>("WorkflowId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("WorkflowOwnerId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.HasKey("ResultId", "ObservationId");

                    b.ToTable("workflow_observations", "workflow");
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredReport", b =>
                {
                    b.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredDailyAnalyticsRun", null)
                        .WithMany()
                        .HasForeignKey("ResultId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredSignalEpisode", b =>
                {
                    b.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredDailyAnalyticsRun", null)
                        .WithMany()
                        .HasForeignKey("ResultId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredSignalEscalation", b =>
                {
                    b.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredSignalRecipient", null)
                        .WithOne()
                        .HasForeignKey("OrgPilot.BackgroundWorker.Persistence.StoredSignalEscalation", "ResultId", "EpisodeId", "ManagerId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredSignalOccurrence", b =>
                {
                    b.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredSignalEpisode", null)
                        .WithOne()
                        .HasForeignKey("OrgPilot.BackgroundWorker.Persistence.StoredSignalOccurrence", "ResultId", "EpisodeId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredWorkflowObservation", null)
                        .WithMany()
                        .HasForeignKey("ResultId", "WorkflowObservationId");
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredSignalRecipient", b =>
                {
                    b.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredSignalOccurrence", null)
                        .WithMany()
                        .HasForeignKey("ResultId", "EpisodeId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredSignalSuppression", b =>
                {
                    b.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredSignalRecipient", null)
                        .WithOne()
                        .HasForeignKey("OrgPilot.BackgroundWorker.Persistence.StoredSignalSuppression", "ResultId", "EpisodeId", "ManagerId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredDailyAnalyticsRun", b =>
                {
                    b.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredDailyAnalyticsRun", null)
                        .WithMany()
                        .HasForeignKey("PredecessorId")
                        .OnDelete(DeleteBehavior.Restrict);
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredWorkflowObservation", b =>
                {
                    b.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredDailyAnalyticsRun", null)
                        .WithMany()
                        .HasForeignKey("ResultId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.EffectDecisionKeyRow", entity =>
            {
                entity.ToTable("decisions", "decision_follow_up", table =>
                {
                    table.ExcludeFromMigrations();
                });
                entity.Property<Guid>("Id").HasColumnName("id").HasColumnType("uuid").IsRequired().ValueGeneratedNever();
                entity.HasKey("Id").HasName("decisions_pkey");
            });
            
            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.EffectSnapshotKeyRow", entity =>
            {
                entity.ToTable("snapshots", "snapshots", table =>
                {
                    table.ExcludeFromMigrations();
                });
                entity.Property<string>("Id").HasColumnName("Id").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
                entity.HasKey("Id").HasName("snapshots_pkey");
            });
            
            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.EffectQueryRunKeyRow", entity =>
            {
                entity.ToTable("query_runs", "kpi", table =>
                {
                    table.ExcludeFromMigrations();
                });
                entity.Property<string>("Id").HasColumnName("Id").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
                entity.HasKey("Id").HasName("query_runs_pkey");
            });
            
            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.StoredEffectAssessmentRow", entity =>
            {
                entity.ToTable("effect_assessments", "decision_follow_up", table =>
                {
                    table.HasCheckConstraint("effect_assessments_status_check", "status IN ('too_early','insufficient_data','not_isolatable','improved','worsened','no_change')");
                    table.HasCheckConstraint("effect_assessments_assessment_check", "jsonb_typeof(assessment) = 'object'");
                });
                entity.Property<string>("AssessmentId").HasColumnName("assessment_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
                entity.Property<Guid>("DecisionId").HasColumnName("decision_id").HasColumnType("uuid").IsRequired();
                entity.Property<string>("ExecutionRef").HasColumnName("execution_ref").HasColumnType("text").IsRequired();
                entity.Property<string>("ScopeId").HasColumnName("scope_id").HasColumnType("text").IsRequired();
                entity.Property<string>("SnapshotId").HasColumnName("snapshot_id").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
                entity.Property<DateOnly>("EvaluatedThrough").HasColumnName("evaluated_through").HasColumnType("date").IsRequired();
                entity.Property<string>("Status").HasColumnName("status").HasColumnType("text").IsRequired();
                entity.Property<string>("Assessment").HasColumnName("assessment").HasColumnType("jsonb").IsRequired();
                entity.Property<DateTimeOffset>("RecordedAt").HasColumnName("recorded_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()").ValueGeneratedOnAdd();
                entity.HasKey("AssessmentId").HasName("effect_assessments_pkey");
                entity.HasIndex(new[] { "DecisionId", "EvaluatedThrough", "RecordedAt" }).HasDatabaseName("assessments_by_decision").IsDescending(false, true, true);
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.Models.EffectDecisionKeyRow", null).WithMany()
                    .HasForeignKey("DecisionId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("effect_assessments_decision_id_fkey");
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.Models.EffectSnapshotKeyRow", null).WithMany()
                    .HasForeignKey("SnapshotId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("effect_assessments_snapshot_id_fkey");
            });
            
            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredDailyAnalyticsRun", entity =>
            {
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.Models.EffectSnapshotKeyRow", null).WithMany().HasForeignKey("SnapshotId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_daily_results_snapshot");
            });
            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredSignalOccurrence", entity =>
            {
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.Models.EffectQueryRunKeyRow", null).WithMany().HasForeignKey("QueryId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_occurrences_query_run");
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredWorkflowObservation", null).WithMany().HasForeignKey("ResultId", "CauseReference")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_occurrences_cause");
            });
#pragma warning restore 612, 618
    }
}
