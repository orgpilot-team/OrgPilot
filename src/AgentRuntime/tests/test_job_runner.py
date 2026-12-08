import asyncio
import unittest
from datetime import UTC, datetime, timedelta
from unittest.mock import AsyncMock
from uuid import uuid4

from jobs.contracts import Claim, LifecyclePolicy, TrustedContext
from jobs.job_runner import JobRunner, Workload
from jobs.repository import JobRepository


def claim_fixture() -> Claim:
    now = datetime.now(UTC)
    return Claim(
        job_id="fixture-job", job_type="fixture", run_id=None, input_context_ref="context",
        trusted_context=TrustedContext(
            actor_id="actor", resource="report-package", purpose="monitor-performance",
            scope_id="scope", scope_fingerprint="fingerprint", snapshot_id="snapshot",
            organization_version="organization", policy_version="policy",
            configuration_version="configuration", contract_version="1",
            prompt_version="prompt", evidence_refs=["evidence"],
        ),
        deadline_at=now + timedelta(seconds=30), lease_until=now + timedelta(seconds=20),
        attempt_number=1, lease_token=uuid4(), trace_id="trace",
    )


class JobRunnerTests(unittest.IsolatedAsyncioTestCase):
    def setUp(self) -> None:
        self.claim = claim_fixture()
        self.policy = LifecyclePolicy(day_seconds=300, lease_seconds=30, heartbeat_seconds=10,
                                      poll_seconds=2, retry_seconds=2, maximum_attempts=2)
        self.repository = AsyncMock(spec=JobRepository)
        self.repository.renew.return_value = self.claim.lease_until
        self.repository.load_checkpoint.return_value = None
        self.repository.load_candidates.return_value = []
        self.execute = AsyncMock()
        self.authorize = AsyncMock(return_value=True)
        self.workload = Workload("graph-v1", "1", self.authorize, self.execute)

    async def test_unregistered_graphs_do_not_claim(self) -> None:
        stop = asyncio.Event()
        stop.set()
        await JobRunner(self.repository, {}, self.policy).run(stop)
        self.repository.claim.assert_not_awaited()

    async def test_denied_context_never_reaches_graph_or_recovery(self) -> None:
        self.authorize.return_value = False
        runner = JobRunner(self.repository, {"fixture": self.workload}, self.policy)
        await runner._run_claim(self.claim, asyncio.Event())
        self.repository.fail.assert_awaited_once_with(self.claim, "authorization-denied", False)
        self.repository.load_checkpoint.assert_not_awaited()
        self.execute.assert_not_awaited()

    async def test_lost_lease_prevents_recovery_and_execution(self) -> None:
        self.repository.renew.return_value = None
        runner = JobRunner(self.repository, {"fixture": self.workload}, self.policy)
        await runner._run_claim(self.claim, asyncio.Event())
        self.repository.load_checkpoint.assert_not_awaited()
        self.execute.assert_not_awaited()
        self.repository.fail.assert_not_awaited()

    async def test_handler_return_is_not_acceptance(self) -> None:
        runner = JobRunner(self.repository, {"fixture": self.workload}, self.policy)
        await runner._run_claim(self.claim, asyncio.Event())
        self.execute.assert_awaited_once_with(self.claim, None, [], self.repository)
        self.repository.fail.assert_awaited_once_with(self.claim, "handler-unsettled", False)


if __name__ == "__main__":
    unittest.main()
