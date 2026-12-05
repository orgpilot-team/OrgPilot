"""Explicit initial Analyzer graph; activation waits for correction and evidence paths."""

from datetime import timedelta
from typing import TypedDict

from langgraph.graph import END, START, StateGraph

from jobs.contracts import Candidate, Checkpoint, Claim
from jobs.job_runner import Workload
from jobs.repository import JobRepository
from .report_backend import AnalysisBackend, AnalysisInputReply, ReviewGate
from .report_generation import GenerationOutcome, ReportGenerationNode
from .semantic_review import REPORT_PROMPT_VERSION, ReviewOutcome, SemanticReviewNode

GRAPH_VERSION = "report-analysis-initial-v1"
SCHEMA_VERSION = "1.0"


class AnalysisState(TypedDict, total=False):
    claim: Claim
    report_id: str
    input: AnalysisInputReply
    checkpoint: Checkpoint | None
    candidates: list[Candidate]
    generation: GenerationOutcome
    gate: ReviewGate
    review: ReviewOutcome
    status: str


class ReportAnalysisGraph:
    """Backend owns every gate. The graph only orders bounded calls.

    Resume by reauthorizing and replaying the immutable logical call keys, not by
    trusting checkpoint payloads as evidence or bypassing a gate.
    """

    def __init__(self, backend: AnalysisBackend, repository: JobRepository,
                 generation: ReportGenerationNode, reviewer: SemanticReviewNode,
                 finalization_reserve_seconds: int) -> None:
        if type(finalization_reserve_seconds) is not int or finalization_reserve_seconds <= 0:
            raise ValueError("An explicit positive finalization reserve is required")
        self._backend = backend
        self._repository = repository
        self._generation = generation
        self._reviewer = reviewer
        self._reserve = timedelta(seconds=finalization_reserve_seconds)
        graph = StateGraph(AnalysisState)
        graph.add_node("load", self._load)
        graph.add_node("generate", self._generate)
        graph.add_node("gate", self._gate)
        graph.add_node("review", self._review)
        graph.add_node("accept", self._accept)
        graph.add_edge(START, "load")
        graph.add_conditional_edges("load", lambda s: s["status"], {"authorized": "generate", "denied": END})
        graph.add_conditional_edges("generate", lambda s: s["status"],
                                    {"generation-persisted": "gate", "generation-failed": END})
        graph.add_conditional_edges("gate", lambda s: s["status"],
                                    {"review-required": "review", "review-not-required": "accept",
                                     "validation-rejected": END, "correction-required": END})
        graph.add_conditional_edges("review", lambda s: s["status"],
                                    {"review-persisted": "accept", "review-failed": END})
        graph.add_edge("accept", END)
        self._graph = graph.compile()

    def workload(self) -> Workload:
        return Workload(GRAPH_VERSION, SCHEMA_VERSION, self.authorize, self.execute)

    @staticmethod
    def _report_id(claim: Claim) -> str | None:
        context = claim.trusted_context
        if (claim.job_type != "AnalyzeSignal" or claim.run_id is None or context.subject_ref is None
                or context.contract_version != SCHEMA_VERSION or context.prompt_version != REPORT_PROMPT_VERSION
                or len(context.evidence_refs) != 1):
            return None
        return context.evidence_refs[0]

    async def authorize(self, claim: Claim) -> bool:
        report_id = self._report_id(claim)
        return report_id is not None and await self._backend.input(claim, report_id) is not None

    async def execute(self, claim: Claim, checkpoint: Checkpoint | None,
                      candidates: list[Candidate], repository: JobRepository) -> None:
        if repository is not self._repository:
            raise ValueError("Graph and runner must use the same artifact repository")
        report_id = self._report_id(claim)
        if report_id is None:
            await repository.fail(claim, "authorization-denied", False)
            return
        result = await self._graph.ainvoke({"claim": claim, "report_id": report_id,
                                          "checkpoint": checkpoint, "candidates": candidates})
        if result["status"] != "accepted":
            await repository.fail(claim, result["status"], False)

    async def _load(self, state: AnalysisState) -> dict:
        input_reply = await self._backend.input(state["claim"], state["report_id"])
        if input_reply is None:
            return {"status": "denied"}
        return {"status": "authorized", "input": input_reply}

    async def _generate(self, state: AnalysisState) -> dict:
        claim = state["claim"]
        generated = await self._generation.generate(claim, state["input"].input_json,
                                                    claim.deadline_at - self._reserve)
        if generated.status != "generation-persisted" or generated.call_id is None or generated.candidate_ref is None:
            return {"status": "generation-failed"}
        await self._repository.save_checkpoint(claim, 1, GRAPH_VERSION, SCHEMA_VERSION,
                                               {"phase": "generated", "candidate_ref": generated.candidate_ref,
                                                "generation_call_id": str(generated.call_id)})
        return {"generation": generated, "status": "generation-persisted"}

    async def _gate(self, state: AnalysisState) -> dict:
        gate = await self._backend.prepare_review(state["claim"], state["report_id"], state["generation"])
        if gate is None or gate.status == "rejected":
            return {"status": "validation-rejected"}
        if gate.status == "needs-correction":
            # The next increment adds the single bounded repair route. Never
            # weaken the gate or publish an invalid generation meanwhile.
            return {"status": "correction-required"}
        return {"gate": gate, "status": gate.status}

    async def _review(self, state: AnalysisState) -> dict:
        claim, generation = state["claim"], state["generation"]
        # Read the immutable artifact through the current fence, even on a fresh
        # run. A checkpoint reference alone is not a candidate or a receipt.
        candidates = await self._repository.load_candidates(claim)
        candidate = next((c for c in candidates if c.candidate_ref == generation.candidate_ref), None)
        if candidate is None or state["gate"].review_input is None:
            return {"status": "review-failed"}
        review = await self._reviewer.review(claim, candidate, state["gate"].review_input,
                                             claim.deadline_at - self._reserve)
        if review.status != "review-persisted" or review.call_id is None or review.review_candidate_ref is None:
            return {"status": "review-failed"}
        await self._repository.save_checkpoint(claim, 2, GRAPH_VERSION, SCHEMA_VERSION,
                                               {"phase": "reviewed", "candidate_ref": generation.candidate_ref,
                                                "generation_call_id": str(generation.call_id),
                                                "review_ref": review.review_candidate_ref,
                                                "review_call_id": str(review.call_id)})
        return {"review": review, "status": "review-persisted"}

    async def _accept(self, state: AnalysisState) -> dict:
        accepted = await self._backend.accept(state["claim"], state["report_id"],
                                              state["generation"], state.get("review"))
        return {"status": "accepted" if accepted is not None else "validation-rejected"}
