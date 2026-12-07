using System.Text.Json;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.BackendApi.Modules.PublicationDelivery;

namespace OrgPilot.Acceptance;

internal static class QuestionAnswerChecks
{
    internal static void Run(string dataDirectory)
    {
        var passed = 0;
        var actor = new AuthenticatedManager("manager-A");
        var query = Guid.NewGuid();
        using var evidence = JsonDocument.Parse("""{"measure":"KPI","value":17.125,"source_query_id":"registered-source"}""");
        var answer = ScopedQuestionAnswerService.FromAuthorizedRead("Q07", actor,
            new(query, "available", [evidence.RootElement]));
        var output = JsonSerializer.SerializeToElement(answer);
        var row = output.GetProperty("rows")[0];
        Check(new SubmissionSchemas(dataDirectory).IsValid("qa_answer_schema.json", output) &&
            output.GetProperty("answer_status").GetString() == "answered" &&
            row.GetProperty("query_id").GetGuid() == query && row.GetProperty("value").GetDecimal() == 17.125m &&
            row.GetProperty("source_query_id").GetString() == "registered-source" &&
            !output.TryGetProperty("sql", out _), "QA preserves exact query values and lineage in the formal schema");

        foreach (var state in new[] { "data_unavailable", "refused_out_of_scope" })
        {
            var empty = ScopedQuestionAnswerService.FromAuthorizedRead("Q07", actor, new(query, state, []));
            Check(empty.AnswerStatus == state && !JsonSerializer.SerializeToElement(empty).TryGetProperty("rows", out _),
                "Non-answer state remains distinct without evidence rows: " + state);
        }

        using var forged = JsonDocument.Parse("""{"query_id":"fake","value":300}""");
        Check(IsRejected(new(query, "refused_out_of_scope", [evidence.RootElement])) &&
            IsRejected(new(query, "execution_failed", [])) &&
            IsRejected(new(Guid.Empty, "available", [evidence.RootElement])) &&
            IsRejected(new(query, "available", [forged.RootElement])),
            "Failed execution, leaked rows and fake query IDs never produce a QA response");

        const string modelSql = "SELECT measure,value FROM metrics";
        var completion = JsonSerializer.Serialize(new { kind = "adhoc", sql = modelSql });
        var candidate = JsonSerializer.Serialize(new { kind = "adhoc", sql = modelSql, model_call_id = Guid.NewGuid() });
        Check(QuestionCandidateRules.Parse("registered", """{"kind":"registered"}""", null)?.Kind == "registered" &&
            QuestionCandidateRules.Parse("registered", """{"kind":"registered","value":999}""", null) is null,
            "Registered question routes cannot supply fabricated evidence");
        Check(QuestionCandidateRules.Parse("adhoc", candidate, completion)?.Sql == modelSql &&
            QuestionCandidateRules.Parse("adhoc", candidate, null) is null &&
            QuestionCandidateRules.Parse("adhoc", candidate, """{"kind":"adhoc","sql":"SELECT value FROM metrics"}""") is null,
            "Ad-hoc routes must match the persisted model completion");
        Check(QuestionCandidateRules.Parse("refused", """{"kind":"registered"}""", null) is null &&
            QuestionCandidateRules.Parse("adhoc", """{"kind":"adhoc","kind":"clarification","sql":null}""", completion) is null,
            "Question routes cannot override authorization or contain ambiguous fields");

        Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");
        return;

        bool IsRejected(EvidenceRead read)
        {
            try
            {
                _ = ScopedQuestionAnswerService.FromAuthorizedRead("Q07", actor, read);
                return false;
            }
            catch (InvalidDataException)
            {
                return true;
            }
        }

        void Check(bool result, string name)
        {
            if (!result)
            {
                throw new InvalidDataException("Question answer check failed: " + name);
            }

            passed++;
            Console.WriteLine("PASS " + name);
        }
    }
}
