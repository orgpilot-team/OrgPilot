"""Writer workload using the existing scoped generation and review nodes."""

from datetime import timedelta
from typing import TypedDict

from langgraph.graph import END, START, StateGraph

from jobs.contracts import Candidate, Checkpoint, Claim
from jobs.job_runner import Workload
from jobs.repository import JobRepository

from .report_backend import WriterBackend
from .report_contract import parse_report_message
from .report_generation import GenerationOutcome, ReportGenerationNode
from .semantic_review import REPORT_PROMPT_VERSION, ReviewOutcome, SemanticReviewNode

GRAPH_VERSION = "report-writer-v1"
SCHEMA_VERSION = "1.0"


class WriterState(TypedDict, total=False):
    claim: Claim
    report_id: str
    status: str
    generation: GenerationOutcome
    review: ReviewOutcome
    revision: int


class ReportWriterGraph:
    def __init__(self, backend: WriterBackend, repository: JobRepository,
                 generation: ReportGenerationNode, reviewer: SemanticReviewNode,
                 finalization_reserve_seconds: int) -> None:
        if finalization_reserve_seconds <= 0:
            raise ValueError("A positive finalization reserve is required")
        self._backend = backend
        self._repository = repository
        self._generation = generation
        self._reviewer = reviewer
        self._reserve = timedelta(seconds=finalization_reserve_seconds)
        graph = StateGraph(WriterState)
        graph.add_node("generate", self._generate)
        graph.add_node("review", self._review)
        graph.add_node("accept", self._accept)
        graph.add_node("repair", self._repair)
        graph.add_edge(START, "generate")
        graph.add_conditional_edges("generate", lambda state: state["status"],
                                    {"generation-persisted": "review", "generation-failed": END,
                                     "model-not-needed": END})
        graph.add_conditional_edges("review", lambda state: state["status"],
                                    {"review-persisted": "accept", "review-failed": END,
                                     "correction-required": "repair"})
        graph.add_conditional_edges("accept", lambda state: state["status"],
                                    {"accepted": END, "validation-rejected": END, "correction-required": "repair"})
        graph.add_conditional_edges("repair", lambda state: state["status"],
                                    {"generation-persisted": "review", "correction-failed": END})
        self._graph = graph.compile()

    def workload(self) -> Workload:
        return Workload(GRAPH_VERSION, SCHEMA_VERSION, self.authorize, self.execute)

    @staticmethod
    def _report_id(claim: Claim) -> str | None:
        context = claim.trusted_context
        if (claim.job_type != "WriteManagerReport" or claim.run_id is None
                or context.contract_version != SCHEMA_VERSION or context.prompt_version != REPORT_PROMPT_VERSION
                or len(context.evidence_refs) != 1 or context.evidence_refs[0] != context.subject_ref):
            return None
        return context.subject_ref

    async def authorize(self, claim: Claim) -> bool:
        report_id = self._report_id(claim)
        return report_id is not None and await self._backend.input(claim, report_id) is not None

    async def execute(self, claim: Claim, checkpoint: Checkpoint | None,
                      candidates: list[Candidate], repository: JobRepository) -> None:
        if repository is not self._repository:
            raise ValueError("Writer and runner must use the same artifact repository")
        report_id = self._report_id(claim)
        if report_id is None:
            await repository.fail(claim, "authorization-denied", False)
            return

        # Stable model step keys recover completed calls. Checkpoints remain
        # pointers and cannot bypass authorization or either Backend gate.
        result = await self._graph.ainvoke({"claim": claim, "report_id": report_id})
        if result["status"] != "accepted":
            await repository.fail(claim, result["status"], False)

    async def _generate(self, state: WriterState) -> dict:
        claim = state["claim"]
        authorized = await self._backend.input(claim, state["report_id"])
        if authorized is None:
            return {"status": "generation-failed"}
        context = parse_report_message("WriterInput", authorized.input_json)
        report = context["report_context"]
        if not (report["items"] or report["decision_followups"] or report["data_issues"]
                or report["health_summary"] or context["approved_numbers"]):
            return {"status": "model-not-needed"}
        result = await self._generation.generate(claim, authorized.input_json, claim.deadline_at - self._reserve)
        if result.status != "generation-persisted" or result.candidate_ref is None or result.call_id is None:
            return {"status": "generation-failed"}
        await self._repository.save_checkpoint(claim, 1, GRAPH_VERSION, SCHEMA_VERSION,
                                               {"phase": "generation", "candidate_ref": result.candidate_ref,
                                                "generation_call_id": str(result.call_id)})
        return {"status": "generation-persisted", "generation": result, "revision": 1}

    async def _review(self, state: WriterState) -> dict:
        claim, generation = state["claim"], state["generation"]
        gate = await self._backend.prepare_review(claim, state["report_id"], generation)
        if gate is not None and gate.status == "needs-correction" and state["revision"] == 1:
            return {"status": "correction-required"}
        if gate is None or gate.status != "review-required" or gate.review_input is None:
            return {"status": "review-failed"}
        candidates = await self._repository.load_candidates(claim)
        candidate = next((item for item in candidates if item.candidate_ref == generation.candidate_ref), None)
        if candidate is None:
            return {"status": "review-failed"}
        review = await self._reviewer.review(claim, candidate, gate.review_input, claim.deadline_at - self._reserve)
        if review.status != "review-persisted" or review.call_id is None or review.review_candidate_ref is None:
            return {"status": "review-failed"}
        await self._repository.save_checkpoint(claim, state["revision"] + 1, GRAPH_VERSION, SCHEMA_VERSION,
                                               {"phase": "review", "candidate_ref": generation.candidate_ref,
                                                "review_ref": review.review_candidate_ref,
                                                "review_call_id": str(review.call_id)})
        return {"status": "review-persisted", "review": review}

    async def _accept(self, state: WriterState) -> dict:
        result = await self._backend.accept(state["claim"], state["report_id"], state["generation"], state["review"])
        if result is not None:
            return {"status": "accepted"}
        return {"status": "correction-required" if state["revision"] == 1 else "validation-rejected"}

    async def _repair(self, state: WriterState) -> dict:
        claim, report_id = state["claim"], state["report_id"]
        review = state.get("review")
        plan = await self._backend.prepare_correction(claim, report_id, state["generation"], review)
        if plan is None or plan.revision != (3 if review is not None else 2):
            return {"status": "correction-failed"}
        authorized = await self._backend.input(claim, report_id)
        if authorized is None:
            return {"status": "correction-failed"}
        result = await self._generation.correct(claim, plan, authorized.input_json, claim.deadline_at - self._reserve)
        if result.status != "generation-persisted" or result.candidate_ref is None or result.call_id is None:
            return {"status": "correction-failed"}
        await self._repository.save_checkpoint(claim, plan.revision, GRAPH_VERSION, SCHEMA_VERSION,
                                               {"phase": "correction", "candidate_ref": result.candidate_ref,
                                                "generation_call_id": str(result.call_id),
                                                "validation_receipt_ref": plan.receipt_ref})
        return {"status": "generation-persisted", "generation": result, "revision": plan.revision}
