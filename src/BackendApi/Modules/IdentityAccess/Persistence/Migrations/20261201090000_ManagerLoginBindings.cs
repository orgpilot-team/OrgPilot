using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.IdentityAccess.Migrations;

[DbContext(typeof(AccessDbContext))]
[Migration("20261201090000_ManagerLoginBindings")]
public sealed class ManagerLoginBindings : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE SCHEMA identity_access;
        CREATE TABLE identity_access.manager_bindings (
            issuer text NOT NULL CHECK (length(issuer) BETWEEN 1 AND 512),
            subject text NOT NULL CHECK (length(subject) BETWEEN 1 AND 255),
            manager_id text NOT NULL CHECK (length(manager_id) BETWEEN 1 AND 100),
            linked_by text NOT NULL CHECK (length(linked_by) BETWEEN 1 AND 255),
            linked_at timestamptz NOT NULL DEFAULT transaction_timestamp(),
            PRIMARY KEY (issuer, subject)
        );
        GRANT USAGE ON SCHEMA identity_access TO orgpilot_api;
        GRANT SELECT (issuer, subject, manager_id) ON identity_access.manager_bindings TO orgpilot_api;
        GRANT INSERT (issuer, subject, manager_id, linked_by) ON identity_access.manager_bindings TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE identity_access.manager_bindings;
        DROP SCHEMA identity_access;
        """);
}
