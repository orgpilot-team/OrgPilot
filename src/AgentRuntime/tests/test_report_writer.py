import json
import unittest
from unittest.mock import AsyncMock
from uuid import uuid4

from graphs.report_backend import AcceptedReply, AnalysisInputReply, ReviewGate, RuleIssue, WriterBackend
from graphs.report_contract import contract_directory
from graphs.report_generation import CorrectionPlan, GenerationOutcome, ReportGenerationNode
from graphs.report_writer import ReportWriterGraph
from graphs.semantic_review import ReviewOutcome, SemanticReviewNode
from jobs.repository import JobRepository
from test_job_runner import claim_fixture


class WriterGraphTests(unittest.IsolatedAsyncioTestCase):
    def setUp(self):
        fixtures = json.loads((contract_directory() / "agent-report-v1.fixtures.json").read_text())
        context = next(row["payload"] for row in fixtures if row["valid"] and row["message_type"] == "WriterInput")
        context["approved_numbers"] = [{"id": "number", "value": 3, "unit": "count", "label_fa": "تعداد"}]
        self.backend = AsyncMock(spec=WriterBackend)
        self.backend.input.return_value = AnalysisInputReply(input_json=json.dumps(context), context_hash="a" * 64)
        self.backend.prepare_review.return_value = ReviewGate(status="review-required", review_input="{}", issues=[])
        self.backend.accept.return_value = AcceptedReply(block_ref="narrative", validation_receipt_ref="receipt")
        initial = claim_fixture()
        self.claim = initial.model_copy(update={"job_type": "WriteManagerReport", "run_id": "run",
            "trusted_context": initial.trusted_context.model_copy(update={
                "contract_version": "1.0", "prompt_version": "report-v1", "subject_ref": "report",
                "evidence_refs": ["report"]})})
        first = f"{self.claim.job_id}/candidate/1"
        self.repository = AsyncMock(spec=JobRepository)
        self.repository.load_candidates.return_value = [
            type("CandidatePointer", (), {"candidate_ref": first})(),
            type("CandidatePointer", (), {"candidate_ref": f"{self.claim.job_id}/candidate/2"})(),
        ]
        self.generation = AsyncMock(spec=ReportGenerationNode)
        self.generation.generate.return_value = GenerationOutcome("generation-persisted", uuid4(), first, "{}")
        self.reviewer = AsyncMock(spec=SemanticReviewNode)
        self.reviewer.review.return_value = ReviewOutcome("review-persisted", uuid4(), "review", "a" * 64, "{}")
        self.graph = ReportWriterGraph(self.backend, self.repository, self.generation, self.reviewer, 5)

    async def test_acceptance_requires_backend_gate_and_review(self):
        self.assertTrue(await self.graph.authorize(self.claim))
        await self.graph.execute(self.claim, None, [], self.repository)
        self.backend.accept.assert_awaited_once()
        self.reviewer.review.assert_awaited_once()
        self.assertEqual(self.repository.save_checkpoint.await_count, 2)
        self.repository.fail.assert_not_awaited()

    async def test_scope_denial_never_generates(self):
        self.backend.input.return_value = None
        self.assertFalse(await self.graph.authorize(self.claim))
        await self.graph.execute(self.claim, None, [], self.repository)
        self.generation.generate.assert_not_awaited()
        self.backend.accept.assert_not_awaited()

    async def test_correction_is_bounded_and_never_bypasses_backend(self):
        repair = ReviewGate(status="needs-correction", review_input=None,
                            issues=[RuleIssue(rule_id="DV-10", field_path="/", code="coverage", hard_rejection=False)])
        self.backend.prepare_review.side_effect = [repair, repair]
        self.backend.prepare_correction.return_value = CorrectionPlan(
            receipt_ref=self.claim.job_id + "/validation/correction/1", revision=2,
            predecessor_ref=self.claim.job_id + "/candidate/1", prompt="safe repair")
        self.generation.correct.return_value = GenerationOutcome(
            "generation-persisted", uuid4(), self.claim.job_id + "/candidate/2", "{}")
        await self.graph.execute(self.claim, None, [], self.repository)
        self.backend.prepare_correction.assert_awaited_once()
        self.generation.correct.assert_awaited_once()
        self.backend.accept.assert_not_awaited()
        self.repository.fail.assert_awaited_once_with(self.claim, "review-failed", False)

