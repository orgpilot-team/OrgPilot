using System.Text.Json.Nodes;
using OrgPilot.BackendApi.Modules.PublicationDelivery;

namespace OrgPilot.Acceptance;

internal static class ReportLocalRuleChecks
{
    internal static void Run()
    {
        using var stream = typeof(ReportLocalRuleChecks).Assembly
            .GetManifestResourceStream("agent-report-v1.fixtures.json")
            ?? throw new InvalidOperationException("Shared report fixtures are missing.");
        var fixtures = JsonNode.Parse(stream)!.AsArray();
        JsonObject Fixture(string name) => fixtures.First(item => item!["message_type"]!.GetValue<string>() == name
            && item["valid"]!.GetValue<bool>())!["payload"]!.DeepClone().AsObject();

        var input = Fixture("AnalysisInput");
        var output = Fixture("AnalysisOutput");
        var first = input["evidence"]![0]!.AsObject();
        first["id"] = "a";
        input["signal"]!["value_ref"] = "a";
        var second = first.DeepClone().AsObject();
        second["id"] = "b";
        second["source_refs"] = new JsonArray(JsonValue.Create("second-query"));
        input["evidence"]!.AsArray().Add(second);
        var witnesses = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            ["a"] = new HashSet<string>(["source-a"], StringComparer.Ordinal),
            ["b"] = new HashSet<string>(["source-b"], StringComparer.Ordinal)
        };
        IReadOnlyList<ReportRuleIssue> Analyze() => ReportLocalRules.CheckAnalysis(input.ToJsonString(),
            output.ToJsonString(), witnesses, new AnalysisBounds());
        Check(Analyze().Count == 0, "valid local references and independent witnesses");
        witnesses["b"] = new HashSet<string>(["source-a"], StringComparer.Ordinal);
        Check(Analyze().Any(issue => issue.RuleId == "DV-06"), "distinct refs cannot fake independent witnesses");
        witnesses["b"] = new HashSet<string>(["source-b"], StringComparer.Ordinal);
        output["probable_causes"]![0]!["text_fa"] = "مقدار {{number:a}}";
        Check(Analyze().Count == 0, "approved numeric placeholder");
        output["probable_causes"]![0]!["text_fa"] = "مقدار ۱۲";
        Check(Analyze().Any(issue => issue.RuleId == "DV-08"), "unbound Persian digits denied");
        output["probable_causes"]![0]!["text_fa"] = "مقدار {{number:other}}";
        Check(Analyze().Any(issue => issue.HardRejection), "unknown placeholder is hard rejection");
        var writerInput = Fixture("WriterInput");
        var writerOutput = Fixture("WriterOutput");
        Check(ReportLocalRules.CheckWriter(writerInput.ToJsonString(), writerOutput.ToJsonString()).Count == 0,
            "empty canonical report writer projection");
        writerOutput["item_narratives"]!.AsArray().Add(JsonNode.Parse("""
            {"item_id":"unknown","title_fa":"عنوان","narrative_fa":"متن","suggested_question_fa":null,
             "cause_refs":[],"decision_option_refs":[]}
            """));
        Check(ReportLocalRules.CheckWriter(writerInput.ToJsonString(), writerOutput.ToJsonString())
            .Any(issue => issue.HardRejection), "writer cannot introduce report item");
        var reviewInput = Fixture("SemanticReviewInput");
        var reviewOutput = Fixture("SemanticReviewOutput");
        Check(ReportLocalRules.CheckReview(reviewInput.ToJsonString(), reviewOutput.ToJsonString()).Count == 0,
            "valid review shape and references");
        reviewOutput["verdict"] = "reject";
        reviewOutput["findings"]!.AsArray().Add(JsonNode.Parse("""
            {"rule_id":"SV-01","claim_ref":"unknown","reason_fa":"شواهد ناکافی","evidence_ids":[]}
            """));
        Check(ReportLocalRules.CheckReview(reviewInput.ToJsonString(), reviewOutput.ToJsonString())
            .Any(issue => issue.HardRejection), "review cannot invent claim identity");
        output["probable_causes"]![0]!["text_fa"] = "مقدار {{number:a}}";
        var analysisReview = JsonNode.Parse(ReportSemanticReviewBuilder.ForAnalysis("candidate-a",
            input.ToJsonString(), output.ToJsonString())!)!;
        Check(analysisReview["candidate_ref"]!.GetValue<string>() == "candidate-a"
            && analysisReview["evidence"]!.AsArray().Count == input["evidence"]!.AsArray().Count
            && analysisReview["claims"]!.AsArray().Any(claim => claim!["field_path"]!.GetValue<string>()
                == "/probable_causes/0/text_fa")
            && analysisReview["validation_rules"]!.AsArray().Count == 6,
            "analysis review retains exact candidate identity, all evidence and applicable rules");
        writerOutput = Fixture("WriterOutput");
        var writerReview = JsonNode.Parse(ReportSemanticReviewBuilder.ForWriter("candidate-w",
            writerInput.ToJsonString(), writerOutput.ToJsonString()))!;
        Check(writerReview["validation_rules"]!.AsArray().Count == 8
            && writerReview["claims"]!.AsArray().Any(claim =>
                claim!["field_path"]!.GetValue<string>() == "/summary_fa")
            && writerReview["evidence"]!.AsArray().All(fact => fact!["kind"]!.GetValue<string>()
                is "canonical_fact" or "accepted_claim" or "limitation"),
            "writer review receives approved facts rather than raw evidence");
        Console.WriteLine("PASS Semantic review projections retain claims and applicable authorized context");
        Console.WriteLine("PASS Local report deterministic gates; authorization and semantic acceptance remain separate");
    }

    private static void Check(bool success, string name)
    {
        if (!success)
        {
            throw new InvalidDataException("Report local rule check failed: " + name);
        }
    }
}
