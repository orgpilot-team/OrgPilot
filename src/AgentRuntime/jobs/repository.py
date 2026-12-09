from contextlib import asynccontextmanager
from datetime import datetime
from decimal import Decimal
from uuid import UUID
from typing import Any, AsyncIterator, Literal

from psycopg import AsyncConnection
from psycopg.rows import dict_row
from psycopg.types.json import Jsonb
from pydantic import ValidationError

from .contracts import Candidate, Checkpoint, Claim, LifecyclePolicy
from .conversation import ConversationHistory, ConversationScope, ValidatedTurn, MAX_HISTORY_TURNS


class LeaseLost(Exception):
    """The operation no longer belongs to the current attempt."""


class JobRepository:
    """Adapter for Backend-owned PostgreSQL functions, not direct table access."""

    def __init__(self, dsn: str) -> None:
        self._dsn = dsn

    @asynccontextmanager
    async def _connection(self) -> AsyncIterator[AsyncConnection]:
        # Each operation commits immediately. Independent connections prevent a
        # checkpoint call from sharing a transaction or cursor with the heartbeat.
        async with await AsyncConnection.connect(
            self._dsn, autocommit=True, row_factory=dict_row, connect_timeout=5,
            options="-c statement_timeout=5000 -c idle_in_transaction_session_timeout=5000",
        ) as connection:
            await connection.execute("SET ROLE orgpilot_agent_runtime")
            yield connection

    async def _rows(self, sql: str, args: tuple = ()) -> list[dict]:
        async with self._connection() as connection:
            cursor = await connection.execute(sql, args)
            return await cursor.fetchall()

    async def _scalar(self, sql: str, args: tuple = ()) -> Any:
        rows = await self._rows(sql, args)
        return next(iter(rows[0].values()))

    async def policy(self) -> LifecyclePolicy:
        rows = await self._rows("SELECT * FROM agent_jobs.lifecycle_policy()")
        return LifecyclePolicy.model_validate(rows[0])

    async def claim(self, job_types: tuple[str, ...]) -> Claim | None:
        if not job_types:
            return None
        rows = await self._rows("SELECT * FROM agent_jobs.claim(%s::text[])", (list(job_types),))
        if not rows:
            return None
        try:
            return Claim.model_validate(rows[0])
        except ValidationError:
            # Never log the invalid context. Settle the claimed fence if the raw
            # identity is present; otherwise let Backend reconcile the lease.
            row = rows[0]
            await self._scalar(
                "SELECT agent_jobs.fail(%s, %s, %s, 'invalid-context', false)",
                (row["job_id"], row["attempt_number"], row["lease_token"]),
            )
            return None

    async def renew(self, claim: Claim) -> datetime | None:
        return await self._scalar("SELECT agent_jobs.renew(%s, %s, %s)", claim.fence)

    async def fail(self, claim: Claim, reason: str, transient: bool) -> bool:
        return await self._scalar("SELECT agent_jobs.fail(%s, %s, %s, %s, %s)",
                                  (*claim.fence, reason, transient))

    async def load_conversation(self, claim: Claim, limit: int = MAX_HISTORY_TURNS) -> ConversationHistory:
        session_id = claim.trusted_context.conversation_ref
        if claim.job_type != "AnswerManagerQuestion" or session_id is None:
            raise PermissionError("No authorized conversation context")
        if type(limit) is not int or not 1 <= limit <= MAX_HISTORY_TURNS:
            raise ValueError("Invalid conversation history limit")
        rows = await self._rows(
            "SELECT * FROM agent_jobs.load_conversation(%s, %s, %s, %s)",
            (*claim.fence, limit),
        )
        return ConversationHistory(
            scope=ConversationScope.from_claim(claim, session_id),
            turns=tuple(ValidatedTurn.model_validate(row) for row in rows),
        )

    async def load_checkpoint(self, claim: Claim) -> Checkpoint | None:
        rows = await self._rows("SELECT * FROM agent_jobs.load_checkpoint(%s, %s, %s)", claim.fence)
        return Checkpoint.model_validate(rows[0]) if rows else None

    async def load_candidates(self, claim: Claim) -> list[Candidate]:
        rows = await self._rows(
            """SELECT candidate_ref, attempt_number, candidate_kind, revision, predecessor_ref,
                input_context_ref, payload::text AS payload_json, payload_hash
                FROM agent_jobs.load_candidates(%s, %s, %s)""", claim.fence,
        )
        return [Candidate.model_validate(row) for row in rows]

    async def save_checkpoint(self, claim: Claim, sequence: int, graph_version: str,
                              schema_version: str, state: dict[str, Any]) -> str:
        ref = await self._scalar(
            "SELECT agent_jobs.save_checkpoint(%s, %s, %s, %s, %s, %s, %s)",
            (*claim.fence, sequence, graph_version, schema_version, Jsonb(state)),
        )
        if ref is None:
            raise LeaseLost()
        return ref

    async def save_candidate(self, claim: Claim, revision: int,
                             kind: Literal["generation", "review", "correction"],
                             predecessor_ref: str | None, payload_json: str) -> str:
        # Pass JSON text to PostgreSQL without a Python float round trip.
        ref = await self._scalar(
            "SELECT agent_jobs.save_candidate(%s, %s, %s, %s, %s, %s, %s::jsonb)",
            (*claim.fence, revision, kind, predecessor_ref, payload_json),
        )
        if ref is None:
            raise LeaseLost()
        return ref

    async def reserve_model_call(self, claim: Claim, step: str, request_hash: str,
                                 provider: str, model: str, input_bound: int, output_bound: int,
                                 input_rate: Decimal, output_rate: Decimal) -> dict:
        return await self._scalar(
            "SELECT agent_jobs.reserve_model_call(%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s)",
            (*claim.fence, step, request_hash, provider, model, input_bound, output_bound,
             input_rate, output_rate),
        )

    async def settle_model_call(self, claim: Claim, call_id: UUID, state: str,
                                input_tokens: int | None, output_tokens: int | None,
                                latency: int, content: str | None, failure: str | None,
                                retryable: bool) -> bool:
        return await self._scalar(
            "SELECT agent_jobs.settle_model_call(%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s)",
            (*claim.fence, call_id, state, input_tokens, output_tokens, latency, content,
             failure, retryable),
        )
