import unittest

from pydantic import ValidationError

from jobs.conversation import (
    ConversationHistory, ConversationScope, ValidatedTurn, MAX_HISTORY_TURNS,
    MAX_TURN_CHARACTERS,
)


class ConversationTests(unittest.TestCase):
    def setUp(self) -> None:
        self.scope = ConversationScope(
            session_id="session", manager_id="manager-a", scope_id="unit-a",
            scope_fingerprint="fingerprint-a", organization_version="org-v1",
            policy_version="policy-v1",
        )
        self.history = ConversationHistory(scope=self.scope, turns=())

    def turn(self, ordinal: int) -> ValidatedTurn:
        return ValidatedTurn(
            turn_id=f"turn-{ordinal}", validation_receipt_ref=f"receipt-{ordinal}",
            role="assistant", content=f"Validated response {ordinal}",
        )

    def test_isolate_each_security_dimension(self) -> None:
        history = self.history.append(self.scope, self.turn(1))
        for field in ConversationScope.model_fields:
            other = self.scope.model_copy(update={field: "different"})
            with self.subTest(field=field):
                with self.assertRaises(PermissionError):
                    history.window(other, 1)
                with self.assertRaises(PermissionError):
                    history.append(other, self.turn(2))

    def test_history_is_bounded_and_ordered(self) -> None:
        history = self.history
        for ordinal in range(MAX_HISTORY_TURNS + 5):
            history = history.append(self.scope, self.turn(ordinal))
        self.assertEqual(len(history.turns), MAX_HISTORY_TURNS)
        self.assertEqual(history.window(self.scope, 2),
                         (self.turn(MAX_HISTORY_TURNS + 3),
                          self.turn(MAX_HISTORY_TURNS + 4)))
        for limit in (0, -1, MAX_HISTORY_TURNS + 1, True):
            with self.assertRaises(ValueError):
                history.window(self.scope, limit)

    def test_retry_is_idempotent_and_conflicting_turn_rejected(self) -> None:
        turn = self.turn(1)
        history = self.history.append(self.scope, turn)
        self.assertIs(history.append(self.scope, turn), history)
        with self.assertRaises(ValueError):
            history.append(self.scope, turn.model_copy(update={"content": "changed"}))

    def test_invalid_turn_content_is_rejected(self) -> None:
        for content in ("", "x" * (MAX_TURN_CHARACTERS + 1)):
            with self.assertRaises(ValidationError):
                ValidatedTurn(turn_id="turn", validation_receipt_ref="receipt",
                              role="assistant", content=content)
        with self.assertRaises(ValidationError):
            ValidatedTurn(turn_id="turn", validation_receipt_ref="",
                          role="assistant", content="response")


if __name__ == "__main__":
    unittest.main()
