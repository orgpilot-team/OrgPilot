"""First bounded report generation node; does not accept or publish output."""

from dataclasses import dataclass, field
from datetime import datetime
from typing import Literal
from uuid import UUID

from jsonschema import ValidationError

from jobs.contracts import Claim, NonEmpty, StoredContract
from jobs.repository import JobRepository
from model_gateway import ModelGateway

from .report_contract import contract_directory, parse_report_message, parse_structured_candidate
from .semantic_review import REPORT_PROMPT_VERSION


@dataclass(frozen=True)
class GenerationOutcome:
    status: str
    call_id: UUID | None = None
    candidate_ref: str | None = None
    request_json: str | None = field(default=None, repr=False)


class CorrectionPlan(StoredContract):
    receipt_ref: NonEmpty
    revision: Literal[2, 3]
    predecessor_ref: NonEmpty
    prompt: NonEmpty


class ReportGenerationNode:
    def __init__(self, gateway: ModelGateway, repository: JobRepository) -> None:
        self._gateway = gateway
        self._repository = repository

    async def generate(self, claim: Claim, authorized_input: str, cutoff: datetime) -> GenerationOutcome:
        # Only Backend-approved, persisted input may be passed here by the graph.
        # This node intentionally cannot fetch evidence or authorize an output.
        types = {
            "AnalyzeSignal": ("AnalysisInput", "AnalysisOutput", "analyzer-v1.txt"),
            "WriteManagerReport": ("WriterInput", "WriterOutput", "writer-v1.txt"),
        }.get(claim.job_type)
        if (types is None or claim.trusted_context.contract_version != "1.0"
                or claim.trusted_context.prompt_version != REPORT_PROMPT_VERSION):
            return GenerationOutcome("invalid-generation-context")
        input_type, _, prompt_name = types
        try:
            if claim.job_type == "AnalyzeSignal":
                input_type = self._analysis_input_type(authorized_input)
            else:
                parse_report_message(input_type, authorized_input)
        except (ValueError, ValidationError):
            return GenerationOutcome("invalid-generation-context")

        prompt = (contract_directory() / prompt_name).read_text(encoding="utf-8").rstrip("\n")
        if input_type == "AnalyzerModelInput":
            prompt += "\n\n" + (contract_directory() / "analyzer-evidence-v1.txt").read_text(encoding="utf-8").rstrip("\n")
        return await self._complete(claim, "report-v1/generation/1", prompt, authorized_input,
                                    cutoff, 1, "generation", None)

    async def correct(self, claim: Claim, plan: CorrectionPlan, authorized_input: str,
                      cutoff: datetime) -> GenerationOutcome:
        if (claim.job_type not in {"AnalyzeSignal", "WriteManagerReport"} or claim.trusted_context.contract_version != "1.0"
                or claim.trusted_context.prompt_version != REPORT_PROMPT_VERSION
                or plan.receipt_ref != claim.job_id + "/validation/correction/1"
                or plan.predecessor_ref != claim.job_id + "/candidate/1"):
            return GenerationOutcome("invalid-correction-context")
        try:
            if claim.job_type == "AnalyzeSignal":
                self._analysis_input_type(authorized_input)
            else:
                parse_report_message("WriterInput", authorized_input)
        except (ValueError, ValidationError):
            return GenerationOutcome("invalid-correction-context")
        # Only the Backend's durable permit supplies this prompt. The same
        # logical step key is reused across leases, regardless of trigger.
        return await self._complete(claim, "report-v1/correction/1", plan.prompt, authorized_input,
                                    cutoff, plan.revision, "correction", plan.predecessor_ref)

    @staticmethod
    def _analysis_input_type(payload: str) -> str:
        parsed = parse_structured_candidate(payload)
        input_type = "AnalyzerModelInput" if "analysis_input" in parsed else "AnalysisInput"
        parse_report_message(input_type, payload)
        return input_type

    async def _complete(self, claim: Claim, step: str, prompt: str, authorized_input: str,
                        cutoff: datetime, revision: int, kind: Literal["generation", "correction"],
                        predecessor: str | None) -> GenerationOutcome:
        outcome = await self._gateway.complete(claim, step, prompt, authorized_input, cutoff)
        if outcome.status != "completed" or outcome.content is None or outcome.call_id is None:
            return GenerationOutcome(outcome.status if outcome.status != "completed"
                                     else "invalid-generation-completion", outcome.call_id)
        try:
            # Persist a structured but schema-invalid object for the Backend's
            # structural validation. Never echo malformed or rejected content.
            parse_structured_candidate(outcome.content)
        except ValueError:
            return GenerationOutcome("invalid-generation-completion", outcome.call_id)
        ref = await self._repository.save_candidate(claim, revision, kind, predecessor, outcome.content)
        return GenerationOutcome("generation-persisted", outcome.call_id, ref, outcome.request_json)
