using System.Security.Cryptography;
using System.Text.Json;
using OrgPilot.Foundation.Archive;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal interface IPinnedArchivePort
{
    Task<ArchiveReference?> ReadPinnedAsync(EvidenceGrant grant, string referenceName, CancellationToken cancellationToken);
}

// Evidence may read only the archive objects pinned to its own snapshot. There is no path input and
// no directory listing: a caller names a snapshot, and the pinned reference set decides what is openable.
internal sealed class ArchiveEvidenceService(IPinnedArchivePort pinned, IProtectedFileArchive archive)
{
    internal const int MaximumBytes = 1_048_576;

    internal async Task<ArchiveEvidenceRead> ReadAsync(EvidenceGrant grant, string referenceName,
        CancellationToken cancellationToken)
    {
        var reference = await pinned.ReadPinnedAsync(grant, referenceName, cancellationToken);
        if (reference is null)
        {
            return new("refused_out_of_scope", null, null);
        }

        if (reference.Size > MaximumBytes)
        {
            return new("data_unavailable", null, null);
        }

        await using var stream = await archive.OpenVerifiedAsync(reference, cancellationToken);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (hash != reference.Sha256)
        {
            throw new InvalidDataException("The pinned evidence object failed integrity verification.");
        }

        return new("available", referenceName, hash);
    }
}

internal sealed record ArchiveEvidenceRead(string Outcome, string? ReferenceName, string? ContentHash);
