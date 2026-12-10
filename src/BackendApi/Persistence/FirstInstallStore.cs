using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Persistence;

internal sealed record FirstInstallAccess(string State, Guid? OperationId, string? OrganizationName,
    string? ManagerName, string? Username);
internal sealed record FirstInstallState(FirstInstallPlan Plan, Guid ProviderMarker, string? ProviderSubject,
    string? CandidateId, bool Completed);

// Cross-module local transaction adapter. Only the authenticated bootstrap application path may call
// this store; it does not authenticate a caller or contact the identity provider.
internal sealed class FirstInstallStore(ConfigurationDbContext db, ConfigurationValidator validator)
{
    private readonly ConfigurationStore _configuration = new(db);

    internal Task<FirstInstallState?> ReserveAsync(FirstInstallPlan plan, CancellationToken cancellationToken)
    {
        if (!plan.IsValid())
        {
            throw new ArgumentException("Invalid first-install reservation.");
        }

        return LockedAsync<FirstInstallState?>(async (connection, transaction) =>
        {
            var current = await ReadAsync(connection, transaction, cancellationToken);
            if (current is not null)
            {
                return current.Plan == plan ? current : null;
            }

            if (!await IsEmptyAsync(connection, transaction, cancellationToken))
            {
                return null;
            }

            var marker = Guid.NewGuid();
            await using var command = new NpgsqlCommand("""
                INSERT INTO configuration.first_install
                    (operation_id, provider_marker, issuer, administrator_subject, organization_name,
                     manager_name, username, manager_id, reservation_trace_id)
                VALUES (@operation, @marker, @issuer, @administrator, @organization,
                        @name, @username, @manager, @trace)
                """, connection, transaction);
            command.Parameters.AddWithValue("operation", plan.OperationId);
            command.Parameters.AddWithValue("marker", marker);
            command.Parameters.AddWithValue("issuer", plan.Issuer);
            command.Parameters.AddWithValue("administrator", plan.AdministratorSubject);
            command.Parameters.AddWithValue("organization", plan.OrganizationName);
            command.Parameters.AddWithValue("name", plan.ManagerName);
            command.Parameters.AddWithValue("username", plan.Username);
            command.Parameters.AddWithValue("manager", plan.ManagerId);
            command.Parameters.AddWithValue("trace", AuditService.CurrentTraceId());
            await command.ExecuteNonQueryAsync(cancellationToken);
            return new(plan, marker, null, null, false);
        }, cancellationToken);
    }

    internal Task<bool> BindAsync(FirstInstallPlan plan, VerifiedLogin providerLogin,
        CancellationToken cancellationToken) => LockedAsync(async (connection, transaction) =>
    {
        var current = await ReadAsync(connection, transaction, cancellationToken);
        if (current is null || current.Plan != plan || !MatchesProvider(plan, providerLogin))
        {
            return false;
        }

        if (current.ProviderSubject is not null)
        {
            return current.ProviderSubject == providerLogin.Subject;
        }

        if (!await IsEmptyAsync(connection, transaction, cancellationToken))
        {
            return false;
        }

        var candidate = plan.BuildCandidate();
        await validator.ValidateAsync(candidate, cancellationToken);
        if (await _configuration.SaveCandidateAsync(candidate, cancellationToken) != candidate.Id ||
            !await ManagerIdentityStore.BindNewAsync(connection, transaction, providerLogin, plan.ManagerId,
                plan.AdministratorSubject, cancellationToken))
        {
            // The enclosing transaction rolls back the candidate and binding together.
            throw new InvalidOperationException("The initial organization or account binding conflicts.");
        }

        await using var command = new NpgsqlCommand("""
            UPDATE configuration.first_install
            SET provider_subject = @subject, candidate_id = @candidate, bound_at = transaction_timestamp()
            WHERE singleton AND provider_subject IS NULL
            """, connection, transaction);
        command.Parameters.AddWithValue("subject", providerLogin.Subject);
        command.Parameters.AddWithValue("candidate", candidate.Id);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
        {
            throw new InvalidOperationException("First-install binding was not recorded.");
        }

        return true;
    }, cancellationToken);

