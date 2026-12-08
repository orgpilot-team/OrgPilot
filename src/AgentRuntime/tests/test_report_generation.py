import hashlib
import json
import unittest
from decimal import Decimal
from unittest.mock import AsyncMock
from uuid import uuid4

import httpx

from graphs.report_contract import contract_directory
from graphs.report_generation import ReportGenerationNode
from jobs.repository import JobRepository
from model_gateway import ModelConfig, ModelGateway
from test_job_runner import claim_fixture


class GenerationTests(unittest.IsolatedAsyncioTestCase):
    async def test_generation_and_recovery(self):
        for job_type, input_type, output_type, prompt in [
            ("AnalyzeSignal", "AnalysisInput", "AnalysisOutput", "analyzer-v1.txt"),
            ("AnalyzeSignal", "AnalyzerModelInput", "AnalysisOutput", "analyzer-v1.txt"),
            ("WriteManagerReport", "WriterInput", "WriterOutput", "writer-v1.txt"),
        ]:
            with self.subTest(job_type=job_type):
                fixtures = json.loads((contract_directory() / "agent-report-v1.fixtures.json").read_text())
                def fixture(message_type):
                    return json.dumps(next(i["payload"] for i in fixtures
                                           if i["message_type"] == message_type and i["valid"]),
                                      ensure_ascii=False)
                source = claim_fixture()
                claim = source.model_copy(update={"job_type": job_type, "trusted_context":
                    source.trusted_context.model_copy(update={"contract_version": "1.0",
                                                             "prompt_version": "report-v1"})})
                repository = AsyncMock(spec=JobRepository)
                call = uuid4()
                candidate = f"{claim.job_id}/candidate/1"
                repository.reserve_model_call.return_value = {"status": "reserved", "call_id": str(call), "ordinal": 1}
                repository.settle_model_call.return_value = True
                repository.save_candidate.return_value = candidate
                def respond(request):
                    body = json.loads(request.content)
                    self.assertNotIn("tools", body)
                    expected_prompt = (contract_directory() / prompt).read_text().rstrip("\n")
                    if input_type == "AnalyzerModelInput":
                        expected_prompt += "\n\n" + (contract_directory() / "analyzer-evidence-v1.txt").read_text().rstrip("\n")
                    self.assertEqual(body["messages"][0]["content"], expected_prompt)
                    self.assertEqual(body["messages"][1]["content"], fixture(input_type))
                    return httpx.Response(200, json={"usage": {"prompt_tokens": 25, "completion_tokens": 10},
                        "choices": [{"finish_reason": "stop", "message": {"content": fixture(output_type)}}]})
                config = ModelConfig("https://provider.invalid/v1/chat/completions", "key", "model",
                                     16384, 512, Decimal("1"), Decimal("2"))
                async with httpx.AsyncClient(transport=httpx.MockTransport(respond), trust_env=False) as client:
                    node = ReportGenerationNode(ModelGateway(repository, config, client), repository)
                    result = await node.generate(claim, fixture(input_type), claim.deadline_at)
                    self.assertEqual(result.status, "generation-persisted")
                    self.assertEqual(result.candidate_ref, candidate)
                    self.assertEqual(result.call_id, call)
                    self.assertEqual(hashlib.sha256(result.request_json.encode()).hexdigest(),
                                     repository.reserve_model_call.await_args.args[2])
                    repository.save_candidate.assert_awaited_once_with(claim, 1, "generation", None, fixture(output_type))
                    repository.reserve_model_call.return_value = {"status": "completed", "call_id": str(call),
                                                                 "content": fixture(output_type)}
                    replayed = await node.generate(claim, fixture(input_type), claim.deadline_at)
                    self.assertEqual(replayed, result)
                    repository.settle_model_call.assert_awaited_once()
                    repository.reserve_model_call.return_value = {"status": "budget-exhausted"}
                    denied = await node.generate(claim, fixture(input_type), claim.deadline_at)
                    self.assertEqual(denied.status, "budget-exhausted")
                    self.assertEqual(repository.save_candidate.await_count, 2)
                    invalid = await node.generate(claim, "{}", claim.deadline_at)
                    self.assertEqual(invalid.status, "invalid-generation-context")
                    repository.fail.assert_not_awaited()
