import asyncio
import hashlib
import json
import logging
import os
import time
from dataclasses import dataclass, field
from datetime import UTC, datetime
from decimal import Decimal
from uuid import UUID

import httpx

from jobs.contracts import Claim
from jobs.repository import JobRepository, LeaseLost

logger = logging.getLogger(__name__)


@dataclass(frozen=True)
class ModelConfig:
    endpoint: str
    api_key: str = field(repr=False)
    model: str
    input_bound: int
    output_bound: int
    input_rate: Decimal
    output_rate: Decimal

    @classmethod
    def from_environment(cls) -> "ModelConfig":
        return cls(
            os.environ["LLM_BASE_URL"].rstrip("/") + "/chat/completions",
            os.environ["LLM_API_KEY"],
            os.environ["LLM_MODEL"],
            int(os.environ["LLM_INPUT_TOKEN_LIMIT"]),
            int(os.environ["LLM_OUTPUT_TOKEN_LIMIT"]),
            Decimal(os.environ["LLM_INPUT_USD_PER_MILLION"]),
            Decimal(os.environ["LLM_OUTPUT_USD_PER_MILLION"]),
        )

    def __post_init__(self) -> None:
        url = httpx.URL(self.endpoint)
        if (url.scheme != "https" or not url.host or url.username or url.password
                or url.query or url.fragment or not self.api_key.strip()
                or not self.model.strip() or self.input_bound <= 0 or self.output_bound <= 0
                or any(not rate.is_finite() or not 0 <= rate <= 1000000
                       for rate in (self.input_rate, self.output_rate))):
            raise ValueError("Invalid model configuration")


@dataclass(frozen=True)
class ModelOutcome:
    status: str
    call_id: UUID | None = None
    content: str | None = field(default=None, repr=False)
    request_json: str | None = field(default=None, repr=False)


@dataclass(frozen=True)
class TransportOutcome:
    state: str
    input_tokens: int | None = None
    output_tokens: int | None = None
    content: str | None = field(default=None, repr=False)
    failure: str | None = None
    retryable: bool = False


