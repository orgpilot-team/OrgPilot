import json
import unittest
from datetime import UTC, datetime, timedelta
from decimal import Decimal
from unittest.mock import AsyncMock
from uuid import uuid4

import httpx

from jobs.repository import JobRepository
from model_gateway import ModelConfig, ModelGateway
from test_job_runner import claim_fixture


class ModelGatewayTests(unittest.IsolatedAsyncioTestCase):
    def setUp(self) -> None:
        self.claim = claim_fixture()
        self.id = uuid4()
        self.config = ModelConfig("https://provider.invalid/v1/chat/completions", "fixture-key",
                                  "fixture-model", 4096, 100, Decimal("1"), Decimal("2"))
        self.repository = AsyncMock(spec=JobRepository)
        self.repository.reserve_model_call.return_value = {
            "status": "reserved", "call_id": str(self.id), "ordinal": 1,
        }
        self.repository.settle_model_call.return_value = True

    async def test_reserve_then_settle_usage(self) -> None:
        def respond(request: httpx.Request) -> httpx.Response:
            self.repository.reserve_model_call.assert_awaited_once()
            self.assertEqual(request.headers["Authorization"], "Bearer fixture-key")
            self.assertEqual(json.loads(request.content)["temperature"], 0)
            return httpx.Response(200, json={
                "usage": {"prompt_tokens": 25, "completion_tokens": 10},
                "choices": [{"finish_reason": "stop", "message": {"content": '{"ok":true}'}}],
            })

        async with httpx.AsyncClient(transport=httpx.MockTransport(respond), trust_env=False) as client:
            outcome = await ModelGateway(self.repository, self.config, client).complete(
                self.claim, "step", "policy", "authorized input", self.claim.deadline_at)
        self.assertEqual(outcome.content, '{"ok":true}')
        self.assertEqual(outcome.call_id, self.id)
        args = self.repository.settle_model_call.await_args.args
        self.assertEqual(args[2:5], ("succeeded", 25, 10))

    async def test_budget_denial_and_recovered_completion_do_not_dispatch(self) -> None:
        def forbidden(request: httpx.Request) -> httpx.Response:
            self.fail("Unexpected provider dispatch")
        async with httpx.AsyncClient(transport=httpx.MockTransport(forbidden), trust_env=False) as client:
            gateway = ModelGateway(self.repository, self.config, client)
            self.repository.reserve_model_call.return_value = {"status": "budget-exhausted"}
            outcome = await gateway.complete(self.claim, "step", "policy", "input", self.claim.deadline_at)
            self.assertEqual(outcome.status, "budget-exhausted")
            self.repository.reserve_model_call.return_value = {
                "status": "completed", "call_id": str(self.id), "content": "persisted"}
            outcome = await gateway.complete(self.claim, "step", "policy", "input", self.claim.deadline_at)
            self.assertEqual(outcome.content, "persisted")
            self.repository.settle_model_call.assert_not_awaited()

    async def test_usage_missing_is_not_success(self) -> None:
        async with httpx.AsyncClient(transport=httpx.MockTransport(
                lambda _: httpx.Response(200, json={"choices": []})), trust_env=False) as client:
            outcome = await ModelGateway(self.repository, self.config, client).complete(
                self.claim, "step", "policy", "input", self.claim.deadline_at)
        self.assertEqual(outcome.status, "invalid-usage")
        self.assertEqual(self.repository.settle_model_call.await_args.args[2:5],
                         ("unknown", None, None))

    async def test_output_over_bound_is_rejected(self) -> None:
        async with httpx.AsyncClient(transport=httpx.MockTransport(
                lambda _: httpx.Response(200, json={
                    "usage": {"prompt_tokens": 10, "completion_tokens": 101},
                    "choices": [{"finish_reason": "stop", "message": {"content": "unaccepted"}}],
                })), trust_env=False) as client:
            outcome = await ModelGateway(self.repository, self.config, client).complete(
                self.claim, "step", "policy", "input", self.claim.deadline_at)
        self.assertEqual(outcome.status, "usage-bound-exceeded")
        self.assertIsNone(outcome.content)

    async def test_expired_cutoff_never_reserves(self) -> None:
        async with httpx.AsyncClient(trust_env=False) as client:
            outcome = await ModelGateway(self.repository, self.config, client).complete(
                self.claim, "step", "policy", "input", datetime.now(UTC) - timedelta(seconds=1))
        self.assertEqual(outcome.status, "cutoff")
        self.repository.reserve_model_call.assert_not_awaited()
