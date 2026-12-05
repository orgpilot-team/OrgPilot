"""Lease-fenced internal report protocol. No actor, scope or verdict is supplied by Runtime."""

import asyncio
from datetime import UTC, datetime
from typing import Annotated, Literal, TypeVar
from uuid import UUID

import httpx
from pydantic import Field, model_validator

from jobs.contracts import Claim, NonEmpty, StoredContract
from jobs.job_runner import BackendUnavailable
from .report_generation import CorrectionPlan, GenerationOutcome
from .semantic_review import ReviewOutcome


class AnalysisInputReply(StoredContract):
    input_json: NonEmpty
    context_hash: Annotated[str, Field(pattern=r"^[a-f0-9]{64}$")]


class SelectionInputReply(StoredContract):
    model_input_json: NonEmpty
    maximum_requests: Annotated[int, Field(gt=0)]


class SelectionOutcomeReply(StoredContract):
    status: Literal["settled", "finished"]
    result_json: NonEmpty | None

    @model_validator(mode="after")
    def consistent(self) -> "SelectionOutcomeReply":
        if (self.status == "settled") != (self.result_json is not None):
            raise ValueError("Inconsistent selection outcome")
        return self


class RuleIssue(StoredContract):
    rule_id: NonEmpty
    field_path: NonEmpty
    code: NonEmpty
    hard_rejection: bool


class ReviewGate(StoredContract):
    status: Literal["review-required", "review-not-required", "needs-correction", "rejected"]
    review_input: NonEmpty | None
    issues: list[RuleIssue]

    @model_validator(mode="after")
    def consistent(self) -> "ReviewGate":
        if (self.status == "review-required") != (self.review_input is not None):
            raise ValueError("Inconsistent review projection")
        if self.status.startswith("review-") and self.issues:
            raise ValueError("Successful deterministic gate cannot carry issues")
        if self.status == "needs-correction" and any(i.hard_rejection for i in self.issues):
            raise ValueError("Hard rejection cannot be corrected")
        return self


class AcceptedReply(StoredContract):
    block_ref: NonEmpty
    validation_receipt_ref: NonEmpty


Reply = TypeVar("Reply", bound=StoredContract)


class AnalysisBackend:
    _path = "/internal/agent-jobs/report-analysis"

    def __init__(self, client: httpx.AsyncClient) -> None:
        self._client = client

    @staticmethod
    def _fence(claim: Claim) -> dict:
        return {"jobId": claim.job_id, "attemptNumber": claim.attempt_number,
                "leaseToken": str(claim.lease_token)}

    @staticmethod
    def _generation(report_id: str, generation: GenerationOutcome) -> dict:
        if not generation.candidate_ref or generation.call_id is None or generation.request_json is None:
            raise ValueError("Missing persisted generation")
        return {"reportId": report_id, "candidateRef": generation.candidate_ref,
                "generationCall": str(generation.call_id), "generationRequest": generation.request_json}

    async def input(self, claim: Claim, report_id: str) -> AnalysisInputReply | None:
        return await self._post(claim, "/input",
                                {"fence": self._fence(claim), "reportId": report_id}, AnalysisInputReply)

    async def selection_context(self, claim: Claim, report_id: str, ordinal: int) -> SelectionInputReply | None:
        return await self._post(claim, "/selection-context",
                                {"fence": self._fence(claim), "reportId": report_id, "ordinal": ordinal},
                                SelectionInputReply)

    async def apply_selection(self, claim: Claim, report_id: str, ordinal: int, call_id: UUID,
                              request_json: str) -> SelectionOutcomeReply | None:
        # Do not accept or transmit a selector separately from its exact model receipt.
        return await self._post(claim, "/apply-selection",
                                {"fence": self._fence(claim), "reportId": report_id, "ordinal": ordinal,
                                 "callId": str(call_id), "requestJson": request_json},
                                SelectionOutcomeReply)

    async def seal_input(self, claim: Claim, report_id: str) -> AnalysisInputReply | None:
        return await self._post(claim, "/seal-input",
                                {"fence": self._fence(claim), "reportId": report_id}, AnalysisInputReply)

    async def prepare_review(self, claim: Claim, report_id: str,
                             generation: GenerationOutcome) -> ReviewGate | None:
        return await self._post(claim, "/prepare-review",
                                {"fence": self._fence(claim), **self._generation(report_id, generation)},
                                ReviewGate)

    def _acceptance(self, claim: Claim, report_id: str, generation: GenerationOutcome,
                    review: ReviewOutcome | None) -> dict:
        acceptance = self._generation(report_id, generation)
        if review is not None:
            if not review.review_candidate_ref or review.call_id is None or review.request_json is None:
                raise ValueError("Missing persisted review")
            acceptance.update(reviewRef=review.review_candidate_ref, reviewCall=str(review.call_id),
                              reviewRequest=review.request_json)
        return {"fence": self._fence(claim), "acceptance": acceptance}

    async def accept(self, claim: Claim, report_id: str, generation: GenerationOutcome,
                     review: ReviewOutcome | None) -> AcceptedReply | None:
        return await self._post(claim, "/accept", self._acceptance(claim, report_id, generation, review),
                                AcceptedReply)

    async def prepare_correction(self, claim: Claim, report_id: str, generation: GenerationOutcome,
                                 review: ReviewOutcome | None) -> CorrectionPlan | None:
        return await self._post(claim, "/prepare-correction",
                                self._acceptance(claim, report_id, generation, review), CorrectionPlan)

    async def _post(self, claim: Claim, path: str, payload: dict, reply: type[Reply]) -> Reply | None:
        remaining = (claim.deadline_at - datetime.now(UTC)).total_seconds()
        if remaining <= 0:
            return None
        try:
            async with asyncio.timeout(min(10.0, remaining)):
                async with self._client.stream("POST", self._path + path, json=payload,
                                               follow_redirects=False) as response:
                    if response.status_code in {404, 409}:
                        return None
                    if response.status_code in {408, 429} or response.status_code >= 500:
                        raise BackendUnavailable()
                    if response.status_code != 200:
                        raise ValueError("Unexpected internal Backend response")
                    body = bytearray()
                    async for chunk in response.aiter_bytes():
                        body.extend(chunk)
                        if len(body) > 1024 * 1024:
                            raise ValueError("Internal Backend response limit")
                    return reply.model_validate_json(bytes(body))
        except (TimeoutError, httpx.TransportError) as error:
            raise BackendUnavailable() from error


class WriterBackend(AnalysisBackend):
    _path = "/internal/agent-jobs/report-writer"
