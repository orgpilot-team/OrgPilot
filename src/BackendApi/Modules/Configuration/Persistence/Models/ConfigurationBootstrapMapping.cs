using Microsoft.EntityFrameworkCore;
using OrgPilot.BackendApi.Modules.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration.Models;

internal static class ConfigurationBootstrapMapping
{
    internal static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ConfigurationFirstInstallRow>(entity =>
        {
            entity.ToTable("first_install", "configuration", table =>
            {
                table.HasCheckConstraint("first_install_singleton_check", "singleton");
                table.HasCheckConstraint("first_install_issuer_check", "length(issuer) BETWEEN 1 AND 512");
                table.HasCheckConstraint("first_install_administrator_subject_check", "length(administrator_subject) BETWEEN 1 AND 255");
                table.HasCheckConstraint("first_install_organization_name_check", "length(organization_name) BETWEEN 1 AND 200");
                table.HasCheckConstraint("first_install_manager_name_check", "length(manager_name) BETWEEN 1 AND 200");
                table.HasCheckConstraint("first_install_username_check", "length(username) BETWEEN 1 AND 100");
                table.HasCheckConstraint("first_install_manager_id_check", "length(manager_id) BETWEEN 1 AND 100");
                table.HasCheckConstraint("first_install_check", "length(provider_subject) BETWEEN 1 AND 255 AND provider_subject <> administrator_subject");
                table.HasCheckConstraint("first_install_check1", "(provider_subject IS NULL AND candidate_id IS NULL AND bound_at IS NULL AND completed_at IS NULL) OR (provider_subject IS NOT NULL AND candidate_id IS NOT NULL AND bound_at IS NOT NULL)");
                table.HasCheckConstraint("first_install_check2", "bound_at IS NULL OR bound_at >= reserved_at");
                table.HasCheckConstraint("first_install_check3", "completed_at IS NULL OR completed_at >= bound_at");
            });
            entity.Property(row => row.Singleton).HasColumnName("singleton").HasColumnType("boolean").IsRequired().HasDefaultValueSql("true").ValueGeneratedOnAdd();
            entity.Property(row => row.OperationId).HasColumnName("operation_id").HasColumnType("uuid").IsRequired();
            entity.Property(row => row.ProviderMarker).HasColumnName("provider_marker").HasColumnType("uuid").IsRequired();
            entity.Property(row => row.Issuer).HasColumnName("issuer").HasColumnType("text").IsRequired();
            entity.Property(row => row.AdministratorSubject).HasColumnName("administrator_subject").HasColumnType("text").IsRequired();
            entity.Property(row => row.OrganizationName).HasColumnName("organization_name").HasColumnType("text").IsRequired();
            entity.Property(row => row.ManagerName).HasColumnName("manager_name").HasColumnType("text").IsRequired();
            entity.Property(row => row.Username).HasColumnName("username").HasColumnType("text").IsRequired();
            entity.Property(row => row.ManagerId).HasColumnName("manager_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.ReservationTraceId).HasColumnName("reservation_trace_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.ReservedAt).HasColumnName("reserved_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("transaction_timestamp()").ValueGeneratedOnAdd();
            entity.Property(row => row.ProviderSubject).HasColumnName("provider_subject").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.CandidateId).HasColumnName("candidate_id").HasColumnType("character varying(64)").IsRequired(false).HasMaxLength(64);
            entity.Property(row => row.BoundAt).HasColumnName("bound_at").HasColumnType("timestamp with time zone").IsRequired(false);
            entity.Property(row => row.CompletedAt).HasColumnName("completed_at").HasColumnType("timestamp with time zone").IsRequired(false);
            entity.HasKey("Singleton").HasName("first_install_pkey");
            entity.HasAlternateKey("OperationId").HasName("first_install_operation_id_key");
            entity.HasAlternateKey("ProviderMarker").HasName("first_install_provider_marker_key");
            entity.HasOne<ConfigurationRow>().WithMany()
                .HasForeignKey("CandidateId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("first_install_candidate_id_fkey");
        });
        
        modelBuilder.Entity<ConfigurationFirstInstallAuditRow>(entity =>
        {
            entity.ToTable("first_install_audit", "configuration", table =>
            {
                table.HasCheckConstraint("first_install_audit_issuer_check", "length(issuer) BETWEEN 1 AND 512");
                table.HasCheckConstraint("first_install_audit_administrator_subject_check", "length(administrator_subject) BETWEEN 1 AND 255");
                table.HasCheckConstraint("first_install_audit_organization_id_check", "organization_id = 'ORG'");
                table.HasCheckConstraint("first_install_audit_manager_id_check", "length(manager_id) BETWEEN 1 AND 100");
                table.HasCheckConstraint("first_install_audit_outcome_check", "outcome IN ('requested', 'completed', 'invalid', 'forbidden', 'conflict', 'retry_required')");
                table.HasCheckConstraint("first_install_audit_trace_id_check", "trace_id ~ '^[0-9a-f]{32}$'");
            });
            entity.Property(row => row.AttemptId).HasColumnName("attempt_id").HasColumnType("uuid").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.OperationId).HasColumnName("operation_id").HasColumnType("uuid").IsRequired();
            entity.Property(row => row.Issuer).HasColumnName("issuer").HasColumnType("text").IsRequired();
            entity.Property(row => row.AdministratorSubject).HasColumnName("administrator_subject").HasColumnType("text").IsRequired();
            entity.Property(row => row.OrganizationId).HasColumnName("organization_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.ManagerId).HasColumnName("manager_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.Confirmed).HasColumnName("confirmed").HasColumnType("boolean").IsRequired();
            entity.Property(row => row.Outcome).HasColumnName("outcome").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.TraceId).HasColumnName("trace_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.RecordedAt).HasColumnName("recorded_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()").ValueGeneratedOnAdd();
            entity.HasKey("AttemptId", "Outcome").HasName("first_install_audit_pkey");
            entity.HasIndex(new[] { "AttemptId" }).HasDatabaseName("first_install_audit_terminal_once").IsUnique().HasFilter("outcome <> 'requested'");
        });
        
    }
}
