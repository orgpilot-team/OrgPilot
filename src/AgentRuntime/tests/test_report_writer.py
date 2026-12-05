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
