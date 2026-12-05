using System.Collections.Concurrent;
using System.Security.Cryptography;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.PublicationDelivery;

namespace OrgPilot.Acceptance;

internal static class SubmissionExportChecks
{
    internal static async Task RunAsync(string dataDirectory)
    {
        var directory = Directory.CreateTempSubdirectory("orgpilot-submission-");
        var passed = 0;
        try
        {
            var store = new ReceiptStore();
            var export = new SubmissionExporter(new(dataDirectory), new(directory.FullName), store);
            const string brief = """
                {"report_day":62,"manager_id":"manager-A","items":[],"numbers":[],"data_issues":[],"text_fa":"گزارش روزانه"}
                """;
            const string answer = """
                {"question_id":"Q07","manager_id":"manager-A","answer_status":"data_unavailable","answer_fa":"داده در دسترس نیست"}
                """;

            var copies = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
                export.ExportBriefAsync("publication-A/1", 62, "manager-A", brief, "trace-A", [], default)));
            var expectedPath = Path.Combine(directory.FullName, "briefs", "day_062", "manager-A.json");
            var hash = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(expectedPath)));
            Check(copies.Distinct().Count() == 1 && copies[0].RelativePath == "briefs/day_062/manager-A.json" &&
                copies[0].ContentHash == hash && await File.ReadAllTextAsync(expectedPath) == brief,
                "Concurrent exports commit one complete brief and preserve its hash and receipt");

            await RejectAsync<InvalidOperationException>(() => export.ExportBriefAsync("publication-A/2", 62,
                "manager-A", brief, "trace-A", [], default));
            Check(await File.ReadAllTextAsync(expectedPath) == brief,
                "A different publication cannot replace the existing formal artifact");

            await RejectAsync<InvalidDataException>(() => export.ExportBriefAsync("bad", 63,
                "manager-A", brief, "trace-A", [], default));
            await RejectAsync<InvalidDataException>(() => export.ExportBriefAsync("bad", 62,
                "manager-A", brief.Insert(1, "\"charts\":[],"), "trace-A", [], default));
            await RejectAsync<InvalidDataException>(() => export.ExportAnswerAsync("bad", "Q07",
                answer.Replace("data_unavailable", "execution_failed", StringComparison.Ordinal), "trace-A", default));
            Check(store.Count == 1, "Schema, internal fields and path identity are checked before reservation");

            foreach (var id in new[] { "..", "../elsewhere", "nested\\id", "C:\\absolute", "AUX", "terminal." })
            {
                await RejectAsync<ArgumentException>(() => export.ExportAnswerAsync("bad-path", id,
                    answer, "trace-A", default));
            }
            Check(store.Count == 1, "A traversal, absolute path or device name cannot create an export reservation");

            store.FailNextCompletion = true;
            await RejectAsync<IOException>(() => export.ExportAnswerAsync("answer-Q07/1", "Q07", answer,
                "original-trace", default));
            var answerPath = Path.Combine(directory.FullName, "qa", "Q07.json");
            Check(await File.ReadAllTextAsync(answerPath) == answer && store.CompletedCount == 1,
                "A lost receipt after rename preserves a complete immutable answer");

            var recovered = await export.ExportAnswerAsync("answer-Q07/1", "Q07", answer, "retry-trace", default);
            Check(recovered.RelativePath == "qa/Q07.json" && recovered.TraceId == "original-trace" &&
                directory.GetFiles("*", SearchOption.AllDirectories).Length == 2,
                "Retry settles the existing answer and preserves the original trace without temporary files");

            await File.WriteAllTextAsync(answerPath, "different content");
            await RejectAsync<IOException>(() => export.ExportAnswerAsync("answer-Q07/1", "Q07", answer,
                "retry-trace", default));
            Check(await File.ReadAllTextAsync(answerPath) == "different content",
                "An existing conflicting file is detected and never overwritten");

            const string numericBrief = """
                {"report_day":63,"manager_id":"manager-A","data_issues":[],"text_fa":"گزارش روزانه",
                 "items":[{"item_id":"item","status":"new","kpi_id":"KPI","entity_id":"ORG","dim":"web",
                           "kpi_date":"2026-11-30","value":17.125,"causes":[],"owner_manager_id":"manager-A"}],
                 "numbers":[{"kpi_id":"KPI","entity_id":"ORG","dim":"web","kpi_date":"2026-11-30",
                             "value":17.125,"query_id":"approved-query"}]}
                """;
            ReportEvidenceNumber[] approved = [new("ORG", "KPI", new(2026, 11, 30), 17.125m,
                "approved-query", "channel", "web")];
            var reserved = store.Count;
            foreach (var (original, altered) in new[]
            {
                ("approved-query", "wrong-query"), ("17.125", "17.124"),
                ("17.125", "17.12500000000000000000000000000000000001"), ("\"ORG\"", "\"TEAM\""),
                ("\"web\"", "\"store\""), ("2026-11-30", "2026-12-01")
            })
            {
                await RejectAsync<InvalidDataException>(() => export.ExportBriefAsync("numeric/1", 63, "manager-A",
                    numericBrief.Replace(original, altered, StringComparison.Ordinal), "trace-A", approved, default));
            }

            await RejectAsync<InvalidDataException>(() => export.ExportBriefAsync("numeric/1", 63, "manager-A",
                numericBrief.Replace("17.125,\"causes\"", "25,\"causes\"", StringComparison.Ordinal),
                "trace-A", approved, default));
            Check(store.Count == reserved, "Numeric mismatches fail before reservation, including a different canonical item value");

            var verified = await export.ExportBriefAsync("numeric/1", 63, "manager-A", numericBrief, "trace-A", approved, default);
            Check(verified.RelativePath == "briefs/day_063/manager-A.json",
                "Exact KPI values retain their approved query, date, dimension and scope in the formal brief");
        }
        finally
        {
            directory.Delete(recursive: true);
        }

        Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");
        return;

        void Check(bool result, string name)
        {
            if (!result)
            {
                throw new InvalidDataException("Submission export check failed: " + name);
            }

            passed++;
            Console.WriteLine("PASS " + name);
        }
    }

    private static async Task RejectAsync<T>(Func<Task<ExportReceipt>> action) where T : Exception
    {
        try
        {
            await action();
        }
        catch (T)
        {
            return;
        }

        throw new InvalidDataException("Submission export allowed an invalid operation.");
    }

    private sealed class ReceiptStore : ISubmissionReceiptStore
    {
        private readonly ConcurrentDictionary<string, (string Artifact, string Hash, string Trace)> _reservations = new();
        private readonly ConcurrentDictionary<string, ExportReceipt> _completed = new();

        internal int Count => _reservations.Count;
        internal int CompletedCount => _completed.Count;
        internal bool FailNextCompletion { get; set; }

        public Task<bool> ReserveAsync(string path, string artifactRef, string hash, string traceId,
            CancellationToken token)
        {
            var stored = _reservations.GetOrAdd(path, (artifactRef, hash, traceId));
            return Task.FromResult(stored.Artifact == artifactRef && stored.Hash == hash);
        }

        public Task<ExportReceipt?> CompleteAsync(string path, string artifactRef, string hash,
            CancellationToken token)
        {
            if (FailNextCompletion)
            {
                FailNextCompletion = false;
                throw new IOException("Simulated lost receipt.");
            }

            var stored = _reservations[path];
            return Task.FromResult<ExportReceipt?>(_completed.GetOrAdd(path,
                new ExportReceipt(path, artifactRef, hash, stored.Trace, DateTimeOffset.UtcNow)));
        }
    }
}