    // Call only after the provider has confirmed that this exact linked account is enabled.
    internal Task<bool> CompleteAsync(FirstInstallPlan plan, VerifiedLogin providerLogin,
        CancellationToken cancellationToken) => LockedAsync(async (connection, transaction) =>
    {
        var current = await ReadAsync(connection, transaction, cancellationToken);
        if (current is null || current.Plan != plan || !MatchesProvider(plan, providerLogin) ||
            current.ProviderSubject != providerLogin.Subject || current.CandidateId is not { } candidateId)
        {
            return false;
        }

        if (current.Completed)
        {
            return true;
        }

        var candidate = await _configuration.ReadCandidateAsync(candidateId, cancellationToken);
        // A reservation bound before the additive level contract must still be recoverable.
        if ((candidate != plan.BuildCandidate() && candidate != plan.BuildCandidate(includeLevels: false)) ||
            !await HasExactBindingAsync(connection, transaction, plan, providerLogin, cancellationToken))
        {
            return false;
        }

        var validation = await validator.ValidateAsync(candidate, cancellationToken);
        await _configuration.SaveApprovalAsync(new(candidate.Id, candidate.ActorId, 0, validation), cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE configuration.first_install SET completed_at = transaction_timestamp()
            WHERE singleton AND completed_at IS NULL
            """, connection, transaction);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
        {
            throw new InvalidOperationException("First-install completion was not recorded.");
        }

        return true;
    }, cancellationToken);

    // Resume only the same durable reservation; never expose provider identifiers or credentials.
    internal Task<FirstInstallAccess?> ReadAvailablePlanAsync(VerifiedLogin administrator, CancellationToken token) =>
        LockedAsync<FirstInstallAccess?>(async (connection, transaction) =>
        {
            var current = await ReadAsync(connection, transaction, token);
            if (current is not null)
                return !current.Completed && current.Plan.Issuer == administrator.Issuer &&
                    current.Plan.AdministratorSubject == administrator.Subject
                    ? new("resume", current.Plan.OperationId, current.Plan.OrganizationName,
                        current.Plan.ManagerName, current.Plan.Username) : null;
            return await IsEmptyAsync(connection, transaction, token) ? new("available", null, null, null, null) : null;
        }, token);

    internal Task<FirstInstallState?> ReadAsync(CancellationToken cancellationToken) =>
        LockedAsync((connection, transaction) => ReadAsync(connection, transaction, cancellationToken),
            cancellationToken);

    private async Task<T> LockedAsync<T>(Func<NpgsqlConnection, NpgsqlTransaction, Task<T>> work,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var npgsqlTransaction = (NpgsqlTransaction)transaction.GetDbTransaction();
        // This stable lock is shared by all bootstrap attempts across Backend processes.
        await using var command = new NpgsqlCommand("SELECT pg_advisory_xact_lock(617318, 1)",
            connection, npgsqlTransaction);
        await command.ExecuteNonQueryAsync(cancellationToken);
        var result = await work(connection, npgsqlTransaction);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private static async Task<FirstInstallState?> ReadAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            SELECT operation_id, issuer, administrator_subject, organization_name, manager_name, username,
                manager_id, provider_marker, provider_subject, candidate_id, completed_at IS NOT NULL
            FROM configuration.first_install WHERE singleton
            """, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var plan = new FirstInstallPlan(reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
            reader.GetString(3), reader.GetString(4), reader.GetString(5));
        if (!plan.IsValid() || reader.GetString(6) != plan.ManagerId)
        {
            throw new InvalidDataException("Invalid stored first-install reservation.");
        }

        return new(plan, reader.GetGuid(7), reader.IsDBNull(8) ? null : reader.GetString(8),
            reader.IsDBNull(9) ? null : reader.GetString(9), reader.GetBoolean(10));
    }

    private static async Task<bool> IsEmptyAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            SELECT NOT EXISTS (SELECT 1 FROM configuration.candidates)
                AND NOT EXISTS (SELECT issuer FROM identity_access.manager_bindings)
                AND NOT EXISTS (SELECT snapshot_id FROM scoped_evidence.projections)
                AND NOT EXISTS (SELECT 1 FROM run_control.runs)
            """, connection, transaction);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    private static async Task<bool> HasExactBindingAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, FirstInstallPlan plan, VerifiedLogin providerLogin,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            SELECT manager_id FROM identity_access.manager_bindings
            WHERE issuer = @issuer AND subject = @subject
            """, connection, transaction);
        command.Parameters.AddWithValue("issuer", providerLogin.Issuer);
        command.Parameters.AddWithValue("subject", providerLogin.Subject);
        return await command.ExecuteScalarAsync(cancellationToken) is string manager && manager == plan.ManagerId;
    }

    private static bool MatchesProvider(FirstInstallPlan plan, VerifiedLogin login) =>
        login.Issuer == plan.Issuer && !string.IsNullOrWhiteSpace(login.Subject) &&
        login.Subject.Length <= 255 && login.Subject != plan.AdministratorSubject;
}
