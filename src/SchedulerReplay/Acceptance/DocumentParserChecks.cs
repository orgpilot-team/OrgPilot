using System.Text;
using System.Text.Json;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.Foundation.Archive;

namespace OrgPilot.Acceptance;

internal static class DocumentParserChecks
{
    internal static async Task RunAsync()
    {
        var count = 0;
        var temporary = Directory.CreateTempSubdirectory("orgpilot-document-");
        try
        {
            var archive = new FileSystemArchive(temporary.FullName);
            var parser = new ArchivedDocumentParser(archive);
            var policy = new DocumentParsePolicy(new HashSet<DocumentFormat> { DocumentFormat.Markdown, DocumentFormat.Csv },
                4096, 10, 512, 8);

            var markdown = await SaveAsync(Encoding.UTF8.GetBytes("\uFEFF# جلسه\r\nادامه\r\n\r\n<script>untrusted</script>"));
            var parsed = await parser.ParseAsync(markdown, DocumentFormat.Markdown, policy, default);
            var retried = await parser.ParseAsync(markdown, DocumentFormat.Markdown, policy, default);
            Check(parsed.Status == "parsed" && parsed.Archive == markdown && parsed.Fragments.SequenceEqual(retried.Fragments) &&
                parsed.Fragments.Select(fragment => fragment.Text).SequenceEqual(["# جلسه\nادامه", "<script>untrusted</script>"]),
                "Verified Markdown produces stable plain-text fragments without interpreting embedded content");

            var csv = await SaveAsync(Encoding.UTF8.GetBytes("id,note\r\n01,\"روز اول, همراه توضیح\"\r\n02,=1+2"));
            var table = await parser.ParseAsync(csv, DocumentFormat.Csv, policy, default);
            using var first = JsonDocument.Parse(table.Fragments[0].Text);
            using var second = JsonDocument.Parse(table.Fragments[1].Text);
            Check(table.Status == "parsed" && first.RootElement.GetProperty("id").GetString() == "01" &&
                first.RootElement.GetProperty("note").GetString() == "روز اول, همراه توضیح" &&
                second.RootElement.GetProperty("note").GetString() == "=1+2",
                "CSV preserves quoting, leading zeros and literal formulas");

            var malformed = await SaveAsync(Encoding.UTF8.GetBytes("id,note\n01,ok\n02"));
            Check(await parser.ParseAsync(malformed, DocumentFormat.Csv, policy, default) is
                { Status: "invalid_csv", Fragments.Count: 0 }, "Malformed late CSV rows discard all candidate fragments");

            var badEncoding = await SaveAsync([0xC3, 0x28]);
            Check(await parser.ParseAsync(badEncoding, DocumentFormat.Markdown, policy, default) is
                { Status: "invalid_encoding", Fragments.Count: 0 }, "Invalid UTF-8 cannot produce an analysis fragment");

            Check(await parser.ParseAsync(csv, DocumentFormat.Csv, policy with { MaximumBytes = 1 }, default) is
                { Status: "invalid_size", Fragments.Count: 0 } &&
                await parser.ParseAsync(csv, DocumentFormat.Csv, policy with { MaximumFragments = 1 }, default) is
                { Status: "fragment_limit", Fragments.Count: 0 } &&
                await parser.ParseAsync(csv, DocumentFormat.Csv, policy with { AllowedFormats = new HashSet<DocumentFormat>() },
                    default) is { Status: "unsupported_format", Fragments.Count: 0 },
                "The active policy bounds bytes, fragments and enabled formats");

            await File.WriteAllTextAsync(Path.Combine(temporary.FullName, markdown.Sha256), "changed bytes");
            Check(await parser.ParseAsync(markdown, DocumentFormat.Markdown, policy, default) is
                { Status: "archive_integrity_failure", Fragments.Count: 0 }, "A changed archive never enters document analysis");

            async Task<ArchiveReference> SaveAsync(byte[] bytes)
            {
                await using var stream = new MemoryStream(bytes, writable: false);
                return await archive.StoreAsync(stream);
            }
        }
        finally
        {
            temporary.Delete(recursive: true);
        }

        Console.WriteLine($"Passed: {count}, Failed: 0, Skipped: 0");
        return;

        void Check(bool passed, string message)
        {
            if (!passed)
            {
                throw new InvalidDataException("Document parser check failed: " + message);
            }

            count++;
            Console.WriteLine("PASS " + message);
        }
    }
}
