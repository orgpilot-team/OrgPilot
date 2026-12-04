"""First bounded report generation node; does not accept or publish output."""

from dataclasses import dataclass, field
from datetime import datetime
from uuid import UUID

from jsonschema import ValidationError

from jobs.contracts import Claim
from jobs.repository import JobRepository
from model_gateway import ModelGateway

from .report_contract import contract_directory, parse_report_message
from .semantic_review import REPORT_PROMPT_VERSION


@dataclass(frozen=True)
class GenerationOutcome:
    status: str
    call_id: UUID | None = None
    candidate_ref: str | None = None
    request_json: str | None = field(default=None, repr=False)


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
        input_type, output_type, prompt_name = types
        try:
            parse_report_message(input_type, authorized_input)
        except (ValueError, ValidationError):
            return GenerationOutcome("invalid-generation-context")

        prompt = (contract_directory() / prompt_name).read_text(encoding="utf-8").rstrip("\n")
        outcome = await self._gateway.complete(claim, "report-v1/generation/1", prompt,
                                               authorized_input, cutoff)
        if outcome.status != "completed" or outcome.content is None or outcome.call_id is None:
            return GenerationOutcome(outcome.status if outcome.status != "completed"
                                     else "invalid-generation-completion", outcome.call_id)
        try:
            parse_report_message(output_type, outcome.content)
        except (ValueError, ValidationError):
            return GenerationOutcome("invalid-generation-completion", outcome.call_id)

        ref = await self._repository.save_candidate(claim, 1, "generation", None, outcome.content)
        return GenerationOutcome("generation-persisted", outcome.call_id, ref, outcome.request_json)
