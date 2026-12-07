"""Conversation state owned by Agent Runtime; history is not business evidence."""
from typing import Annotated, Literal

from pydantic import Field

from .contracts import Claim, StoredContract

MAX_HISTORY_TURNS = 20
MAX_TURN_CHARACTERS = 16000
Identifier = Annotated[str, Field(min_length=1, max_length=500)]


class ConversationScope(StoredContract):
    session_id: Identifier
    manager_id: Identifier
    scope_id: Identifier
    scope_fingerprint: Identifier
    organization_version: Identifier
    policy_version: Identifier

    @classmethod
    def from_claim(cls, claim: Claim, session_id: str) -> "ConversationScope":
        context = claim.trusted_context
        return cls(session_id=session_id, manager_id=context.actor_id,
                   scope_id=context.scope_id, scope_fingerprint=context.scope_fingerprint,
                   organization_version=context.organization_version,
                   policy_version=context.policy_version)


class ValidatedTurn(StoredContract):
    turn_id: Identifier
    validation_receipt_ref: Identifier
    role: Literal["manager", "assistant"]
    content: Annotated[str, Field(min_length=1, max_length=MAX_TURN_CHARACTERS)]


class ConversationHistory(StoredContract):
    scope: ConversationScope
    turns: tuple[ValidatedTurn, ...]

    def window(self, scope: ConversationScope, limit: int) -> tuple[ValidatedTurn, ...]:
        if scope != self.scope:
            raise PermissionError("Conversation context does not match")
        if type(limit) is not int or not 1 <= limit <= MAX_HISTORY_TURNS:
            raise ValueError("Invalid conversation history limit")
        return self.turns[-limit:]

    def append(self, scope: ConversationScope, turn: ValidatedTurn) -> "ConversationHistory":
        self.window(scope, MAX_HISTORY_TURNS)
        for previous in self.turns:
            if previous.turn_id == turn.turn_id:
                if previous != turn:
                    raise ValueError("Conversation turn identity was reused")
                return self
        return self.model_copy(update={"turns": (*self.turns, turn)[-MAX_HISTORY_TURNS:]})
