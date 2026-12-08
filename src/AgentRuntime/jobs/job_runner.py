import asyncio
import logging
from collections.abc import Awaitable, Callable, Mapping
from dataclasses import dataclass
from datetime import UTC, datetime

from psycopg import OperationalError

from .contracts import Candidate, Checkpoint, Claim, LifecyclePolicy
from .repository import JobRepository, LeaseLost

logger = logging.getLogger(__name__)


class BackendUnavailable(Exception):
    """Transient internal transport failure; the durable attempt owns retries."""


@dataclass(frozen=True)
class Workload:
    graph_version: str
    schema_version: str
    # Authorization must be re-established by Backend before loading recovery
    # state or invoking a graph. No implicit approval based on job ID.
    authorize: Callable[[Claim], Awaitable[bool]]
    execute: Callable[[Claim, Checkpoint | None, list[Candidate], JobRepository], Awaitable[None]]


class JobRunner:
    def __init__(self, repository: JobRepository, workloads: Mapping[str, Workload],
                 policy: LifecyclePolicy, parallelism: int = 1) -> None:
        if not 1 <= parallelism <= 8:
            raise ValueError("Agent runner parallelism must be between one and eight")
        self._repository = repository
        self._workloads = dict(workloads)
        self._policy = policy
        self._parallelism = parallelism

    async def run(self, stop: asyncio.Event) -> None:
        if not self._workloads:
            logger.info("No workload graphs registered; polling disabled")
            await stop.wait()
            return
        async with asyncio.TaskGroup() as workers:
            for _ in range(self._parallelism):
                workers.create_task(self._poll(stop))

    async def _poll(self, stop: asyncio.Event) -> None:
        while not stop.is_set():
            try:
                claim = await self._repository.claim(tuple(self._workloads))
                if claim is not None:
                    await self._run_claim(claim, stop)
                    continue
            except OperationalError:
                logger.warning("Agent Job database temporarily unavailable")
            try:
                await asyncio.wait_for(stop.wait(), self._policy.poll_seconds)
            except TimeoutError:
                pass

    async def _run_claim(self, claim: Claim, stop: asyncio.Event) -> None:
        if stop.is_set():
            return

        async def execute() -> None:
            workload = self._workloads[claim.job_type]
            if not await workload.authorize(claim):
                await self._repository.fail(claim, "authorization-denied", False)
                return
            # Check the lease after authorization and before loading recovery artifacts.
            if await self._repository.renew(claim) is None:
                raise LeaseLost()
            checkpoint = await self._repository.load_checkpoint(claim)
            if checkpoint is not None and (
                checkpoint.graph_version != workload.graph_version
                or checkpoint.schema_version != workload.schema_version
                or checkpoint.input_context_ref != claim.input_context_ref
            ):
                await self._repository.fail(claim, "incompatible-checkpoint", False)
                return
            candidates = await self._repository.load_candidates(claim)
            if await self._repository.renew(claim) is None:
                raise LeaseLost()
            await workload.execute(claim, checkpoint, candidates, self._repository)
            # Only Backend may accept a result. A normal handler return without
            # a committed terminal decision is a failure, never success.
            await self._repository.fail(claim, "handler-unsettled", False)

        work = asyncio.create_task(execute())
        heartbeat = asyncio.create_task(self._heartbeat(claim))
        shutdown = asyncio.create_task(stop.wait())
        remaining = max(0.0, (claim.deadline_at - datetime.now(UTC)).total_seconds())
        try:
            done, _ = await asyncio.wait(
                {work, heartbeat, shutdown}, timeout=remaining,
                return_when=asyncio.FIRST_COMPLETED,
            )
            if work in done:
                await work
            elif heartbeat in done:
                await heartbeat
            # Deadline, lease loss or shutdown: cancel local work. Backend
            # reconciliation owns expiry; an expired runner must not settle it.
        except LeaseLost:
            logger.info("Agent Job lease lost: %s", claim.job_id)
        except BackendUnavailable:
            logger.warning("Agent Backend temporarily unavailable: %s", claim.job_id)
            try:
                await self._repository.fail(claim, "backend-unavailable", True)
            except OperationalError:
                logger.warning("Agent failure receipt unavailable: %s", claim.job_id)
        except OperationalError:
            logger.warning("Agent Job operation temporarily unavailable: %s", claim.job_id)
            # The committed state may be uncertain. Reconcile rather than invent a result.
        except Exception:
            logger.warning("Agent workload failed: %s", claim.job_id)
            try:
                await self._repository.fail(claim, "execution-failed", False)
            except OperationalError:
                logger.warning("Agent failure receipt unavailable: %s", claim.job_id)
        finally:
            for task in (work, heartbeat, shutdown):
                if not task.done():
                    task.cancel()
            await asyncio.gather(work, heartbeat, shutdown, return_exceptions=True)

    async def _heartbeat(self, claim: Claim) -> None:
        while True:
            await asyncio.sleep(self._policy.heartbeat_seconds)
            if await self._repository.renew(claim) is None:
                raise LeaseLost()