class WriterTransportTests(unittest.IsolatedAsyncioTestCase):
    """Run real generation, gateway and review nodes with no network/provider."""
    async def asyncSetUp(self):
        from decimal import Decimal
        import httpx
        from model_gateway import ModelConfig, ModelGateway
        from jobs.contracts import Candidate
        import hashlib

        fixtures = json.loads((contract_directory() / "agent-report-v1.fixtures.json").read_text())
        def fixture(kind):
            return next(row["payload"] for row in fixtures if row["valid"] and row["message_type"] == kind)
        self.context = fixture("WriterInput")
        self.context["approved_numbers"] = [{"id": "number", "value": 3, "unit": "count", "label_fa": "تعداد"}]
        self.output = fixture("WriterOutput")
        self.review_input = next(row["payload"] for row in fixtures if row["valid"]
                                 and row["message_type"] == "SemanticReviewInput"
                                 and row["payload"]["candidate_type"] == "writer")
        self.review_output = fixture("SemanticReviewOutput")
        initial = claim_fixture()
        self.claim = initial.model_copy(update={"job_type": "WriteManagerReport", "run_id": "run",
            "trusted_context": initial.trusted_context.model_copy(update={
                "contract_version": "1.0", "prompt_version": "report-v1", "subject_ref": "report",
                "evidence_refs": ["report"]})})
        self.backend = AsyncMock(spec=WriterBackend)
        self.backend.input.return_value = AnalysisInputReply(input_json=json.dumps(self.context), context_hash="a" * 64)
        self.backend.prepare_review.side_effect = self.prepare_review
        self.backend.accept.return_value = AcceptedReply(block_ref="narrative", validation_receipt_ref="receipt")
        self.repository = AsyncMock(spec=JobRepository)
        self.repository.reserve_model_call.side_effect = self.reserve
        self.repository.settle_model_call.side_effect = self.settle
        self.repository.load_candidates.side_effect = lambda _: list(self.candidates.values())
        self.calls = {}
        self.candidates = {}
        self.requests = []
        self.deny_budget = False
        self.reject_first = False
        self.invalid_review = False

        def save_candidate(claim, revision, kind, predecessor, payload):
            ref = f"{claim.job_id}/candidate/{revision}"
            self.candidates[revision] = Candidate(candidate_ref=ref, attempt_number=claim.attempt_number,
                candidate_kind=kind, revision=revision, predecessor_ref=predecessor,
                input_context_ref=claim.input_context_ref, payload_json=payload,
                payload_hash=hashlib.sha256(payload.encode()).hexdigest())
            return ref
        self.repository.save_candidate.side_effect = save_candidate
        self.client = httpx.AsyncClient(transport=httpx.MockTransport(self.provider), trust_env=False)
        self.addAsyncCleanup(self.client.aclose)
        gateway = ModelGateway(self.repository, ModelConfig("https://provider.invalid/v1/chat/completions",
            "fixture-key", "fixture-model", 131072, 4096, Decimal("0"), Decimal("0")), self.client)
        self.graph = ReportWriterGraph(self.backend, self.repository,
            ReportGenerationNode(gateway, self.repository), SemanticReviewNode(gateway, self.repository), 5)

    def reserve(self, claim, step, request_hash, *args):
        if self.deny_budget:
            return {"status": "budget-exhausted"}
        if step in self.calls:
            call = self.calls[step]
            self.assertEqual(call["hash"], request_hash)
            return {"status": "completed", "call_id": call["id"], "content": call["content"]}
        self.calls[step] = {"id": str(uuid4()), "hash": request_hash}
        return {"status": "reserved", "call_id": self.calls[step]["id"], "ordinal": 1}

    def settle(self, claim, call_id, status, input_tokens, output_tokens, latency, content, failure, retryable):
        call = next(call for call in self.calls.values() if call["id"] == str(call_id))
        self.assertEqual(status, "succeeded")
        call["content"] = content
        return True

    def provider(self, request):
        import httpx
        body = json.loads(request.content)
        self.requests.append(body)
        context = json.loads(body["messages"][1]["content"])
        if context.get("candidate_type") == "writer":
            output = {} if self.invalid_review else self.review_output
        else:
            self.assertEqual(context, self.context)
            output = {} if self.reject_first and len(self.requests) == 1 else self.output
        return httpx.Response(200, json={"usage": {"prompt_tokens": 25, "completion_tokens": 10},
            "choices": [{"finish_reason": "stop", "message": {"content": json.dumps(output, ensure_ascii=False)}}]})

    def prepare_review(self, claim, report_id, generation):
        revision = int(generation.candidate_ref.rsplit("/", 1)[-1])
        if self.reject_first and revision == 1:
            return ReviewGate(status="needs-correction", review_input=None,
                issues=[RuleIssue(rule_id="DV-01", field_path="/", code="schema", hard_rejection=False)])
        projection = dict(self.review_input, candidate_ref=generation.candidate_ref)
        return ReviewGate(status="review-required", review_input=json.dumps(projection), issues=[])

    async def execute(self):
        await self.graph.execute(self.claim, None, list(self.candidates.values()), self.repository)

    async def test_real_nodes_accept_and_recover_without_new_model_calls(self):
        self.assertTrue(await self.graph.authorize(self.claim))
        await self.execute()
        self.backend.accept.assert_awaited_once()
        self.assertEqual(len(self.requests), 2)
        self.assertEqual([c.candidate_kind for c in self.candidates.values()], ["generation", "review"])
        self.assertEqual(json.loads(self.candidates[1].payload_json), self.output)
        self.repository.fail.assert_not_awaited()
        self.claim = self.claim.model_copy(update={"attempt_number": 2, "lease_token": uuid4()})
        await self.execute()
        self.assertEqual(self.backend.accept.await_count, 2)
        self.assertEqual(len(self.requests), 2)
        self.repository.fail.assert_not_awaited()

    async def test_real_nodes_repair_one_invalid_generation(self):
        self.reject_first = True
        self.backend.prepare_correction.return_value = CorrectionPlan(
            receipt_ref=self.claim.job_id + "/validation/correction/1", revision=2,
            predecessor_ref=self.claim.job_id + "/candidate/1", prompt="Backend-approved repair")
        await self.execute()
        self.assertEqual(len(self.requests), 3)
        self.assertEqual([c.candidate_kind for c in self.candidates.values()], ["generation", "correction", "review"])
        self.assertEqual(json.loads(self.candidates[1].payload_json), {})
        self.backend.prepare_correction.assert_awaited_once()
        self.backend.accept.assert_awaited_once()
        self.repository.fail.assert_not_awaited()

    async def test_budget_denial_stops_generation_without_dispatch(self):
        self.deny_budget = True
        await self.execute()
        self.assertEqual(self.requests, [])
        self.backend.accept.assert_not_awaited()
        self.repository.fail.assert_awaited_once_with(self.claim, "generation-failed", False)

    async def test_invalid_review_never_reaches_acceptance(self):
        self.invalid_review = True
        await self.execute()
        self.assertEqual(len(self.requests), 2)
        self.backend.accept.assert_not_awaited()
        self.repository.fail.assert_awaited_once_with(self.claim, "review-failed", False)
