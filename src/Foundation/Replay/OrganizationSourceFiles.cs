using Microsoft.VisualBasic.FileIO;
using OrgPilot.Foundation.Archive;

namespace OrgPilot.Foundation.Replay;

public static class OrganizationSourceFiles
{
    public static async Task<IReadOnlyDictionary<string, string>> ReadLabelsAsync(IProtectedFileArchive archive,
        ArchiveReference? units, ArchiveReference? teams, IReadOnlySet<string> scopes, CancellationToken token,
        bool allowMissingFiles = false)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        await AddLabelsAsync(units, 4);
        await AddLabelsAsync(teams, 6);
        return labels;

        async Task AddLabelsAsync(ArchiveReference? source, int width)
        {
            if (source is null)
            {
                return;
            }

            List<string[]> rows;
            try
            {
                rows = await ReadRowsAsync(archive, source, width, token);
            }
            catch (IOException error) when (allowMissingFiles && error is FileNotFoundException or DirectoryNotFoundException)
            {
                return;
            }

            foreach (var row in rows)
            {
                if (scopes.Contains(row[0]) && !string.IsNullOrWhiteSpace(row[1]))
                {
                    labels.Add(row[0], row[1]);
                }
            }
        }
    }

    public static async Task<List<string[]>> ReadRowsAsync(IProtectedFileArchive archive, ArchiveReference reference,
        int width,
        CancellationToken cancellationToken)
    {
        await using var stream = await archive.OpenVerifiedAsync(reference, cancellationToken);
        using var csv = new TextFieldParser(stream);
        csv.SetDelimiters(",");
        if (csv.ReadFields()?.Length != width)
        {
            throw new InvalidDataException("Invalid pinned organization header.");
        }

        var rows = new List<string[]>();
        while (!csv.EndOfData)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (csv.ReadFields() is not { } row || row.Length != width)
            {
                throw new InvalidDataException("Invalid pinned organization row.");
            }

            rows.Add(row);
        }

        return rows;
    }
}
