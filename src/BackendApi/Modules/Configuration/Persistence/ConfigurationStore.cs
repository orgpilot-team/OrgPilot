using System.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace OrgPilot.BackendApi.Modules.Configuration;

public sealed class ConfigurationStore(ConfigurationDbContext db) : IConfigurationStore
{
    public async Task<string> SaveCandidateAsync(ConfigurationCandidate candidate, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO configuration.candidates ("Id", "CommandId", "EffectiveDay", "Kind", "Key",
                "SubmittedDay", "ActorId", "PayloadJson", "TraceId")
            VALUES ({candidate.Id}, {candidate.CommandId}, {candidate.EffectiveDay}, {(int)candidate.Kind},
                {candidate.Key}, {candidate.SubmittedDay}, {candidate.ActorId}, {candidate.PayloadJson},
                {Activity.Current?.TraceId.ToString() ?? ""})
            ON CONFLICT ("CommandId") DO NOTHING
            """, cancellationToken);
        return await db.Candidates.AsNoTracking().Where(x => x.CommandId == candidate.CommandId)
            .Select(x => x.Id).SingleAsync(cancellationToken);
    }

    public async Task<ConfigurationCandidate> ReadCandidateAsync(string id, CancellationToken cancellationToken)
    {
        var row = await db.Candidates.AsNoTracking().SingleAsync(x => x.Id == id, cancellationToken);
        var candidate = row.ToCandidate();
        if (ConfigurationFingerprint.Of(candidate with
        {
            Id = ""
        }) != id)
        {
            throw new InvalidDataException("Stored configuration candidate identity mismatch.");
        }

        return candidate;
    }

    public async Task SaveApprovalAsync(ConfigurationApproval approval, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO configuration.approvals ("CandidateId", "ApprovedDay", "ActorId", "ValidationReference", "TraceId")
            VALUES ({approval.CandidateId}, {approval.ApprovedDay}, {approval.ActorId}, {approval.ValidationReference},
                {Activity.Current?.TraceId.ToString() ?? ""})
            ON CONFLICT ("CandidateId") DO NOTHING
            """, cancellationToken);
    }

    public Task<ActiveConfiguration> ReadActiveAsync(int businessDay, CancellationToken cancellationToken) =>
        new ConfigurationVersionReader(db).ResolveAsync(businessDay, cancellationToken);
}
