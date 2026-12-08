import argparse
import asyncio
import logging
import os
import signal

import httpx

from graphs.document_analysis import DocumentAnalysisGraph, DocumentBackend
from graphs.interactive_question import InteractiveQuestionGraph
from graphs.question_backend import QuestionBackend
from graphs.report_analysis import ReportAnalysisGraph
from graphs.report_backend import AnalysisBackend, WriterBackend
from graphs.report_generation import ReportGenerationNode
from graphs.report_writer import ReportWriterGraph
from graphs.semantic_review import SemanticReviewNode
from model_gateway import ModelConfig, ModelGateway

from .job_runner import JobRunner
from .repository import JobRepository


async def run(check: bool) -> int:
    repository = JobRepository(os.environ["AGENT_DATABASE_DSN"])
    policy = await repository.policy()
    if check:
        print("PASS restricted Agent Runtime database connection and lifecycle policy")
        return 0
    stop = asyncio.Event()
    loop = asyncio.get_running_loop()
    for signum in (signal.SIGINT, signal.SIGTERM):
        loop.add_signal_handler(signum, stop.set)
    backend_origin = os.environ.get("AGENT_REPORT_BACKEND_ORIGIN")
    if not backend_origin:
        await JobRunner(repository, {}, policy).run(stop)
        return 0

    reserve = int(os.environ["AGENT_REPORT_FINALIZATION_RESERVE_SECONDS"])
    parallelism = int(os.environ.get("AGENT_REPORT_CONCURRENCY", "1"))
    async with httpx.AsyncClient(base_url=backend_origin, trust_env=False) as backend_client:
        async with httpx.AsyncClient(trust_env=False) as model_client:
            gateway = ModelGateway(repository, ModelConfig.from_environment(), model_client)
            generation = ReportGenerationNode(gateway, repository)
            reviewer = SemanticReviewNode(gateway, repository)
            writer = ReportWriterGraph(WriterBackend(backend_client), repository, generation, reviewer, reserve)
            analyzer = ReportAnalysisGraph(AnalysisBackend(backend_client), repository, generation, reviewer, gateway,
                                           reserve)
            questions = InteractiveQuestionGraph(QuestionBackend(backend_client), repository, gateway, reserve)
            documents = DocumentAnalysisGraph(DocumentBackend(backend_client), repository, gateway, reserve)
            await JobRunner(repository, {
                "AnalyzeSignal": analyzer.workload(),
                "WriteManagerReport": writer.workload(),
                "AnswerManagerQuestion": questions.workload(),
                "AnalyzeDocument": documents.workload(),
            }, policy, parallelism).run(stop)
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description="OrgPilot Agent Job Runtime")
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    logging.basicConfig(level=logging.INFO, format="%(levelname)s %(name)s %(message)s")
    try:
        return asyncio.run(run(args.check))
    except Exception:
        # Connection errors may contain credentials or internal endpoints.
        logging.getLogger(__name__).error("Agent Runtime startup or lifecycle failed")
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
