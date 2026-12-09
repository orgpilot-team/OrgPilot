using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using OrgPilot.BackendApi.Modules.Configuration;

#nullable disable

using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.Configuration.Migrations;

[DbContext(typeof(ConfigurationDbContext))]
[Migration("20261208092000_ConfigurationBootstrapSchemaModel")]
public sealed class ConfigurationBootstrapSchemaModel : Migration
{
    // Adopt the existing schema without replacing tables or changing historical migration SQL.
    protected override void Up(MigrationBuilder migrationBuilder) { }

    protected override void Down(MigrationBuilder migrationBuilder) { }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildBaseline(modelBuilder);

    internal static void BuildBaseline(ModelBuilder modelBuilder)
    {
#pragma warning disable 612, 618
            modelBuilder
                .HasDefaultSchema("configuration")
                .HasAnnotation("ProductVersion", "10.0.11")
                .HasAnnotation("Relational:MaxIdentifierLength", 63);

            NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

            modelBuilder.Entity("OrgPilot.BackendApi.Modules.Configuration.ApprovalRow", b =>
                {
                    b.Property<string>("CandidateId")
                        .HasMaxLength(64)
                        .HasColumnType("character varying(64)");

                    b.Property<string>("ActorId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<int>("ApprovedDay")
                        .HasColumnType("integer");

                    b.Property<string>("TraceId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("ValidationReference")
                        .IsRequired()
                        .HasColumnType("text");

                    b.HasKey("CandidateId")
                        .HasName("approvals_pkey");

                    b.ToTable("approvals", "configuration");
                });

            modelBuilder.Entity("OrgPilot.BackendApi.Modules.Configuration.ConfigurationRow", b =>
                {
                    b.Property<string>("Id")
                        .HasMaxLength(64)
                        .HasColumnType("character varying(64)");

                    b.Property<string>("ActorId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<string>("CommandId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<int>("EffectiveDay")
                        .HasColumnType("integer");

                    b.Property<string>("Key")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<int>("Kind")
                        .HasColumnType("integer");

                    b.Property<string>("PayloadJson")
                        .IsRequired()
                        .HasColumnType("text");

                    b.Property<int>("SubmittedDay")
                        .HasColumnType("integer");

                    b.Property<string>("TraceId")
                        .IsRequired()
                        .HasColumnType("text");

                    b.HasKey("Id")
                        .HasName("candidates_pkey");

                    b.HasIndex("CommandId")
                        .IsUnique();

                    b.HasIndex("EffectiveDay");

                    b.HasIndex("Kind", "Key", "EffectiveDay");

                    b.ToTable("candidates", "configuration", t =>
                        {
                            t.HasCheckConstraint("CK_candidates_EffectiveDay", "(\"SubmittedDay\" >= 1 AND \"EffectiveDay\" = \"SubmittedDay\" + 1 AND \"CommandId\" <> 'bootstrap:initial-organization') OR (\"SubmittedDay\" = 0 AND \"EffectiveDay\" = 1 AND \"Kind\" = 1 AND \"Key\" = 'ORG' AND \"CommandId\" = 'bootstrap:initial-organization')");
                        });
                });

            modelBuilder.Entity("OrgPilot.BackendApi.Modules.Configuration.ApprovalRow", b =>
                {
                    b.HasOne("OrgPilot.BackendApi.Modules.Configuration.ConfigurationRow", null)
                        .WithOne()
                        .HasForeignKey("OrgPilot.BackendApi.Modules.Configuration.ApprovalRow", "CandidateId")
                        .OnDelete(DeleteBehavior.NoAction)
                        .IsRequired()
                        .HasConstraintName("approvals_CandidateId_fkey");
                });

            modelBuilder.Entity("OrgPilot.BackendApi.Modules.Configuration.Models.ConfigurationFirstInstallRow", entity =>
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
                entity.Property<bool>("Singleton").HasColumnName("singleton").HasColumnType("boolean").IsRequired().HasDefaultValueSql("true").ValueGeneratedOnAdd();
                entity.Property<Guid>("OperationId").HasColumnName("operation_id").HasColumnType("uuid").IsRequired();
                entity.Property<Guid>("ProviderMarker").HasColumnName("provider_marker").HasColumnType("uuid").IsRequired();
                entity.Property<string>("Issuer").HasColumnName("issuer").HasColumnType("text").IsRequired();
                entity.Property<string>("AdministratorSubject").HasColumnName("administrator_subject").HasColumnType("text").IsRequired();
                entity.Property<string>("OrganizationName").HasColumnName("organization_name").HasColumnType("text").IsRequired();
                entity.Property<string>("ManagerName").HasColumnName("manager_name").HasColumnType("text").IsRequired();
                entity.Property<string>("Username").HasColumnName("username").HasColumnType("text").IsRequired();
                entity.Property<string>("ManagerId").HasColumnName("manager_id").HasColumnType("text").IsRequired();
                entity.Property<string>("ReservationTraceId").HasColumnName("reservation_trace_id").HasColumnType("text").IsRequired();
                entity.Property<DateTimeOffset>("ReservedAt").HasColumnName("reserved_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("transaction_timestamp()").ValueGeneratedOnAdd();
                entity.Property<string>("ProviderSubject").HasColumnName("provider_subject").HasColumnType("text").IsRequired(false);
                entity.Property<string>("CandidateId").HasColumnName("candidate_id").HasColumnType("character varying(64)").IsRequired(false).HasMaxLength(64);
                entity.Property<DateTimeOffset?>("BoundAt").HasColumnName("bound_at").HasColumnType("timestamp with time zone").IsRequired(false);
                entity.Property<DateTimeOffset?>("CompletedAt").HasColumnName("completed_at").HasColumnType("timestamp with time zone").IsRequired(false);
                entity.HasKey("Singleton").HasName("first_install_pkey");
                entity.HasAlternateKey("OperationId").HasName("first_install_operation_id_key");
                entity.HasAlternateKey("ProviderMarker").HasName("first_install_provider_marker_key");
                entity.HasOne("OrgPilot.BackendApi.Modules.Configuration.ConfigurationRow", null).WithMany()
                    .HasForeignKey("CandidateId")
                    .OnDelete(DeleteBehavior.NoAction).HasConstraintName("first_install_candidate_id_fkey");
            });
            
            modelBuilder.Entity("OrgPilot.BackendApi.Modules.Configuration.Models.ConfigurationFirstInstallAuditRow", entity =>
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
                entity.Property<Guid>("AttemptId").HasColumnName("attempt_id").HasColumnType("uuid").IsRequired().ValueGeneratedNever();
                entity.Property<Guid>("OperationId").HasColumnName("operation_id").HasColumnType("uuid").IsRequired();
                entity.Property<string>("Issuer").HasColumnName("issuer").HasColumnType("text").IsRequired();
                entity.Property<string>("AdministratorSubject").HasColumnName("administrator_subject").HasColumnType("text").IsRequired();
                entity.Property<string>("OrganizationId").HasColumnName("organization_id").HasColumnType("text").IsRequired();
                entity.Property<string>("ManagerId").HasColumnName("manager_id").HasColumnType("text").IsRequired();
                entity.Property<bool>("Confirmed").HasColumnName("confirmed").HasColumnType("boolean").IsRequired();
                entity.Property<string>("Outcome").HasColumnName("outcome").HasColumnType("text").IsRequired().ValueGeneratedNever();
                entity.Property<string>("TraceId").HasColumnName("trace_id").HasColumnType("text").IsRequired();
                entity.Property<DateTimeOffset>("RecordedAt").HasColumnName("recorded_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()").ValueGeneratedOnAdd();
                entity.HasKey("AttemptId", "Outcome").HasName("first_install_audit_pkey");
                entity.HasIndex(new[] { "AttemptId" }).HasDatabaseName("first_install_audit_terminal_once").IsUnique().HasFilter("outcome <> 'requested'");
            });
            

#pragma warning restore 612, 618
    }
}
