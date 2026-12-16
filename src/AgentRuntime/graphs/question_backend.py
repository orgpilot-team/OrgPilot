"""Lease-fenced question protocol; the Backend establishes actor and evidence scope."""
from typing import Annotated, Literal

from pydantic import Field

from jobs.contracts import Claim, NonEmpty, QuestionChartIntent, StoredContract
from .report_backend import AnalysisBackend


class QuestionDocumentContext(StoredContract):
    job_id: NonEmpty
    receipt_ref: NonEmpty
    validation_receipt_ref: NonEmpty
    fragments: list[NonEmpty]


class QuestionMetricOption(StoredContract):
    measure: Annotated[str, Field(min_length=1, max_length=64)]
    label: Annotated[str, Field(min_length=1, max_length=200)]
    unit: Annotated[str, Field(min_length=1, max_length=50)]
    definition_id: Annotated[str, Field(min_length=1, max_length=200)] | None = None
    window: Literal["day", "rolling7", "rolling30", "month-to-date", "history"] | None = None
    favorable_direction: Literal["higher", "lower"] | None = None
    has_target: bool | None = None


class QuestionMetricDimension(StoredContract):
    measure: Annotated[str, Field(min_length=1, max_length=64)]
    dimension_type: Annotated[str, Field(min_length=1, max_length=64)]


class QuestionDimensionCatalog(StoredContract):
    items: Annotated[list[QuestionMetricDimension], Field(max_length=20)]
    truncated: bool


class QuestionMetricCatalog(StoredContract):
    items: Annotated[list[QuestionMetricOption], Field(max_length=20)]
    truncated: bool
    dimensions: QuestionDimensionCatalog | None = None


class QuestionReportContext(StoredContract):
    version_ref: Annotated[str, Field(min_length=16, max_length=420)]
    data_through: NonEmpty
    summary: Annotated[str, Field(max_length=6000)]
    findings: Annotated[list[Annotated[str, Field(max_length=1800)]], Field(max_length=5)]
    selected_text: Annotated[str, Field(min_length=1, max_length=1200)] | None = None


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
    registered_metrics: QuestionMetricCatalog | None = None
    reference_date: NonEmpty | None = None
    report: QuestionReportContext | None = None
    weekly_review: bool = False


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
