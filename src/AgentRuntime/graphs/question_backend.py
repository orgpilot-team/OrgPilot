"""Lease-fenced question protocol; the Backend establishes actor and evidence scope."""
from typing import Literal

from jobs.contracts import Claim, NonEmpty, QuestionChartIntent, StoredContract
from .report_backend import AnalysisBackend


class QuestionDocumentContext(StoredContract):
    job_id: NonEmpty
    receipt_ref: NonEmpty
    validation_receipt_ref: NonEmpty
    fragments: list[NonEmpty]


class QuestionInput(StoredContract):
    question_id: NonEmpty
    text: NonEmpty
    mode: Literal["registered", "adhoc", "refused", "refused-individual"]
    resource: Literal["metrics", "workflow", "workload", "workload-totals", "sales-target", "decision-effects"]
    scope_id: NonEmpty
    measure: NonEmpty | None
    cutoff: NonEmpty
    document: QuestionDocumentContext | None = None
    chart_intent: QuestionChartIntent | None = None


class AcceptedQuestion(StoredContract):
    result_ref: NonEmpty
    validation_receipt_ref: NonEmpty


class QuestionBackend(AnalysisBackend):
    _path = "/internal/agent-jobs/questions"

    async def question_input(self, claim: Claim) -> QuestionInput | None:
        return await self._post(claim, "/input", {"fence": self._fence(claim)}, QuestionInput)

    async def accept_question(self, claim: Claim, candidate_ref: str) -> AcceptedQuestion | None:
        return await self._post(claim, "/accept",
                                {"fence": self._fence(claim), "candidateRef": candidate_ref},
                                AcceptedQuestion)
