using Npgsql;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed class ManagerIdentityStore(NpgsqlDataSource dataSource) : IManagerIdentityResolver
{
    public async Task<AuthenticatedManager?> ResolveAsync(VerifiedLogin? login, CancellationToken cancellationToken)
    {
        if (login is null)
        {
            return null;
        }

        await using var command = dataSource.CreateCommand("""
            SELECT manager_id FROM identity_access.manager_bindings WHERE issuer = @issuer AND subject = @subject
            """);
        command.Parameters.AddWithValue("issuer", login.Issuer);
        command.Parameters.AddWithValue("subject", login.Subject);
        return await command.ExecuteScalarAsync(cancellationToken) is string managerId ? new(managerId) : null;
    }

    // First-install shares the caller's local transaction with configuration registration.
    // Never adopt an existing binding through this path.
    internal static async Task<bool> BindNewAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        VerifiedLogin login, string managerId, string administratorSubject, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO identity_access.manager_bindings (issuer, subject, manager_id, linked_by)
            VALUES (@issuer, @subject, @manager, @administrator) ON CONFLICT DO NOTHING
            """, connection, transaction);
        command.Parameters.AddWithValue("issuer", login.Issuer);
        command.Parameters.AddWithValue("subject", login.Subject);
        command.Parameters.AddWithValue("manager", managerId);
        command.Parameters.AddWithValue("administrator", administratorSubject);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    internal async Task<bool> BindAsync(VerifiedLogin login, string managerId, string administratorSubject,
        CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO identity_access.manager_bindings (issuer, subject, manager_id, linked_by)
            VALUES (@issuer, @subject, @manager, @administrator) ON CONFLICT DO NOTHING
            """);
        command.Parameters.AddWithValue("issuer", login.Issuer);
        command.Parameters.AddWithValue("subject", login.Subject);
        command.Parameters.AddWithValue("manager", managerId);
        command.Parameters.AddWithValue("administrator", administratorSubject);
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 1)
        {
            return true;
        }

        return (await ResolveAsync(login, cancellationToken))?.Id == managerId;
    }
}
