using Npgsql;
using OrgPilot.BackendApi.Modules.Configuration;

namespace OrgPilot.BackendApi.Persistence;

// Separate append-only audit path; analytical audit events require a real snapshot.
internal sealed class FirstInstallAudit(NpgsqlDataSource dataSource)
{
    internal async Task AppendAsync(Guid attempt, FirstInstallPlan plan, bool confirmed, string outcome,
        string traceId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO configuration.first_install_audit
                (attempt_id, operation_id, issuer, administrator_subject, organization_id,
                 manager_id, confirmed, outcome, trace_id)
            VALUES (@attempt, @operation, @issuer, @administrator, @organization,
                @manager, @confirmed, @outcome, @trace)
            """);
        command.Parameters.AddWithValue("attempt", attempt);
        command.Parameters.AddWithValue("operation", plan.OperationId);
        command.Parameters.AddWithValue("issuer", plan.Issuer);
        command.Parameters.AddWithValue("administrator", plan.AdministratorSubject);
        command.Parameters.AddWithValue("organization", FirstInstallPlan.RootId);
        command.Parameters.AddWithValue("manager", plan.ManagerId);
        command.Parameters.AddWithValue("confirmed", confirmed);
        command.Parameters.AddWithValue("outcome", outcome);
        command.Parameters.AddWithValue("trace", traceId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
