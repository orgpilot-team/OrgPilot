import asyncio
import hashlib
import json
import unittest
from decimal import Decimal
from unittest.mock import AsyncMock
from uuid import uuid4

import httpx

from graphs.report_analysis import GRAPH_VERSION, SCHEMA_VERSION, ReportAnalysisGraph
from graphs.report_backend import AnalysisBackend
from graphs.report_contract import contract_directory
from graphs.report_generation import ReportGenerationNode
from graphs.semantic_review import SemanticReviewNode
from jobs.contracts import Candidate, Checkpoint, LifecyclePolicy
from jobs.job_runner import JobRunner
from jobs.repository import JobRepository
from model_gateway import ModelConfig, ModelGateway
from test_job_runner import claim_fixture


class AnalyzerGraphTests(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self):
        fixtures = json.loads((contract_directory() / "agent-report-v1.fixtures.json").read_text())
        self.input = next(i["payload"] for i in fixtures if i["message_type"] == "AnalysisInput" and i["valid"])
        self.generation = next(i["payload"] for i in fixtures if i["message_type"] == "AnalysisOutput"
                               and i["valid"] and i["payload"]["analysis_status"] == "insufficient_evidence")
        self.review_input = next(i["payload"] for i in fixtures if i["message_type"] == "SemanticReviewInput" and i["valid"])
        self.review_output = next(i["payload"] for i in fixtures if i["message_type"] == "SemanticReviewOutput" and i["valid"])
        initial = claim_fixture()
        self.claim = initial.model_copy(update={"job_type": "AnalyzeSignal", "run_id": "run",
            "trusted_context": initial.trusted_context.model_copy(update={
                "contract_version": "1.0", "prompt_version": "report-v1", "subject_ref": "sig",
                "evidence_refs": ["report"]})})
        self.review_input["candidate_ref"] = self.claim.job_id + "/candidate/1"
        self.repository = AsyncMock(spec=JobRepository)
        self.repository.renew.return_value = self.claim.lease_until
        self.repository.load_checkpoint.return_value = None
        self.repository.reserve_model_call.side_effect = self.reserve
        self.repository.settle_model_call.side_effect = self.settle
        self.repository.save_candidate.side_effect = self.save_candidate
        self.repository.load_candidates.side_effect = lambda _: list(self.candidates.values())
        self.repository.save_checkpoint.side_effect = self.save_checkpoint
        self.calls = {}
        self.tool_requests = []
        self.tool_results = []
        self.maximum_requests = 3
        self.candidates = {}
        self.checkpoints = {}
        self.provider_requests = []
        self.backend_requests = []
        self.gate_status = "review-required"
        self.input_status = 200
        self.accept_status = 200
        self.accepted = False
        self.repair_mode = None
        self.corrected_gate_status = "review-required"
        self.repair_prompt = "Backend-approved correction instructions"
        self.backend_client = httpx.AsyncClient(base_url="http://backend.invalid", trust_env=False,
                                                transport=httpx.MockTransport(self.backend))
        self.model_client = httpx.AsyncClient(trust_env=False, transport=httpx.MockTransport(self.provider))
        self.addAsyncCleanup(self.backend_client.aclose)
        self.addAsyncCleanup(self.model_client.aclose)
        model = ModelGateway(self.repository,
                             ModelConfig("https://provider.invalid/v1/chat/completions", "key", "model",
                                         16384, 512, Decimal("1"), Decimal("2")), self.model_client)
        self.graph = ReportAnalysisGraph(AnalysisBackend(self.backend_client), self.repository,
                                        ReportGenerationNode(model, self.repository),
                                        SemanticReviewNode(model, self.repository), model, 5)

    def reserve(self, claim, step, request_hash, *args):
        if step in self.calls:
            call = self.calls[step]
            self.assertEqual(call["hash"], request_hash)
            return {"status": "completed", "call_id": call["id"], "content": call["content"]}
        call = self.calls[step] = {"id": str(uuid4()), "hash": request_hash}
        return {"status": "reserved", "call_id": call["id"], "ordinal": 1}

    def settle(self, claim, call_id, status, input_tokens, output_tokens, latency, content, failure, retryable):
        call = next(c for c in self.calls.values() if c["id"] == str(call_id))
        self.assertEqual(status, "succeeded")
        call["content"] = content
        return True

    def save_candidate(self, claim, revision, kind, predecessor, payload):
        ref = f"{claim.job_id}/candidate/{revision}"
        if revision in self.candidates:
            self.assertEqual(self.candidates[revision].payload_json, payload)
            return ref
        self.candidates[revision] = Candidate(candidate_ref=ref, attempt_number=claim.attempt_number,
            candidate_kind=kind, revision=revision, predecessor_ref=predecessor,
            input_context_ref=claim.input_context_ref, payload_json=payload,
            payload_hash=hashlib.sha256(payload.encode()).hexdigest())
        return ref

    def save_checkpoint(self, claim, sequence, graph_version, schema_version, state):
        self.assertEqual((graph_version, schema_version), (GRAPH_VERSION, SCHEMA_VERSION))
        if sequence in self.checkpoints:
            self.assertEqual(self.checkpoints[sequence].state, state)
            return self.checkpoints[sequence].checkpoint_id
        ref = f"{claim.job_id}/checkpoint/{sequence}"
        self.checkpoints[sequence] = Checkpoint(checkpoint_id=ref, attempt_number=claim.attempt_number,
            sequence=sequence, graph_version=graph_version, schema_version=schema_version,
            input_context_ref=claim.input_context_ref, state=state)
        return ref

    def envelope(self, count):
        return {"schema_version": "1.0", "analysis_input": self.input,
                "supplementary_results": self.tool_results[:count]}

    def provider(self, request):
        body = json.loads(request.content)
        self.provider_requests.append(body)
        input_message = json.loads(body["messages"][1]["content"])
        is_selection = body["messages"][0]["content"] == (
            contract_directory() / "evidence-selection-v1.txt").read_text().rstrip("\n")
        is_review = input_message.get("candidate_type") == "analyzer"
        if is_selection:
            index = len(input_message["supplementary_results"])
            self.assertEqual(input_message, self.envelope(index))
            content = {"request_evidence": self.tool_requests[index] if index < len(self.tool_requests) else None}
        elif is_review:
            self.assertIn("prepare-review", self.backend_requests)
            projection = json.loads(body["messages"][1]["content"])
            if self.repair_mode == "semantic" and projection["candidate_ref"].endswith("/1"):
                content = {"schema_version": "1.0", "verdict": "needs_correction",
                           "findings": [{"rule_id": "SV-01", "claim_ref": "c", "reason_fa": "unsupported",
                                         "evidence_ids": []}]}
            else:
                content = self.review_output
        else:
            self.assertEqual(input_message, self.envelope(len(self.tool_results)))
            content = ({} if self.repair_mode == "structural" and
                       body["messages"][0]["content"] != self.repair_prompt else self.generation)
        return httpx.Response(200, json={"usage": {"prompt_tokens": 25, "completion_tokens": 10},
            "choices": [{"finish_reason": "stop", "message": {"content": json.dumps(content, ensure_ascii=False)}}]})

    def backend(self, request):
        path = request.url.path.rsplit("/", 1)[-1]
        self.backend_requests.append(path)
        body = json.loads(request.content)
        self.assertEqual(body["fence"], {"jobId": self.claim.job_id, "attemptNumber": self.claim.attempt_number,
                                         "leaseToken": str(self.claim.lease_token)})
        if path == "input":
            self.assertEqual(body["reportId"], "report")
            return httpx.Response(self.input_status, json={
                "input_json": json.dumps(self.input, ensure_ascii=False), "context_hash": "a" * 64})
        if path == "selection-context":
            ordinal = body["ordinal"]
            self.assertLessEqual(ordinal - 1, len(self.tool_results))
            return httpx.Response(200, json={"model_input_json": json.dumps(self.envelope(ordinal - 1), ensure_ascii=False),
                                             "maximum_requests": self.maximum_requests})
        if path == "apply-selection":
            ordinal = body["ordinal"]
            call = self.calls[f"report-v1/evidence-selection/{ordinal}"]
            self.assertEqual(body["callId"], call["id"])
            self.assertEqual(hashlib.sha256(body["requestJson"].encode()).hexdigest(), call["hash"])
            selector = json.loads(call["content"])["request_evidence"]
            if selector is None:
                return httpx.Response(200, json={"status": "finished", "result_json": None})
            available = "operation_id" in selector
            result = {"schema_version": "1.0", "request_id": f"{self.claim.job_id}/evidence-request/{ordinal}",
                      "status": "available" if available else "invalid_request", "evidence": [],
                      "evidence_refs": [self.input["evidence"][0]["id"]] if available else [],
                      "truncated": False, "message_fa": None}
            if ordinal <= len(self.tool_results):
                self.assertEqual(self.tool_results[ordinal - 1], result)
            else:
                self.assertEqual(ordinal, len(self.tool_results) + 1)
                self.tool_results.append(result)
            return httpx.Response(200, json={"status": "settled", "result_json": json.dumps(result, ensure_ascii=False)})
        if path == "seal-input":
            return httpx.Response(200, json={"input_json": json.dumps(self.envelope(len(self.tool_results)), ensure_ascii=False),
                                             "context_hash": "b" * 64})
        def generation_call(acceptance):
            revision = int(acceptance["candidateRef"].rsplit("/", 1)[-1])
            step = "report-v1/generation/1" if revision == 1 else "report-v1/correction/1"
            call = self.calls[step]
            self.assertEqual(acceptance["generationCall"], call["id"])
            self.assertEqual(hashlib.sha256(acceptance["generationRequest"].encode()).hexdigest(), call["hash"])
            return revision

        if path == "prepare-review":
            revision = generation_call(body)
            status = self.gate_status if revision == 1 else self.corrected_gate_status
            if revision == 1 and self.repair_mode == "structural":
                status = "needs-correction"
            projection = dict(self.review_input, candidate_ref=body["candidateRef"])
            return httpx.Response(200, json={"status": status, "issues": [],
                "review_input": json.dumps(projection, ensure_ascii=False) if status == "review-required" else None})
        acceptance = body["acceptance"]
        revision = generation_call(acceptance)
        if "reviewCall" in acceptance:
            review_call = self.calls[f"semantic-review-v1/candidate/{revision}"]
            self.assertEqual(acceptance["reviewCall"], review_call["id"])
            self.assertEqual(hashlib.sha256(acceptance["reviewRequest"].encode()).hexdigest(), review_call["hash"])
        if path == "prepare-correction":
            self.assertEqual(revision, 1)
            if self.repair_mode is None:
                return httpx.Response(409)
            self.assertEqual("reviewCall" in acceptance, self.repair_mode == "semantic")
            return httpx.Response(200, json={"receipt_ref": self.claim.job_id + "/validation/correction/1",
                "revision": 3 if self.repair_mode == "semantic" else 2,
                "predecessor_ref": acceptance["candidateRef"], "prompt": self.repair_prompt})
        self.assertEqual(path, "accept")
        status = 409 if revision == 1 and self.repair_mode == "semantic" else self.accept_status
        self.accepted = status == 200
        return httpx.Response(status, json={"block_ref": "block", "validation_receipt_ref": "receipt"})

    async def execute(self):
        await self.graph.execute(self.claim, self.repository.load_checkpoint.return_value,
                                 list(self.candidates.values()), self.repository)

    async def test_real_graph_accepts_and_recovers_without_repeating_provider_calls(self):
        self.assertTrue(await self.graph.authorize(self.claim))
        await self.execute()
        self.assertTrue(self.accepted)
        self.assertEqual(self.backend_requests, ["input", "input", "selection-context", "apply-selection",
                                                 "seal-input", "prepare-review", "accept"])
        self.assertEqual(len(self.provider_requests), 3)
        self.assertEqual(list(self.checkpoints), [1, 2, 3])
        self.assertEqual(self.checkpoints[3].state["phase"], "reviewed")
        self.repository.fail.assert_not_awaited()

        # Simulate lease recovery before acceptance, keeping already durable calls
        # and artifacts. The provider must not receive generation or review again.
        self.claim = self.claim.model_copy(update={"attempt_number": 2, "lease_token": uuid4()})
        self.repository.load_checkpoint.return_value = self.checkpoints[3]
        self.accepted = False
        await self.execute()
        self.assertTrue(self.accepted)
        self.assertEqual(len(self.provider_requests), 3)
        self.assertEqual(self.repository.settle_model_call.await_count, 3)
        self.repository.fail.assert_not_awaited()

    async def test_missing_authorization_never_reaches_model_or_recovery(self):
        self.input_status = 404
        policy = LifecyclePolicy(day_seconds=300, lease_seconds=30, heartbeat_seconds=10,
                                 poll_seconds=2, retry_seconds=2, maximum_attempts=2)
        runner = JobRunner(self.repository, {"AnalyzeSignal": self.graph.workload()}, policy)
        await runner._run_claim(self.claim, asyncio.Event())
        self.assertEqual(self.provider_requests, [])
        self.repository.load_candidates.assert_not_awaited()
        self.repository.fail.assert_awaited_once_with(self.claim, "authorization-denied", False)

    async def test_deterministic_gate_blocks_review_and_acceptance(self):
        for status, failure in [("rejected", "validation-rejected"),
                                ("needs-correction", "validation-rejected")]:
            with self.subTest(status=status):
                self.gate_status = status
                self.repository.fail.reset_mock()
                await self.execute()
                self.repository.fail.assert_awaited_once_with(self.claim, failure, False)
        self.assertEqual(len(self.provider_requests), 2)
        self.assertNotIn("accept", self.backend_requests)
        self.assertNotIn(3, self.checkpoints)

    async def test_not_required_skips_semantic_provider_call(self):
        self.gate_status = "review-not-required"
        await self.execute()
        self.assertTrue(self.accepted)
        self.assertEqual(len(self.provider_requests), 2)
        self.assertNotIn(3, self.checkpoints)

    async def test_backend_rejection_does_not_accept_review(self):
        self.accept_status = 409
        await self.execute()
        self.assertFalse(self.accepted)
        self.repository.fail.assert_awaited_once_with(self.claim, "validation-rejected", False)

    async def test_backend_unavailable_retries_only_through_durable_runner(self):
        self.input_status = 503
        policy = LifecyclePolicy(day_seconds=300, lease_seconds=30, heartbeat_seconds=10,
                                 poll_seconds=2, retry_seconds=2, maximum_attempts=2)
        runner = JobRunner(self.repository, {"AnalyzeSignal": self.graph.workload()}, policy)
        await runner._run_claim(self.claim, asyncio.Event())
        self.assertEqual(self.provider_requests, [])
        self.repository.fail.assert_awaited_once_with(self.claim, "backend-unavailable", True)

    async def test_structural_correction_persists_failed_object_and_revalidates(self):
        self.repair_mode = "structural"
        await self.execute()
        self.assertTrue(self.accepted)
        self.assertEqual(len(self.provider_requests), 4)
        self.assertEqual(self.candidates[1].payload_json, "{}")
        self.assertEqual(self.candidates[2].candidate_kind, "correction")
        self.assertEqual(self.candidates[2].predecessor_ref, self.candidates[1].candidate_ref)
        self.assertEqual(self.candidates[3].candidate_kind, "review")
        self.assertEqual(self.checkpoints[3].state["phase"], "corrected")
        self.assertEqual(self.backend_requests.count("prepare-correction"), 1)
        self.repository.fail.assert_not_awaited()

    async def test_semantic_correction_recovery_reuses_all_four_calls(self):
        self.repair_mode = "semantic"
        await self.execute()
        self.assertTrue(self.accepted)
        self.assertEqual(len(self.provider_requests), 5)
        self.assertEqual([self.candidates[i].candidate_kind for i in range(1, 5)],
                         ["generation", "review", "correction", "review"])
        self.assertEqual(self.candidates[3].predecessor_ref, self.candidates[1].candidate_ref)
        self.assertEqual(self.checkpoints[4].state["correction_receipt_ref"],
                         self.claim.job_id + "/validation/correction/1")
        self.claim = self.claim.model_copy(update={"attempt_number": 2, "lease_token": uuid4()})
        self.repository.load_checkpoint.return_value = self.checkpoints[5]
        self.accepted = False
        await self.execute()
        self.assertTrue(self.accepted)
        self.assertEqual(len(self.provider_requests), 5)
        self.assertEqual(self.repository.settle_model_call.await_count, 5)
        self.repository.fail.assert_not_awaited()

    async def test_second_correction_is_never_requested(self):
        self.repair_mode = "structural"
        self.corrected_gate_status = "needs-correction"
        await self.execute()
        self.assertFalse(self.accepted)
        self.assertEqual(self.backend_requests.count("prepare-correction"), 1)
        self.assertEqual(len(self.provider_requests), 3)
        self.assertNotIn("accept", self.backend_requests)
        self.repository.fail.assert_awaited_once_with(self.claim, "correction-exhausted", False)

    async def test_supplementary_loop_counts_invalid_requests_and_recovers(self):
        self.tool_requests = [
            {"operation_id": "metric_history", "parameters": {"kpi_id": "kpi", "entity_id": "scope",
             "period_start": "2026-10-01", "period_end": "2026-10-20"}},
            {},
            {"operation_id": "related_metrics", "parameters": {"kpi_ids": ["kpi"], "entity_id": "scope",
             "period_start": "2026-10-01", "period_end": "2026-10-20"}},
        ]
        await self.execute()
        self.assertTrue(self.accepted)
        self.assertEqual(len(self.provider_requests), 5)
        self.assertEqual([item["status"] for item in self.tool_results],
                         ["available", "invalid_request", "available"])
        self.assertEqual([self.checkpoints[i].state["phase"] for i in range(1, 7)],
                         ["evidence-settled", "evidence-settled", "evidence-settled", "input-sealed",
                          "generated", "reviewed"])
        self.assertEqual(self.backend_requests.count("selection-context"), 3)
        self.claim = self.claim.model_copy(update={"attempt_number": 2, "lease_token": uuid4()})
        self.repository.load_checkpoint.return_value = self.checkpoints[6]
        self.accepted = False
        await self.execute()
        self.assertTrue(self.accepted)
        self.assertEqual(len(self.provider_requests), 5)
        self.assertEqual(len(self.tool_results), 3)
        self.repository.fail.assert_not_awaited()
