import argparse
import asyncio
import logging
import os
import signal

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
    # Graphs are registered only when their Backend authorization and validation
    # paths exist. Never claim real report or question work with a stub handler.
    await JobRunner(repository, {}, policy).run(stop)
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