class ModelGateway:
    """One bounded model path. Does not grant scope, run tools, or accept output."""

    def __init__(self, repository: JobRepository, config: ModelConfig,
                 client: httpx.AsyncClient) -> None:
        self._repository = repository
        self._config = config
        self._client = client

    def request_json(self, system_prompt: str, authorized_context: str) -> str:
        config = self._config
        return json.dumps({
            "model": config.model,
            "temperature": 0,
            "max_tokens": config.output_bound,
            "stream": False,
            "messages": [
                {"role": "system", "content": system_prompt},
                {"role": "user", "content": authorized_context},
            ],
        }, ensure_ascii=False, separators=(",", ":"), allow_nan=False)

    async def complete(self, claim: Claim, step: str, system_prompt: str,
                       authorized_context: str, cutoff: datetime) -> ModelOutcome:
        config = self._config
        cutoff = min(cutoff, claim.deadline_at)
        # Only the calling graph supplies the Backend-authorized prompt and context.
        body = self.request_json(system_prompt, authorized_context).encode("utf-8")
        # A conservative serialized-byte admission guard, not a provider tokenizer.
        # The configured reservation bound must include provider framing/hidden overhead.
        if len(body) + 256 > config.input_bound:
            logger.info("Model input rejected job=%s trace=%s bytes=%s bound=%s",
                        claim.job_id, claim.trace_id, len(body) + 256, config.input_bound)
            return ModelOutcome("input-limit")
        request_hash = hashlib.sha256(body).hexdigest()

        while (cutoff - datetime.now(UTC)).total_seconds() > 0:
            reservation = await self._repository.reserve_model_call(
                claim, step, request_hash, httpx.URL(config.endpoint).host, config.model,
                config.input_bound, config.output_bound, config.input_rate, config.output_rate,
            )
            state = reservation["status"]
            if state == "lease-lost":
                raise LeaseLost()
            if state == "completed":
                return ModelOutcome("completed", UUID(reservation["call_id"]),
                                    reservation["content"], body.decode("utf-8"))
            if state != "reserved":
                return ModelOutcome(state)

            call_id = UUID(reservation["call_id"])
            ordinal = reservation["ordinal"]
            remaining = (cutoff - datetime.now(UTC)).total_seconds()
            if remaining <= 0:
                # Not dispatched. Release the known-unused reservation while the fence is valid.
                await self._settle(claim, call_id, TransportOutcome(
                    "failed", 0, 0, failure="cutoff"), 0)
                return ModelOutcome("cutoff", call_id)

            started = time.monotonic()
            outcome = await self._send(body, min(30.0, remaining))
            latency = min(2147483647, int((time.monotonic() - started) * 1000))
            # Provider bounds are checked in both the ledger and this return path.
            if (outcome.input_tokens is not None
                    and (outcome.input_tokens > config.input_bound
                         or outcome.output_tokens > config.output_bound)):
                outcome = TransportOutcome("failed", outcome.input_tokens, outcome.output_tokens,
                                           failure="usage-bound-exceeded")
            await self._settle(claim, call_id, outcome, latency)

            if outcome.state == "succeeded":
                return ModelOutcome("completed", call_id, outcome.content, body.decode("utf-8"))
            if not outcome.retryable or ordinal >= 3:
                return ModelOutcome(outcome.failure or "model-failed", call_id)
            delay = 2 ** (ordinal - 1)
            if (cutoff - datetime.now(UTC)).total_seconds() <= delay:
                return ModelOutcome("cutoff", call_id)
            await asyncio.sleep(delay)
        return ModelOutcome("cutoff")

    async def _settle(self, claim: Claim, call_id: UUID, outcome: TransportOutcome,
                      latency: int) -> None:
        if not await self._repository.settle_model_call(
            claim, call_id, outcome.state, outcome.input_tokens, outcome.output_tokens,
            latency, outcome.content, outcome.failure, outcome.retryable,
        ):
            raise LeaseLost()
        logger.info("Model receipt %s job=%s trace=%s status=%s input=%s output=%s latency_ms=%s",
                    call_id, claim.job_id, claim.trace_id, outcome.state,
                    outcome.input_tokens, outcome.output_tokens, latency)

    async def _send(self, body: bytes, timeout: float) -> TransportOutcome:
        try:
            async with asyncio.timeout(timeout):
                async with self._client.stream(
                    "POST", self._config.endpoint, content=body,
                    headers={"Authorization": "Bearer " + self._config.api_key,
                             "Content-Type": "application/json"},
                    timeout=timeout, follow_redirects=False,
                ) as response:
                    if response.status_code != 200:
                        # Without authoritative usage, retain the whole reservation.
                        transient = response.status_code in {408, 429, 500, 502, 503, 504}
                        logger.warning("Model provider HTTP status=%s retryable=%s",
                                       response.status_code, transient)
                        return TransportOutcome("unknown", failure="provider-http", retryable=transient)
                    payload = bytearray()
                    async for chunk in response.aiter_bytes():
                        payload.extend(chunk)
                        if len(payload) > 1024 * 1024:
                            return TransportOutcome("unknown", failure="response-limit")
                    return self._parse(bytes(payload))
        except (TimeoutError, httpx.TransportError):
            return TransportOutcome("unknown", failure="transport-unknown", retryable=True)

    @staticmethod
    def _parse(body: bytes) -> TransportOutcome:
        try:
            result = json.loads(body)
            usage = result["usage"]
            input_tokens, output_tokens = usage["prompt_tokens"], usage["completion_tokens"]
            if (type(input_tokens) is not int or type(output_tokens) is not int
                    or not 0 <= input_tokens <= 2147483647 or not 0 <= output_tokens <= 2147483647):
                raise ValueError("Invalid provider usage")
        except (ValueError, KeyError, TypeError):
            return TransportOutcome("unknown", failure="invalid-usage")
        try:
            choice = result["choices"][0]
            content = choice["message"]["content"]
            if choice["finish_reason"] != "stop" or not isinstance(content, str) or not content.strip():
                raise ValueError("Incomplete completion")
        except (ValueError, KeyError, TypeError, IndexError):
            return TransportOutcome("failed", input_tokens, output_tokens, failure="invalid-completion")
        return TransportOutcome("succeeded", input_tokens, output_tokens, content)
