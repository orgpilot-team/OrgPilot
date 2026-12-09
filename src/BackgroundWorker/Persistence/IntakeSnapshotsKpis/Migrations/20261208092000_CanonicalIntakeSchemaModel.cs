using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using OrgPilot.BackgroundWorker.Persistence;

#nullable disable

using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261208092000_CanonicalIntakeSchemaModel")]
public sealed class CanonicalIntakeSchemaModel : Migration
{
    // Adopt the existing schema without replacing tables or changing historical migration SQL.
    protected override void Up(MigrationBuilder migrationBuilder) { }

    protected override void Down(MigrationBuilder migrationBuilder) { }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildBaseline(modelBuilder);

    internal static void BuildBaseline(ModelBuilder modelBuilder)
    {
#pragma warning disable 612, 618
            modelBuilder
                .HasDefaultSchema("intake")
                .HasAnnotation("ProductVersion", "10.0.11")
                .HasAnnotation("Relational:MaxIdentifierLength", 63);

            NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredBatch", b =>
                {
                    b.Property<string>("Id")
                        .HasMaxLength(64)
                        .HasColumnType("character varying(64)");

                    b.Property<int>("DropDay")
                        .HasColumnType("integer");

                    b.Property<string>("Payload")
                        .IsRequired()
                        .HasColumnType("jsonb");

                    b.Property<string>("TraceId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.HasKey("Id")
                        .HasName("batches_pkey");

                    b.HasIndex("DropDay");

                    b.ToTable("batches", "intake");
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredDefinition", b =>
                {
                    b.Property<string>("Id")
                        .HasMaxLength(64)
                        .HasColumnType("character varying(64)");

                    b.Property<decimal?>("Crit")
                        .HasColumnType("numeric");

                    b.PrimitiveCollection<string[]>("Dependencies")
                        .IsRequired()
                        .HasColumnType("text[]");

                    b.Property<string>("DictionaryHash")
                        .IsRequired()
                        .HasMaxLength(64)
                        .HasColumnType("character varying(64)");

                    b.Property<string>("Dimension")
                        .HasColumnType("text");

                    b.Property<int>("Direction")
                        .HasColumnType("integer");

                    b.Property<string>("EntityId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<int>("EscalateAfterDays")
                        .HasColumnType("integer");

                    b.Property<string>("KpiId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("Name")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("Owner")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("PostgreSql")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<int?>("Precision")
                        .HasColumnType("integer");

                    b.Property<string>("ReferenceSql")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("Rule")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<decimal?>("Target")
                        .HasColumnType("numeric");

                    b.Property<string>("Unit")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<decimal?>("Warn")
                        .HasColumnType("numeric");

                    b.Property<int>("Window")
                        .HasColumnType("integer");

                    b.HasKey("Id")
                        .HasName("definitions_pkey");

                    b.HasIndex("KpiId");

                    b.ToTable("definitions", "kpi", t =>
                        {
                            t.HasCheckConstraint("CK_definitions_Direction", "\"Direction\" IN (-1, 1)");

                            t.HasCheckConstraint("CK_definitions_EscalateAfterDays", "\"EscalateAfterDays\" >= 0");
                        });
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredKpiPoint", b =>
                {
                    b.Property<string>("QueryId")
                        .HasMaxLength(64)
                        .HasColumnType("character varying(64)");

                    b.Property<int>("Ordinal")
                        .HasColumnType("integer");

                    b.Property<DateOnly>("Date")
                        .HasColumnType("date");

                    b.Property<string>("Dimension")
                        .HasColumnType("text");

                    b.Property<string>("Status")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<decimal?>("Value")
                        .HasColumnType("numeric");

                    b.HasKey("QueryId", "Ordinal");

                    b.HasIndex("QueryId", "Date", "Dimension");

                    b.ToTable("query_points", "kpi", table => table.HasCheckConstraint("CK_query_points_Status",
                        "\"Status\" IN ('available', 'data_unavailable', 'no_population')"));
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredKpiRun", b =>
                {
                    b.Property<string>("Id")
                        .HasMaxLength(64)
                        .HasColumnType("character varying(64)");

                    b.Property<string>("DefinitionId")
                        .IsRequired()
                        .HasMaxLength(64)
                        .HasColumnType("character varying(64)");

                    b.Property<string>("KpiId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<int?>("Precision")
                        .HasColumnType("integer");

                    b.Property<string>("ProjectionHash")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("ResultHash")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("SnapshotId")
                        .IsRequired()
                        .HasMaxLength(64)
                        .HasColumnType("character varying(64)");

                    b.Property<string>("Sql")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("TraceId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("Unit")
                        .IsRequired()
                        .HasColumnType("text");

                    b.HasKey("Id")
                        .HasName("query_runs_pkey");

                    b.HasIndex("DefinitionId");

                    b.HasIndex("SnapshotId", "DefinitionId")
                        .IsUnique();

                    b.ToTable("query_runs", "kpi");
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredParityReceipt", b =>
                {
                    b.Property<string>("Id")
                        .HasMaxLength(64)
                        .HasColumnType("character varying(64)");

                    b.Property<string>("DefinitionId")
                        .IsRequired()
                        .HasMaxLength(64)
                        .HasColumnType("character varying(64)");

                    b.PrimitiveCollection<string[]>("Differences")
                        .IsRequired()
                        .HasColumnType("text[]");

                    b.Property<bool>("Passed")
                        .HasColumnType("boolean");

                    b.Property<string>("PostgreSqlHash")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<int>("ProductCount")
                        .HasColumnType("integer");

                    b.Property<string>("ProductResultHash")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("ProjectionHash")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<int>("ReferenceCount")
                        .HasColumnType("integer");

                    b.Property<string>("ReferenceResultHash")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("ReferenceSqlHash")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("SnapshotId")
                        .IsRequired()
                        .HasMaxLength(64)
                        .HasColumnType("character varying(64)");

                    b.Property<string>("TraceId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.HasKey("Id")
                        .HasName("parity_receipts_pkey");

                    b.HasIndex("DefinitionId");

                    b.HasIndex("SnapshotId");

                    b.ToTable("parity_receipts", "kpi");
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredSnapshot", b =>
                {
                    b.Property<string>("Id")
                        .HasMaxLength(64)
                        .HasColumnType("character varying(64)");

                    b.Property<string>("Payload")
                        .IsRequired()
                        .HasColumnType("jsonb");

                    b.Property<int>("ReportDay")
                        .HasColumnType("integer");

                    b.Property<string>("TraceId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.HasKey("Id")
                        .HasName("snapshots_pkey");

                    b.HasIndex("ReportDay");

                    b.ToTable("snapshots", "snapshots");
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredSnapshotBatch", b =>
                {
                    b.Property<string>("SnapshotId")
                        .HasMaxLength(64)
                        .HasColumnType("character varying(64)");

                    b.Property<int>("Ordinal")
                        .HasColumnType("integer");

                    b.Property<string>("BatchId")
                        .IsRequired()
                        .HasMaxLength(64)
                        .HasColumnType("character varying(64)");

                    b.HasKey("SnapshotId", "Ordinal");

                    b.HasIndex("BatchId");

                    b.HasIndex("SnapshotId", "BatchId")
                        .IsUnique();

                    b.ToTable("batch_refs", "snapshots");
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredKpiPoint", b =>
                {
                    b.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredKpiRun", null)
                        .WithMany()
                        .HasForeignKey("QueryId")
                        .OnDelete(DeleteBehavior.NoAction)
                        .IsRequired();
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredKpiRun", b =>
                {
                    b.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredDefinition", null)
                        .WithMany()
                        .HasForeignKey("DefinitionId")
                        .OnDelete(DeleteBehavior.NoAction)
                        .IsRequired()
                        .HasConstraintName("query_runs_DefinitionId_fkey");

                    b.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredSnapshot", null)
                        .WithMany()
                        .HasForeignKey("SnapshotId")
                        .OnDelete(DeleteBehavior.NoAction)
                        .IsRequired()
                        .HasConstraintName("query_runs_SnapshotId_fkey");
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredParityReceipt", b =>
                {
                    b.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredDefinition", null)
                        .WithMany()
                        .HasForeignKey("DefinitionId")
                        .OnDelete(DeleteBehavior.NoAction)
                        .IsRequired()
                        .HasConstraintName("parity_receipts_DefinitionId_fkey");

                    b.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredSnapshot", null)
                        .WithMany()
                        .HasForeignKey("SnapshotId")
                        .OnDelete(DeleteBehavior.NoAction)
                        .IsRequired();
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.StoredSnapshotBatch", b =>
                {
                    b.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredBatch", null)
                        .WithMany()
                        .HasForeignKey("BatchId")
                        .OnDelete(DeleteBehavior.NoAction)
                        .IsRequired();

                    b.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredSnapshot", null)
                        .WithMany()
                        .HasForeignKey("SnapshotId")
                        .OnDelete(DeleteBehavior.NoAction)
                        .IsRequired();
                });

            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.CanonicalOrdersRow", entity =>
            {
                entity.ToTable("orders", "intake", table =>
                {
                    table.HasCheckConstraint("orders_RecordNumber_check", "\"RecordNumber\" > 0");
                    table.HasCheckConstraint("orders_ArchiveSize_check", "\"ArchiveSize\" >= 0");
                });
                entity.Property<string>("BatchId").HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
                entity.Property<int>("RecordNumber").HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
                entity.Property<string>("Key").HasColumnName("Key").HasColumnType("text").IsRequired();
                entity.Property<DateOnly>("EffectiveDate").HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
                entity.Property<string>("SchemaVersion").HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
                entity.Property<string>("ArchiveSha256").HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
                entity.Property<long>("ArchiveSize").HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
                entity.Property<string>("OrderId").HasColumnName("order_id").HasColumnType("text").IsRequired();
                entity.Property<DateTime>("CreatedAt").HasColumnName("created_at").HasColumnType("timestamp without time zone").IsRequired();
                entity.Property<string>("Channel").HasColumnName("channel").HasColumnType("text").IsRequired();
                entity.Property<string>("City").HasColumnName("city").HasColumnType("text").IsRequired();
                entity.Property<string>("Category").HasColumnName("category").HasColumnType("text").IsRequired();
                entity.Property<long>("Items").HasColumnName("items").HasColumnType("bigint").IsRequired();
                entity.Property<long>("OrderValueToman").HasColumnName("order_value_toman").HasColumnType("bigint").IsRequired();
                entity.Property<string>("CustomerId").HasColumnName("customer_id").HasColumnType("text").IsRequired();
                entity.Property<string>("CampaignId").HasColumnName("campaign_id").HasColumnType("text").IsRequired(false);
                entity.Property<DateTime?>("PromisedBy").HasColumnName("promised_by").HasColumnType("timestamp without time zone").IsRequired(false);
                entity.HasKey("BatchId", "RecordNumber").HasName("orders_pkey");
                entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("orders_EffectiveDate_Key_idx");
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredBatch", null).WithMany()
                    .HasForeignKey("BatchId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("orders_BatchId_fkey");
            });
            
            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.CanonicalOrderEventsRow", entity =>
            {
                entity.ToTable("order_events", "intake", table =>
                {
                    table.HasCheckConstraint("order_events_RecordNumber_check", "\"RecordNumber\" > 0");
                    table.HasCheckConstraint("order_events_ArchiveSize_check", "\"ArchiveSize\" >= 0");
                });
                entity.Property<string>("BatchId").HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
                entity.Property<int>("RecordNumber").HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
                entity.Property<string>("Key").HasColumnName("Key").HasColumnType("text").IsRequired();
                entity.Property<DateOnly>("EffectiveDate").HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
                entity.Property<string>("SchemaVersion").HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
                entity.Property<string>("ArchiveSha256").HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
                entity.Property<long>("ArchiveSize").HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
                entity.Property<string>("OrderId").HasColumnName("order_id").HasColumnType("text").IsRequired();
                entity.Property<string>("Event").HasColumnName("event").HasColumnType("text").IsRequired();
                entity.Property<DateTime>("At").HasColumnName("at").HasColumnType("timestamp without time zone").IsRequired();
                entity.Property<string>("ActorTeam").HasColumnName("actor_team").HasColumnType("text").IsRequired();
                entity.Property<long?>("AmountToman").HasColumnName("amount_toman").HasColumnType("bigint").IsRequired(false);
                entity.HasKey("BatchId", "RecordNumber").HasName("order_events_pkey");
                entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("order_events_EffectiveDate_Key_idx");
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredBatch", null).WithMany()
                    .HasForeignKey("BatchId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("order_events_BatchId_fkey");
            });
            
            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.CanonicalWebSessionsRow", entity =>
            {
                entity.ToTable("web_sessions", "intake", table =>
                {
                    table.HasCheckConstraint("web_sessions_RecordNumber_check", "\"RecordNumber\" > 0");
                    table.HasCheckConstraint("web_sessions_ArchiveSize_check", "\"ArchiveSize\" >= 0");
                });
                entity.Property<string>("BatchId").HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
                entity.Property<int>("RecordNumber").HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
                entity.Property<string>("Key").HasColumnName("Key").HasColumnType("text").IsRequired();
                entity.Property<DateOnly>("EffectiveDate").HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
                entity.Property<string>("SchemaVersion").HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
                entity.Property<string>("ArchiveSha256").HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
                entity.Property<long>("ArchiveSize").HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
                entity.Property<DateOnly>("Date").HasColumnName("date").HasColumnType("date").IsRequired();
                entity.Property<string>("Channel").HasColumnName("channel").HasColumnType("text").IsRequired();
                entity.Property<long>("Sessions").HasColumnName("sessions").HasColumnType("bigint").IsRequired();
                entity.HasKey("BatchId", "RecordNumber").HasName("web_sessions_pkey");
                entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("web_sessions_EffectiveDate_Key_idx");
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredBatch", null).WithMany()
                    .HasForeignKey("BatchId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("web_sessions_BatchId_fkey");
            });
            
            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.CanonicalTicketsRow", entity =>
            {
                entity.ToTable("tickets", "intake", table =>
                {
                    table.HasCheckConstraint("tickets_RecordNumber_check", "\"RecordNumber\" > 0");
                    table.HasCheckConstraint("tickets_ArchiveSize_check", "\"ArchiveSize\" >= 0");
                });
                entity.Property<string>("BatchId").HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
                entity.Property<int>("RecordNumber").HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
                entity.Property<string>("Key").HasColumnName("Key").HasColumnType("text").IsRequired();
                entity.Property<DateOnly>("EffectiveDate").HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
                entity.Property<string>("SchemaVersion").HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
                entity.Property<string>("ArchiveSha256").HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
                entity.Property<long>("ArchiveSize").HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
                entity.Property<string>("TicketId").HasColumnName("ticket_id").HasColumnType("text").IsRequired();
                entity.Property<DateTime>("CreatedAt").HasColumnName("created_at").HasColumnType("timestamp without time zone").IsRequired();
                entity.Property<string>("Category").HasColumnName("category").HasColumnType("text").IsRequired();
                entity.Property<string>("TeamId").HasColumnName("team_id").HasColumnType("text").IsRequired();
                entity.Property<string>("OrderId").HasColumnName("order_id").HasColumnType("text").IsRequired(false);
                entity.Property<string>("Channel").HasColumnName("channel").HasColumnType("text").IsRequired();
                entity.Property<string>("TextFa").HasColumnName("text_fa").HasColumnType("text").IsRequired();
                entity.HasKey("BatchId", "RecordNumber").HasName("tickets_pkey");
                entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("tickets_EffectiveDate_Key_idx");
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredBatch", null).WithMany()
                    .HasForeignKey("BatchId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("tickets_BatchId_fkey");
            });
            
            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.CanonicalTicketEventsRow", entity =>
            {
                entity.ToTable("ticket_events", "intake", table =>
                {
                    table.HasCheckConstraint("ticket_events_RecordNumber_check", "\"RecordNumber\" > 0");
                    table.HasCheckConstraint("ticket_events_ArchiveSize_check", "\"ArchiveSize\" >= 0");
                });
                entity.Property<string>("BatchId").HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
                entity.Property<int>("RecordNumber").HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
                entity.Property<string>("Key").HasColumnName("Key").HasColumnType("text").IsRequired();
                entity.Property<DateOnly>("EffectiveDate").HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
                entity.Property<string>("SchemaVersion").HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
                entity.Property<string>("ArchiveSha256").HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
                entity.Property<long>("ArchiveSize").HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
                entity.Property<string>("TicketId").HasColumnName("ticket_id").HasColumnType("text").IsRequired();
                entity.Property<string>("Event").HasColumnName("event").HasColumnType("text").IsRequired();
                entity.Property<DateTime>("At").HasColumnName("at").HasColumnType("timestamp without time zone").IsRequired();
                entity.Property<string>("StaffId").HasColumnName("staff_id").HasColumnType("text").IsRequired(false);
                entity.HasKey("BatchId", "RecordNumber").HasName("ticket_events_pkey");
                entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("ticket_events_EffectiveDate_Key_idx");
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredBatch", null).WithMany()
                    .HasForeignKey("BatchId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("ticket_events_BatchId_fkey");
            });
            
            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.CanonicalCsatRow", entity =>
            {
                entity.ToTable("csat", "intake", table =>
                {
                    table.HasCheckConstraint("csat_RecordNumber_check", "\"RecordNumber\" > 0");
                    table.HasCheckConstraint("csat_ArchiveSize_check", "\"ArchiveSize\" >= 0");
                });
                entity.Property<string>("BatchId").HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
                entity.Property<int>("RecordNumber").HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
                entity.Property<string>("Key").HasColumnName("Key").HasColumnType("text").IsRequired();
                entity.Property<DateOnly>("EffectiveDate").HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
                entity.Property<string>("SchemaVersion").HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
                entity.Property<string>("ArchiveSha256").HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
                entity.Property<long>("ArchiveSize").HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
                entity.Property<string>("TicketId").HasColumnName("ticket_id").HasColumnType("text").IsRequired();
                entity.Property<DateTime>("AnsweredAt").HasColumnName("answered_at").HasColumnType("timestamp without time zone").IsRequired();
                entity.Property<long>("Score").HasColumnName("score").HasColumnType("bigint").IsRequired();
                entity.HasKey("BatchId", "RecordNumber").HasName("csat_pkey");
                entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("csat_EffectiveDate_Key_idx");
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredBatch", null).WithMany()
                    .HasForeignKey("BatchId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("csat_BatchId_fkey");
            });
            
            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.CanonicalCrmLeadsRow", entity =>
            {
                entity.ToTable("crm_leads", "intake", table =>
                {
                    table.HasCheckConstraint("crm_leads_RecordNumber_check", "\"RecordNumber\" > 0");
                    table.HasCheckConstraint("crm_leads_ArchiveSize_check", "\"ArchiveSize\" >= 0");
                });
                entity.Property<string>("BatchId").HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
                entity.Property<int>("RecordNumber").HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
                entity.Property<string>("Key").HasColumnName("Key").HasColumnType("text").IsRequired();
                entity.Property<DateOnly>("EffectiveDate").HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
                entity.Property<string>("SchemaVersion").HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
                entity.Property<string>("ArchiveSha256").HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
                entity.Property<long>("ArchiveSize").HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
                entity.Property<string>("LeadId").HasColumnName("lead_id").HasColumnType("text").IsRequired();
                entity.Property<string>("Source").HasColumnName("source").HasColumnType("text").IsRequired();
                entity.Property<DateTime>("CreatedAt").HasColumnName("created_at").HasColumnType("timestamp without time zone").IsRequired();
                entity.HasKey("BatchId", "RecordNumber").HasName("crm_leads_pkey");
                entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("crm_leads_EffectiveDate_Key_idx");
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredBatch", null).WithMany()
                    .HasForeignKey("BatchId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("crm_leads_BatchId_fkey");
            });
            
            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.CanonicalCrmLeadEventsRow", entity =>
            {
                entity.ToTable("crm_lead_events", "intake", table =>
                {
                    table.HasCheckConstraint("crm_lead_events_RecordNumber_check", "\"RecordNumber\" > 0");
                    table.HasCheckConstraint("crm_lead_events_ArchiveSize_check", "\"ArchiveSize\" >= 0");
                });
                entity.Property<string>("BatchId").HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
                entity.Property<int>("RecordNumber").HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
                entity.Property<string>("Key").HasColumnName("Key").HasColumnType("text").IsRequired();
                entity.Property<DateOnly>("EffectiveDate").HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
                entity.Property<string>("SchemaVersion").HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
                entity.Property<string>("ArchiveSha256").HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
                entity.Property<long>("ArchiveSize").HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
                entity.Property<string>("LeadId").HasColumnName("lead_id").HasColumnType("text").IsRequired();
                entity.Property<string>("Event").HasColumnName("event").HasColumnType("text").IsRequired();
                entity.Property<DateTime>("At").HasColumnName("at").HasColumnType("timestamp without time zone").IsRequired();
                entity.Property<decimal?>("ContractValueToman").HasColumnName("contract_value_toman").HasColumnType("numeric").IsRequired(false);
                entity.HasKey("BatchId", "RecordNumber").HasName("crm_lead_events_pkey");
                entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("crm_lead_events_EffectiveDate_Key_idx");
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredBatch", null).WithMany()
                    .HasForeignKey("BatchId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("crm_lead_events_BatchId_fkey");
            });
            
            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.CanonicalMktDailyRow", entity =>
            {
                entity.ToTable("mkt_daily", "intake", table =>
                {
                    table.HasCheckConstraint("mkt_daily_RecordNumber_check", "\"RecordNumber\" > 0");
                    table.HasCheckConstraint("mkt_daily_ArchiveSize_check", "\"ArchiveSize\" >= 0");
                });
                entity.Property<string>("BatchId").HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
                entity.Property<int>("RecordNumber").HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
                entity.Property<string>("Key").HasColumnName("Key").HasColumnType("text").IsRequired();
                entity.Property<DateOnly>("EffectiveDate").HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
                entity.Property<string>("SchemaVersion").HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
                entity.Property<string>("ArchiveSha256").HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
                entity.Property<long>("ArchiveSize").HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
                entity.Property<DateOnly>("Date").HasColumnName("date").HasColumnType("date").IsRequired();
                entity.Property<string>("Source").HasColumnName("source").HasColumnType("text").IsRequired();
                entity.Property<long>("SpendToman").HasColumnName("spend_toman").HasColumnType("bigint").IsRequired();
                entity.Property<long>("Impressions").HasColumnName("impressions").HasColumnType("bigint").IsRequired();
                entity.Property<long>("Clicks").HasColumnName("clicks").HasColumnType("bigint").IsRequired();
                entity.Property<long>("Leads").HasColumnName("leads").HasColumnType("bigint").IsRequired();
                entity.HasKey("BatchId", "RecordNumber").HasName("mkt_daily_pkey");
                entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("mkt_daily_EffectiveDate_Key_idx");
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredBatch", null).WithMany()
                    .HasForeignKey("BatchId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("mkt_daily_BatchId_fkey");
            });
            
            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.CanonicalTasksRow", entity =>
            {
                entity.ToTable("tasks", "intake", table =>
                {
                    table.HasCheckConstraint("tasks_RecordNumber_check", "\"RecordNumber\" > 0");
                    table.HasCheckConstraint("tasks_ArchiveSize_check", "\"ArchiveSize\" >= 0");
                });
                entity.Property<string>("BatchId").HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
                entity.Property<int>("RecordNumber").HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
                entity.Property<string>("Key").HasColumnName("Key").HasColumnType("text").IsRequired();
                entity.Property<DateOnly>("EffectiveDate").HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
                entity.Property<string>("SchemaVersion").HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
                entity.Property<string>("ArchiveSha256").HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
                entity.Property<long>("ArchiveSize").HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
                entity.Property<string>("TaskId").HasColumnName("task_id").HasColumnType("text").IsRequired();
                entity.Property<string>("TeamId").HasColumnName("team_id").HasColumnType("text").IsRequired();
                entity.Property<string>("OwnerId").HasColumnName("owner_id").HasColumnType("text").IsRequired();
                entity.Property<DateTime>("CreatedAt").HasColumnName("created_at").HasColumnType("timestamp without time zone").IsRequired();
                entity.Property<DateOnly>("DueDate").HasColumnName("due_date").HasColumnType("date").IsRequired();
                entity.Property<string>("TitleFa").HasColumnName("title_fa").HasColumnType("text").IsRequired();
                entity.Property<string>("BlockerFa").HasColumnName("blocker_fa").HasColumnType("text").IsRequired(false);
                entity.HasKey("BatchId", "RecordNumber").HasName("tasks_pkey");
                entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("tasks_EffectiveDate_Key_idx");
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredBatch", null).WithMany()
                    .HasForeignKey("BatchId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("tasks_BatchId_fkey");
            });
            
            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.CanonicalTaskEventsRow", entity =>
            {
                entity.ToTable("task_events", "intake", table =>
                {
                    table.HasCheckConstraint("task_events_RecordNumber_check", "\"RecordNumber\" > 0");
                    table.HasCheckConstraint("task_events_ArchiveSize_check", "\"ArchiveSize\" >= 0");
                });
                entity.Property<string>("BatchId").HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
                entity.Property<int>("RecordNumber").HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
                entity.Property<string>("Key").HasColumnName("Key").HasColumnType("text").IsRequired();
                entity.Property<DateOnly>("EffectiveDate").HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
                entity.Property<string>("SchemaVersion").HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
                entity.Property<string>("ArchiveSha256").HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
                entity.Property<long>("ArchiveSize").HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
                entity.Property<string>("TaskId").HasColumnName("task_id").HasColumnType("text").IsRequired();
                entity.Property<string>("Event").HasColumnName("event").HasColumnType("text").IsRequired();
                entity.Property<DateTime>("At").HasColumnName("at").HasColumnType("timestamp without time zone").IsRequired();
                entity.HasKey("BatchId", "RecordNumber").HasName("task_events_pkey");
                entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("task_events_EffectiveDate_Key_idx");
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredBatch", null).WithMany()
                    .HasForeignKey("BatchId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("task_events_BatchId_fkey");
            });
            
            modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.CanonicalStaffAvailabilityRow", entity =>
            {
                entity.ToTable("staff_availability", "intake", table =>
                {
                    table.HasCheckConstraint("staff_availability_RecordNumber_check", "\"RecordNumber\" > 0");
                    table.HasCheckConstraint("staff_availability_ArchiveSize_check", "\"ArchiveSize\" >= 0");
                });
                entity.Property<string>("BatchId").HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
                entity.Property<int>("RecordNumber").HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
                entity.Property<string>("Key").HasColumnName("Key").HasColumnType("text").IsRequired();
                entity.Property<DateOnly>("EffectiveDate").HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
                entity.Property<string>("SchemaVersion").HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
                entity.Property<string>("ArchiveSha256").HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
                entity.Property<long>("ArchiveSize").HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
                entity.Property<DateOnly>("Date").HasColumnName("date").HasColumnType("date").IsRequired();
                entity.Property<string>("StaffId").HasColumnName("staff_id").HasColumnType("text").IsRequired();
                entity.Property<string>("TeamId").HasColumnName("team_id").HasColumnType("text").IsRequired();
                entity.Property<string>("Status").HasColumnName("status").HasColumnType("text").IsRequired();
                entity.HasKey("BatchId", "RecordNumber").HasName("staff_availability_pkey");
                entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("staff_availability_EffectiveDate_Key_idx");
                entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredBatch", null).WithMany()
                    .HasForeignKey("BatchId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("staff_availability_BatchId_fkey");
            });
            

#pragma warning restore 612, 618
    }
}
