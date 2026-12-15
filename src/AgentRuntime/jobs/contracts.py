from typing import Annotated, Any, Literal
from uuid import UUID

from pydantic import AwareDatetime, BaseModel, ConfigDict, Field, model_validator

NonEmpty = Annotated[str, Field(min_length=1)]
Positive = Annotated[int, Field(gt=0)]


class StoredContract(BaseModel):
    model_config = ConfigDict(extra="forbid", strict=True, frozen=True, hide_input_in_errors=True)


class LifecyclePolicy(StoredContract):
    day_seconds: Positive
    lease_seconds: Positive
    heartbeat_seconds: Positive
    poll_seconds: Positive
    retry_seconds: Positive
    maximum_attempts: Positive

    @model_validator(mode="after")
    def check_heartbeat(self) -> "LifecyclePolicy":
        if self.heartbeat_seconds >= self.lease_seconds:
            raise ValueError("Heartbeat must precede lease expiry")
        return self


class QuestionChartIntent(StoredContract):
    type: Annotated[str, Field(min_length=1, max_length=50)]
    measure_ref: Annotated[str, Field(min_length=1, max_length=100)]
    from_: str | None = Field(default=None, alias="from")
    through: str | None = None
    grouping: Annotated[str, Field(min_length=1, max_length=100)] | None = None
    include_comparison: bool = False
    include_target: bool = False


class QuestionChartPolicy(StoredContract):
    version: Annotated[str, Field(min_length=1, max_length=100)]
    max_charts: Positive
    max_series: Positive
    max_points_per_series: Positive
    max_points_per_chart: Positive
    max_categories: Positive
    max_label_length: Positive
    max_chart_response_bytes: Positive
    max_lineage_references: Positive
    report_trend_days: Annotated[int, Field(ge=1, le=365)]


class QuestionDateBounds(StoredContract):
    from_: NonEmpty = Field(alias="from")
    through: NonEmpty


class TrustedContext(StoredContract):
    actor_id: NonEmpty
    resource: NonEmpty
    purpose: NonEmpty
    scope_id: NonEmpty
    scope_fingerprint: NonEmpty
    snapshot_id: NonEmpty | None
    organization_version: NonEmpty
    policy_version: NonEmpty
    configuration_version: NonEmpty
    contract_version: NonEmpty
    prompt_version: NonEmpty
    evidence_refs: list[NonEmpty]
    subject_ref: NonEmpty | None = None
    conversation_ref: NonEmpty | None = None
    question_text: NonEmpty | None = None
    question_mode: NonEmpty | None = None
    question_measure: NonEmpty | None = None
    question_run_id: NonEmpty | None = None
    question_chart_intent: QuestionChartIntent | None = None
    question_chart_policy: QuestionChartPolicy | None = None
    question_authority_organization_version: NonEmpty | None = None
    question_calendar_date: NonEmpty | None = None
    question_reference_date: NonEmpty | None = None
    question_unavailable_period: QuestionDateBounds | None = None
    question_report_version_ref: Annotated[str, Field(min_length=16, max_length=420)] | None = None
    question_report_selected_text: Annotated[str, Field(min_length=1, max_length=1200)] | None = None

    @model_validator(mode="after")
    def chart_context_is_paired(self) -> "TrustedContext":
        if self.question_report_version_ref is not None:
            if (not self.question_report_version_ref.startswith("report-version/")
                    or self.question_run_id is not None or self.resource != "metrics"
                    or self.question_mode != "adhoc" or self.question_measure is not None
                    or self.question_chart_intent is not None):
                raise ValueError("Invalid published report question context")
        elif self.question_report_selected_text is not None:
            raise ValueError("Selected text requires a published report")
        if self.question_chart_intent is not None and self.question_chart_policy is None:
            raise ValueError("Chart intent requires a pinned effective policy")
        if (self.question_chart_intent is None and self.question_chart_policy is not None
                and (self.question_mode != "adhoc" or self.resource != "metrics"
                     or self.question_run_id is not None)):
            raise ValueError("A policy-only context is restricted to interactive metric questions")
        if (self.question_authority_organization_version is not None
                and (self.question_run_id is not None or self.resource != "metrics"
                     or self.question_mode not in ("registered", "adhoc"))):
            raise ValueError("Historical authority is restricted to interactive metric questions")
        if (self.question_calendar_date is not None and
                (self.question_run_id is not None or self.resource != "metrics"
                 or self.question_mode != "registered" or self.question_measure is not None
                 or self.evidence_refs or self.question_chart_intent is not None)):
            raise ValueError("Calendar week comparisons require a registered product metrics question")
        if (self.question_reference_date is not None and
                (self.question_run_id is not None or self.resource != "metrics"
                 or self.question_mode != "adhoc" or self.prompt_version != "interactive-question-v2"
                 or self.evidence_refs)):
            raise ValueError("A product reference date requires an interactive ad-hoc metrics question")
        if (self.question_unavailable_period is not None and
                (self.question_run_id is not None or self.resource != "metrics"
                 or self.question_mode != "registered" or self.question_measure is not None
                 or self.question_calendar_date is not None or self.evidence_refs or self.question_chart_intent is not None)):
            raise ValueError("An unavailable interval requires a registered product metrics question")
        return self


class Claim(StoredContract):
    job_id: NonEmpty
    job_type: NonEmpty
    run_id: NonEmpty | None
    input_context_ref: NonEmpty
    trusted_context: TrustedContext
    deadline_at: AwareDatetime
    lease_until: AwareDatetime
    attempt_number: Positive
    lease_token: UUID = Field(repr=False)
    trace_id: NonEmpty

    @model_validator(mode="after")
    def check_lease(self) -> "Claim":
        if self.lease_until > self.deadline_at:
            raise ValueError("Lease exceeds deadline")
        return self

    @property
    def fence(self) -> tuple[str, int, UUID]:
        return self.job_id, self.attempt_number, self.lease_token


class Checkpoint(StoredContract):
    checkpoint_id: NonEmpty
    attempt_number: Positive
    sequence: Positive
    graph_version: NonEmpty
    schema_version: NonEmpty
    input_context_ref: NonEmpty
    state: dict[str, Any]


class Candidate(StoredContract):
    candidate_ref: NonEmpty
    attempt_number: Positive
    candidate_kind: Literal["generation", "review", "correction"]
    revision: Positive
    predecessor_ref: NonEmpty | None
    input_context_ref: NonEmpty
    # Preserve the PostgreSQL JSON text; decoding as float can round approved decimals.
    payload_json: NonEmpty
    payload_hash: Annotated[str, Field(pattern=r"^[a-f0-9]{64}$")]
