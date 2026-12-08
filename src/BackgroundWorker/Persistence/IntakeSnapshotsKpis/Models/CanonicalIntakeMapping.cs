using Microsoft.EntityFrameworkCore;
using OrgPilot.BackgroundWorker.Persistence;

namespace OrgPilot.BackgroundWorker.Persistence.Models;

internal static class CanonicalIntakeMapping
{
    internal static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CanonicalOrdersRow>(entity =>
        {
            entity.ToTable("orders", "intake", table =>
            {
                table.HasCheckConstraint("orders_RecordNumber_check", "\"RecordNumber\" > 0");
                table.HasCheckConstraint("orders_ArchiveSize_check", "\"ArchiveSize\" >= 0");
            });
            entity.Property(row => row.BatchId).HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.RecordNumber).HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Key).HasColumnName("Key").HasColumnType("text").IsRequired();
            entity.Property(row => row.EffectiveDate).HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
            entity.Property(row => row.SchemaVersion).HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
            entity.Property(row => row.ArchiveSha256).HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
            entity.Property(row => row.ArchiveSize).HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.OrderId).HasColumnName("order_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp without time zone").IsRequired();
            entity.Property(row => row.Channel).HasColumnName("channel").HasColumnType("text").IsRequired();
            entity.Property(row => row.City).HasColumnName("city").HasColumnType("text").IsRequired();
            entity.Property(row => row.Category).HasColumnName("category").HasColumnType("text").IsRequired();
            entity.Property(row => row.Items).HasColumnName("items").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.OrderValueToman).HasColumnName("order_value_toman").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.CustomerId).HasColumnName("customer_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.CampaignId).HasColumnName("campaign_id").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.PromisedBy).HasColumnName("promised_by").HasColumnType("timestamp without time zone").IsRequired(false);
            entity.HasKey("BatchId", "RecordNumber").HasName("orders_pkey");
            entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("orders_EffectiveDate_Key_idx");
            entity.HasOne<StoredBatch>().WithMany()
                .HasForeignKey("BatchId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("orders_BatchId_fkey");
        });
        
        modelBuilder.Entity<CanonicalOrderEventsRow>(entity =>
        {
            entity.ToTable("order_events", "intake", table =>
            {
                table.HasCheckConstraint("order_events_RecordNumber_check", "\"RecordNumber\" > 0");
                table.HasCheckConstraint("order_events_ArchiveSize_check", "\"ArchiveSize\" >= 0");
            });
            entity.Property(row => row.BatchId).HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.RecordNumber).HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Key).HasColumnName("Key").HasColumnType("text").IsRequired();
            entity.Property(row => row.EffectiveDate).HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
            entity.Property(row => row.SchemaVersion).HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
            entity.Property(row => row.ArchiveSha256).HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
            entity.Property(row => row.ArchiveSize).HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.OrderId).HasColumnName("order_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.Event).HasColumnName("event").HasColumnType("text").IsRequired();
            entity.Property(row => row.At).HasColumnName("at").HasColumnType("timestamp without time zone").IsRequired();
            entity.Property(row => row.ActorTeam).HasColumnName("actor_team").HasColumnType("text").IsRequired();
            entity.Property(row => row.AmountToman).HasColumnName("amount_toman").HasColumnType("bigint").IsRequired(false);
            entity.HasKey("BatchId", "RecordNumber").HasName("order_events_pkey");
            entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("order_events_EffectiveDate_Key_idx");
            entity.HasOne<StoredBatch>().WithMany()
                .HasForeignKey("BatchId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("order_events_BatchId_fkey");
        });
        
        modelBuilder.Entity<CanonicalWebSessionsRow>(entity =>
        {
            entity.ToTable("web_sessions", "intake", table =>
            {
                table.HasCheckConstraint("web_sessions_RecordNumber_check", "\"RecordNumber\" > 0");
                table.HasCheckConstraint("web_sessions_ArchiveSize_check", "\"ArchiveSize\" >= 0");
            });
            entity.Property(row => row.BatchId).HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.RecordNumber).HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Key).HasColumnName("Key").HasColumnType("text").IsRequired();
            entity.Property(row => row.EffectiveDate).HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
            entity.Property(row => row.SchemaVersion).HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
            entity.Property(row => row.ArchiveSha256).HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
            entity.Property(row => row.ArchiveSize).HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.Date).HasColumnName("date").HasColumnType("date").IsRequired();
            entity.Property(row => row.Channel).HasColumnName("channel").HasColumnType("text").IsRequired();
            entity.Property(row => row.Sessions).HasColumnName("sessions").HasColumnType("bigint").IsRequired();
            entity.HasKey("BatchId", "RecordNumber").HasName("web_sessions_pkey");
            entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("web_sessions_EffectiveDate_Key_idx");
            entity.HasOne<StoredBatch>().WithMany()
                .HasForeignKey("BatchId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("web_sessions_BatchId_fkey");
        });
        
        modelBuilder.Entity<CanonicalTicketsRow>(entity =>
        {
            entity.ToTable("tickets", "intake", table =>
            {
                table.HasCheckConstraint("tickets_RecordNumber_check", "\"RecordNumber\" > 0");
                table.HasCheckConstraint("tickets_ArchiveSize_check", "\"ArchiveSize\" >= 0");
            });
            entity.Property(row => row.BatchId).HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.RecordNumber).HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Key).HasColumnName("Key").HasColumnType("text").IsRequired();
            entity.Property(row => row.EffectiveDate).HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
            entity.Property(row => row.SchemaVersion).HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
            entity.Property(row => row.ArchiveSha256).HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
            entity.Property(row => row.ArchiveSize).HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.TicketId).HasColumnName("ticket_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp without time zone").IsRequired();
            entity.Property(row => row.Category).HasColumnName("category").HasColumnType("text").IsRequired();
            entity.Property(row => row.TeamId).HasColumnName("team_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.OrderId).HasColumnName("order_id").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.Channel).HasColumnName("channel").HasColumnType("text").IsRequired();
            entity.Property(row => row.TextFa).HasColumnName("text_fa").HasColumnType("text").IsRequired();
            entity.HasKey("BatchId", "RecordNumber").HasName("tickets_pkey");
            entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("tickets_EffectiveDate_Key_idx");
            entity.HasOne<StoredBatch>().WithMany()
                .HasForeignKey("BatchId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("tickets_BatchId_fkey");
        });
        
        modelBuilder.Entity<CanonicalTicketEventsRow>(entity =>
        {
            entity.ToTable("ticket_events", "intake", table =>
            {
                table.HasCheckConstraint("ticket_events_RecordNumber_check", "\"RecordNumber\" > 0");
                table.HasCheckConstraint("ticket_events_ArchiveSize_check", "\"ArchiveSize\" >= 0");
            });
            entity.Property(row => row.BatchId).HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.RecordNumber).HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Key).HasColumnName("Key").HasColumnType("text").IsRequired();
            entity.Property(row => row.EffectiveDate).HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
            entity.Property(row => row.SchemaVersion).HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
            entity.Property(row => row.ArchiveSha256).HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
            entity.Property(row => row.ArchiveSize).HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.TicketId).HasColumnName("ticket_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.Event).HasColumnName("event").HasColumnType("text").IsRequired();
            entity.Property(row => row.At).HasColumnName("at").HasColumnType("timestamp without time zone").IsRequired();
            entity.Property(row => row.StaffId).HasColumnName("staff_id").HasColumnType("text").IsRequired(false);
            entity.HasKey("BatchId", "RecordNumber").HasName("ticket_events_pkey");
            entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("ticket_events_EffectiveDate_Key_idx");
            entity.HasOne<StoredBatch>().WithMany()
                .HasForeignKey("BatchId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("ticket_events_BatchId_fkey");
        });
        
        modelBuilder.Entity<CanonicalCsatRow>(entity =>
        {
            entity.ToTable("csat", "intake", table =>
            {
                table.HasCheckConstraint("csat_RecordNumber_check", "\"RecordNumber\" > 0");
                table.HasCheckConstraint("csat_ArchiveSize_check", "\"ArchiveSize\" >= 0");
            });
            entity.Property(row => row.BatchId).HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.RecordNumber).HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Key).HasColumnName("Key").HasColumnType("text").IsRequired();
            entity.Property(row => row.EffectiveDate).HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
            entity.Property(row => row.SchemaVersion).HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
            entity.Property(row => row.ArchiveSha256).HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
            entity.Property(row => row.ArchiveSize).HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.TicketId).HasColumnName("ticket_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.AnsweredAt).HasColumnName("answered_at").HasColumnType("timestamp without time zone").IsRequired();
            entity.Property(row => row.Score).HasColumnName("score").HasColumnType("bigint").IsRequired();
            entity.HasKey("BatchId", "RecordNumber").HasName("csat_pkey");
            entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("csat_EffectiveDate_Key_idx");
            entity.HasOne<StoredBatch>().WithMany()
                .HasForeignKey("BatchId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("csat_BatchId_fkey");
        });
        
        modelBuilder.Entity<CanonicalCrmLeadsRow>(entity =>
        {
            entity.ToTable("crm_leads", "intake", table =>
            {
                table.HasCheckConstraint("crm_leads_RecordNumber_check", "\"RecordNumber\" > 0");
                table.HasCheckConstraint("crm_leads_ArchiveSize_check", "\"ArchiveSize\" >= 0");
            });
            entity.Property(row => row.BatchId).HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.RecordNumber).HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Key).HasColumnName("Key").HasColumnType("text").IsRequired();
            entity.Property(row => row.EffectiveDate).HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
            entity.Property(row => row.SchemaVersion).HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
            entity.Property(row => row.ArchiveSha256).HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
            entity.Property(row => row.ArchiveSize).HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.LeadId).HasColumnName("lead_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.Source).HasColumnName("source").HasColumnType("text").IsRequired();
            entity.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp without time zone").IsRequired();
            entity.HasKey("BatchId", "RecordNumber").HasName("crm_leads_pkey");
            entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("crm_leads_EffectiveDate_Key_idx");
            entity.HasOne<StoredBatch>().WithMany()
                .HasForeignKey("BatchId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("crm_leads_BatchId_fkey");
        });
        
        modelBuilder.Entity<CanonicalCrmLeadEventsRow>(entity =>
        {
            entity.ToTable("crm_lead_events", "intake", table =>
            {
                table.HasCheckConstraint("crm_lead_events_RecordNumber_check", "\"RecordNumber\" > 0");
                table.HasCheckConstraint("crm_lead_events_ArchiveSize_check", "\"ArchiveSize\" >= 0");
            });
            entity.Property(row => row.BatchId).HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.RecordNumber).HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Key).HasColumnName("Key").HasColumnType("text").IsRequired();
            entity.Property(row => row.EffectiveDate).HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
            entity.Property(row => row.SchemaVersion).HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
            entity.Property(row => row.ArchiveSha256).HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
            entity.Property(row => row.ArchiveSize).HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.LeadId).HasColumnName("lead_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.Event).HasColumnName("event").HasColumnType("text").IsRequired();
            entity.Property(row => row.At).HasColumnName("at").HasColumnType("timestamp without time zone").IsRequired();
            entity.Property(row => row.ContractValueToman).HasColumnName("contract_value_toman").HasColumnType("numeric").IsRequired(false);
            entity.HasKey("BatchId", "RecordNumber").HasName("crm_lead_events_pkey");
            entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("crm_lead_events_EffectiveDate_Key_idx");
            entity.HasOne<StoredBatch>().WithMany()
                .HasForeignKey("BatchId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("crm_lead_events_BatchId_fkey");
        });
        
        modelBuilder.Entity<CanonicalMktDailyRow>(entity =>
        {
            entity.ToTable("mkt_daily", "intake", table =>
            {
                table.HasCheckConstraint("mkt_daily_RecordNumber_check", "\"RecordNumber\" > 0");
                table.HasCheckConstraint("mkt_daily_ArchiveSize_check", "\"ArchiveSize\" >= 0");
            });
            entity.Property(row => row.BatchId).HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.RecordNumber).HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Key).HasColumnName("Key").HasColumnType("text").IsRequired();
            entity.Property(row => row.EffectiveDate).HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
            entity.Property(row => row.SchemaVersion).HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
            entity.Property(row => row.ArchiveSha256).HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
            entity.Property(row => row.ArchiveSize).HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.Date).HasColumnName("date").HasColumnType("date").IsRequired();
            entity.Property(row => row.Source).HasColumnName("source").HasColumnType("text").IsRequired();
            entity.Property(row => row.SpendToman).HasColumnName("spend_toman").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.Impressions).HasColumnName("impressions").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.Clicks).HasColumnName("clicks").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.Leads).HasColumnName("leads").HasColumnType("bigint").IsRequired();
            entity.HasKey("BatchId", "RecordNumber").HasName("mkt_daily_pkey");
            entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("mkt_daily_EffectiveDate_Key_idx");
            entity.HasOne<StoredBatch>().WithMany()
                .HasForeignKey("BatchId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("mkt_daily_BatchId_fkey");
        });
        
        modelBuilder.Entity<CanonicalTasksRow>(entity =>
        {
            entity.ToTable("tasks", "intake", table =>
            {
                table.HasCheckConstraint("tasks_RecordNumber_check", "\"RecordNumber\" > 0");
                table.HasCheckConstraint("tasks_ArchiveSize_check", "\"ArchiveSize\" >= 0");
            });
            entity.Property(row => row.BatchId).HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.RecordNumber).HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Key).HasColumnName("Key").HasColumnType("text").IsRequired();
            entity.Property(row => row.EffectiveDate).HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
            entity.Property(row => row.SchemaVersion).HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
            entity.Property(row => row.ArchiveSha256).HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
            entity.Property(row => row.ArchiveSize).HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.TaskId).HasColumnName("task_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.TeamId).HasColumnName("team_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.OwnerId).HasColumnName("owner_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp without time zone").IsRequired();
            entity.Property(row => row.DueDate).HasColumnName("due_date").HasColumnType("date").IsRequired();
            entity.Property(row => row.TitleFa).HasColumnName("title_fa").HasColumnType("text").IsRequired();
            entity.Property(row => row.BlockerFa).HasColumnName("blocker_fa").HasColumnType("text").IsRequired(false);
            entity.HasKey("BatchId", "RecordNumber").HasName("tasks_pkey");
            entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("tasks_EffectiveDate_Key_idx");
            entity.HasOne<StoredBatch>().WithMany()
                .HasForeignKey("BatchId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("tasks_BatchId_fkey");
        });
        
        modelBuilder.Entity<CanonicalTaskEventsRow>(entity =>
        {
            entity.ToTable("task_events", "intake", table =>
            {
                table.HasCheckConstraint("task_events_RecordNumber_check", "\"RecordNumber\" > 0");
                table.HasCheckConstraint("task_events_ArchiveSize_check", "\"ArchiveSize\" >= 0");
            });
            entity.Property(row => row.BatchId).HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.RecordNumber).HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Key).HasColumnName("Key").HasColumnType("text").IsRequired();
            entity.Property(row => row.EffectiveDate).HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
            entity.Property(row => row.SchemaVersion).HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
            entity.Property(row => row.ArchiveSha256).HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
            entity.Property(row => row.ArchiveSize).HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.TaskId).HasColumnName("task_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.Event).HasColumnName("event").HasColumnType("text").IsRequired();
            entity.Property(row => row.At).HasColumnName("at").HasColumnType("timestamp without time zone").IsRequired();
            entity.HasKey("BatchId", "RecordNumber").HasName("task_events_pkey");
            entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("task_events_EffectiveDate_Key_idx");
            entity.HasOne<StoredBatch>().WithMany()
                .HasForeignKey("BatchId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("task_events_BatchId_fkey");
        });
        
        modelBuilder.Entity<CanonicalStaffAvailabilityRow>(entity =>
        {
            entity.ToTable("staff_availability", "intake", table =>
            {
                table.HasCheckConstraint("staff_availability_RecordNumber_check", "\"RecordNumber\" > 0");
                table.HasCheckConstraint("staff_availability_ArchiveSize_check", "\"ArchiveSize\" >= 0");
            });
            entity.Property(row => row.BatchId).HasColumnName("BatchId").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.RecordNumber).HasColumnName("RecordNumber").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Key).HasColumnName("Key").HasColumnType("text").IsRequired();
            entity.Property(row => row.EffectiveDate).HasColumnName("EffectiveDate").HasColumnType("date").IsRequired();
            entity.Property(row => row.SchemaVersion).HasColumnName("SchemaVersion").HasColumnType("text").IsRequired();
            entity.Property(row => row.ArchiveSha256).HasColumnName("ArchiveSha256").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
            entity.Property(row => row.ArchiveSize).HasColumnName("ArchiveSize").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.Date).HasColumnName("date").HasColumnType("date").IsRequired();
            entity.Property(row => row.StaffId).HasColumnName("staff_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.TeamId).HasColumnName("team_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.Status).HasColumnName("status").HasColumnType("text").IsRequired();
            entity.HasKey("BatchId", "RecordNumber").HasName("staff_availability_pkey");
            entity.HasIndex(new[] { "EffectiveDate", "Key" }).HasDatabaseName("staff_availability_EffectiveDate_Key_idx");
            entity.HasOne<StoredBatch>().WithMany()
                .HasForeignKey("BatchId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("staff_availability_BatchId_fkey");
        });
        
    }
}
