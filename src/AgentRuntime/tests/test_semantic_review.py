import hashlib
import json
import unittest
from decimal import Decimal
from unittest.mock import AsyncMock
from uuid import uuid4

import httpx

from graphs.report_contract import contract_directory
from graphs.semantic_review import REPORT_PROMPT_VERSION, SemanticReviewNode
from jobs.contracts import Candidate
from jobs.repository import JobRepository
from model_gateway import ModelConfig, ModelGateway
from test_job_runner import claim_fixture


class SemanticReviewTests(unittest.IsolatedAsyncioTestCase):
    def setUp(self) -> None:
        fixture = claim_fixture()
        context = fixture.trusted_context.model_copy(update={
            "contract_version": "1.0", "prompt_version": REPORT_PROMPT_VERSION,
        })
        self.claim = fixture.model_copy(update={"job_type": "AnalyzeSignal", "trusted_context": context})
        self.candidate = Candidate(
            candidate_ref=f"{self.claim.job_id}/candidate/1",
            attempt_number=1, candidate_kind="generation", revision=1,
            predecessor_ref=None, input_context_ref=self.claim.input_context_ref,
            payload_json="{}", payload_hash=hashlib.sha256(b"{}").hexdigest(),
        )
        self.fixtures = json.loads((contract_directory() / "agent-report-v1.fixtures.json")
                                   .read_text(encoding="utf-8"))
        self.projection = self.fixture("SemanticReviewInput")
        self.projection["candidate_ref"] = self.candidate.candidate_ref
        self.repository = AsyncMock(spec=JobRepository)
        self.call_id = uuid4()
        self.repository.reserve_model_call.return_value = {
            "status": "reserved", "call_id": str(self.call_id), "ordinal": 1,
        }
        self.repository.settle_model_call.return_value = True
        self.review_ref = f"{self.claim.job_id}/candidate/2"
        self.repository.save_candidate.return_value = self.review_ref
        self.config = ModelConfig("https://provider.invalid/v1/chat/completions",
                                  "fixture-key", "fixture-model", 16384, 512,
                                  Decimal("1"), Decimal("2"))

    def fixture(self, message_type: str) -> dict:
        return next(item["payload"] for item in self.fixtures
                    if item["message_type"] == message_type and item["valid"])

    def response(self, request: httpx.Request, content: str) -> httpx.Response:
        body = json.loads(request.content)
        self.assertNotIn("tools", body)
        self.assertEqual(body["messages"][1]["content"],
                         json.dumps(self.projection, ensure_ascii=False))
        return httpx.Response(200, json={
            "usage": {"prompt_tokens": 25, "completion_tokens": 10},
            "choices": [{"finish_reason": "stop", "message": {"content": content}}],
        })

    async def review(self, respond):
        async with httpx.AsyncClient(transport=httpx.MockTransport(respond), trust_env=False) as client:
            gateway = ModelGateway(self.repository, self.config, client)
            return await SemanticReviewNode(gateway, self.repository).review(
                self.claim, self.candidate, json.dumps(self.projection, ensure_ascii=False),
                self.claim.deadline_at)

    async def test_pass_is_persisted_as_candidate_not_acceptance(self) -> None:
        content = json.dumps(self.fixture("SemanticReviewOutput"))
        result = await self.review(lambda request: self.response(request, content))
        self.assertEqual(result.status, "review-persisted")
        self.assertEqual(result.call_id, self.call_id)
        self.assertEqual(result.review_candidate_ref, self.review_ref)
        self.assertEqual(hashlib.sha256(result.request_json.encode("utf-8")).hexdigest(),
                         self.repository.reserve_model_call.await_args.args[2])
        self.assertEqual(result.input_hash, hashlib.sha256(
            json.dumps(self.projection, ensure_ascii=False).encode("utf-8")).hexdigest())
        self.repository.save_candidate.assert_awaited_once_with(
            self.claim, 2, "review", self.candidate.candidate_ref, content)
        self.assertEqual(self.repository.reserve_model_call.await_args.args[1],
                         "semantic-review-v1/candidate/1")
        self.repository.fail.assert_not_awaited()

    async def test_nonpass_remains_a_structured_untrusted_review(self) -> None:
        content = json.dumps({
            "schema_version": "1.0", "verdict": "needs_correction",
            "findings": [{"rule_id": "SV-01", "claim_ref": "c", "reason_fa": "شاهد کافی نیست",
                          "evidence_ids": ["N1"]}],
        }, ensure_ascii=False)
        result = await self.review(lambda request: self.response(request, content))
        self.assertEqual(result.status, "review-persisted")
        self.repository.save_candidate.assert_awaited_once_with(
            self.claim, 2, "review", self.candidate.candidate_ref, content)

    async def test_invalid_review_is_not_persisted(self) -> None:
        content = '{"schema_version":"1.0","verdict":"pass","findings":[],"accepted":true}'
        result = await self.review(lambda request: self.response(request, content))
        self.assertEqual(result.status, "invalid-review-completion")
        self.assertEqual(result.call_id, self.call_id)
        self.repository.save_candidate.assert_not_awaited()
        self.repository.settle_model_call.assert_awaited_once()

    async def test_wrong_candidate_or_scope_never_dispatches(self) -> None:
        self.projection["candidate_ref"] = "another-candidate"
        result = await self.review(lambda _: self.fail("Provider dispatch for wrong candidate"))
        self.assertEqual(result.status, "invalid-review-context")
        self.repository.reserve_model_call.assert_not_awaited()

        self.projection["candidate_ref"] = self.candidate.candidate_ref
        self.candidate = self.candidate.model_copy(update={"input_context_ref": "another-context"})
        result = await self.review(lambda _: self.fail("Provider dispatch for wrong context"))
        self.assertEqual(result.status, "invalid-review-context")
        self.repository.reserve_model_call.assert_not_awaited()

    async def test_budget_denial_and_recovery(self) -> None:
        def forbidden(_: httpx.Request) -> httpx.Response:
            self.fail("Unexpected provider dispatch")

        self.repository.reserve_model_call.return_value = {"status": "budget-exhausted"}
        result = await self.review(forbidden)
        self.assertEqual(result.status, "budget-exhausted")
        self.repository.save_candidate.assert_not_awaited()

        content = json.dumps(self.fixture("SemanticReviewOutput"))
        self.repository.reserve_model_call.return_value = {
            "status": "completed", "call_id": str(self.call_id), "content": content,
        }
        result = await self.review(forbidden)
        self.assertEqual(result.review_candidate_ref, self.review_ref)
        self.repository.save_candidate.assert_awaited_once_with(
            self.claim, 2, "review", self.candidate.candidate_ref, content)
        self.repository.settle_model_call.assert_not_awaited()
