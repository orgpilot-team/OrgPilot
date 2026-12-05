using System.Security.Cryptography;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed class SubmissionDirectory(string outputDirectory)
{
    private readonly string _root = Path.GetFullPath(outputDirectory);

    internal async Task WriteAsync(string[] parts, byte[] contents, string hash, CancellationToken token)
    {
        RequireDirectory(_root);
        var destination = Path.GetFullPath(Path.Combine(_root, Path.Combine(parts)));
        var relative = Path.GetRelativePath(_root, destination);
        if (Path.IsPathRooted(relative) || relative == "." || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new IOException("The submission file is outside the configured output directory.");
        }

        var parent = _root;
        foreach (var part in parts[..^1])
        {
            parent = Path.Combine(parent, part);
            Directory.CreateDirectory(parent);
            RequireDirectory(parent);
        }

        if (await MatchesExistingAsync(destination, hash, token))
        {
            return;
        }

        var temporary = Path.Combine(parent, "." + Guid.NewGuid().ToString("N") + ".partial");
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 4096, FileOptions.Asynchronous))
            {
                await file.WriteAsync(contents, token);
                file.Flush(flushToDisk: true);
            }

            token.ThrowIfCancellationRequested();
            try
            {
                File.Move(temporary, destination, overwrite: false);
            }
            catch (IOException)
            {
                // A concurrent export of this exact reservation may have completed the rename first.
                if (!await MatchesExistingAsync(destination, hash, token))
                {
                    throw;
                }
            }
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static void RequireDirectory(string path)
    {
        var attributes = File.GetAttributes(path);
        if (!attributes.HasFlag(FileAttributes.Directory) || attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new IOException("The submission path must use ordinary directories inside the output mount.");
        }
    }

    private static async Task<bool> MatchesExistingAsync(string path, string expected, CancellationToken token)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (FileNotFoundException)
        {
            return false;
        }

        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
        {
            throw new IOException("The submission destination must be an ordinary file.");
        }

        await using var file = File.OpenRead(path);
        var existing = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token));
        if (existing != expected)
        {
            throw new IOException("The existing submission file has different contents.");
        }

        return true;
    }
}
