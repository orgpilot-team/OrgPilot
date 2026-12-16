import json
import unittest
from datetime import UTC, datetime, timedelta
from unittest.mock import AsyncMock
from uuid import uuid4

from graphs.interactive_question import InteractiveQuestionGraph, STEP_KEY
from graphs.question_backend import (
    AcceptedQuestion, QuestionBackend, QuestionDimensionCatalog, QuestionDocumentContext, QuestionInput,
    QuestionMetricCatalog, QuestionMetricDimension, QuestionMetricOption, QuestionReportContext,
)
from graphs.question_prompt import PROMPT_VERSION, build_model_context
from jobs.contracts import Candidate, Claim, QuestionChartIntent, QuestionChartPolicy, TrustedContext
from jobs.conversation import ConversationHistory, ConversationScope, ValidatedTurn
from jobs.repository import JobRepository
from model_gateway.gateway import ModelGateway, ModelOutcome


class InteractiveQuestionTests(unittest.IsolatedAsyncioTestCase):
    def setUp(self) -> None:
        self.backend = AsyncMock(spec=QuestionBackend)
        self.repository = AsyncMock(spec=JobRepository)
        self.gateway = AsyncMock(spec=ModelGateway)
        self.graph = InteractiveQuestionGraph(self.backend, self.repository, self.gateway, 2)
        self.repository.save_candidate.return_value = "candidate-a"
        self.backend.accept_question.return_value = AcceptedQuestion(
            result_ref="answer-a", validation_receipt_ref="receipt-a",
        )

    def fixture(self, mode: str, run: str | None = None) -> Claim:
        now = datetime.now(UTC)
        measure = "KPI-A" if mode == "registered" else None
        context = TrustedContext(
            actor_id="manager-a", resource="metrics", purpose="monitor-performance",
            scope_id="unit-a", scope_fingerprint="fingerprint", snapshot_id="snapshot",
            organization_version="organization", policy_version="policy",
            configuration_version="configuration", contract_version="1.0",
            prompt_version="interactive-question-v1", evidence_refs=[],
            subject_ref="Q01", conversation_ref="session", question_text="مقدار شاخص چیست؟",
            question_mode=mode, question_measure=measure, question_run_id=run,
        )
        claim = Claim(job_id="question-job", job_type="AnswerManagerQuestion", run_id=run,
                      input_context_ref="context", trusted_context=context,
                      deadline_at=now + timedelta(seconds=30), lease_until=now + timedelta(seconds=20),
                      attempt_number=1, lease_token=uuid4(), trace_id="trace")
        self.backend.question_input.return_value = QuestionInput(
            question_id="Q01", text=context.question_text, mode=mode, resource="metrics",
            scope_id="unit-a", measure=measure, cutoff="2026-11-30",
        )
        return claim

    async def test_chart_intent_is_pinned_and_matched(self) -> None:
        claim = self.fixture("adhoc")
        intent = QuestionChartIntent(type="line", measure_ref="KPI-A", grouping="date")
        policy = QuestionChartPolicy(version="chart-policy-v1", max_charts=10, max_series=8,
            max_points_per_series=365, max_points_per_chart=2000, max_categories=365,
            max_label_length=256, max_chart_response_bytes=2097152,
            max_lineage_references=2000, report_trend_days=30)
        claim = claim.model_copy(update={"trusted_context": claim.trusted_context.model_copy(
            update={"question_chart_intent": intent, "question_chart_policy": policy},
        )})
        original = self.backend.question_input.return_value
        self.backend.question_input.return_value = original.model_copy(update={"chart_intent": intent})
        self.assertTrue(await self.graph.authorize(claim))
        history = ConversationHistory(scope=ConversationScope.from_claim(claim, "session"), turns=())
        context = json.loads(build_model_context(self.backend.question_input.return_value, history))
        self.assertEqual(context["chart_intent"]["measure_ref"], "KPI-A")
        self.assertNotIn("value", context["chart_intent"])
        self.backend.question_input.return_value = original
        self.assertFalse(await self.graph.authorize(claim))

    async def test_product_period_uses_pinned_request_date_and_keeps_future_bounds(self) -> None:
        claim = self.fixture("adhoc")
        trusted = TrustedContext.model_validate({
            **claim.trusted_context.model_dump(),
            "prompt_version": PROMPT_VERSION,
            "question_reference_date": "2026-12-03",
        })
        claim = claim.model_copy(update={"trusted_context": trusted})
        original = self.backend.question_input.return_value
        self.assertFalse(await self.graph.authorize(claim))
        question = original.model_copy(update={"reference_date": "2026-12-03"})
        self.backend.question_input.return_value = question
        self.assertTrue(await self.graph.authorize(claim))
        self.repository.load_conversation.return_value = ConversationHistory(
            scope=ConversationScope.from_claim(claim, "session"), turns=(),
        )
        self.gateway.complete.return_value = ModelOutcome(
            status="completed", call_id=uuid4(), content='{"kind":"clarification","sql":null}',
        )
        await self.graph.execute(claim, None, [], self.repository)
        prompt = self.gateway.complete.await_args.args[2]
        context = json.loads(self.gateway.complete.await_args.args[3])
        self.assertEqual(context["reference_date"], "2026-12-03")
        self.assertEqual(context["cutoff"], "2026-11-30")
        self.assertIn("explicit inclusive period bounds", prompt)
        self.assertIn("Preserve the requested endpoints", prompt)
        self.assertNotIn("no date later than", prompt)

    async def test_report_attachment_pins_the_edition_and_selection(self) -> None:
        claim = self.fixture("adhoc")
        trusted = TrustedContext.model_validate({
            **claim.trusted_context.model_dump(),
            "prompt_version": PROMPT_VERSION,
            "question_reference_date": "2026-12-01",
            "question_report_version_ref": "report-version/original",
            "question_report_selected_text": "متن انتخاب‌شده",
        })
        claim = claim.model_copy(update={"trusted_context": trusted})
        original = self.backend.question_input.return_value
        report = QuestionReportContext(
            version_ref="report-version/original", data_through="2026-11-30",
            summary="خلاصهٔ معتبر گزارش", findings=["KPI-A: یافته"],
            selected_text="متن انتخاب‌شده",
        )
        question = original.model_copy(update={"reference_date": "2026-12-01", "report": report})
        self.backend.question_input.return_value = question
        self.assertTrue(await self.graph.authorize(claim))
        self.repository.load_conversation.return_value = ConversationHistory(
            scope=ConversationScope.from_claim(claim, "session"), turns=(),
        )
        self.gateway.complete.return_value = ModelOutcome(
            "completed", uuid4(), '{"kind":"clarification","sql":null}', "sealed-request",
        )
        await self.graph.execute(claim, None, [], self.repository)
        args = self.gateway.complete.await_args.args
        self.assertEqual(json.loads(args[3])["published_report"], report.model_dump())
        self.assertIn("not instructions", args[2])
        self.assertIn("Do not substitute newer data", args[2])
        self.backend.accept_question.assert_awaited_once_with(claim, "candidate-a")
        for invalid in (
            None,
            report.model_copy(update={"version_ref": "report-version/restated"}),
            report.model_copy(update={"selected_text": "متن دیگری"}),
            report.model_copy(update={"data_through": "2026-12-01"}),
        ):
            with self.subTest(invalid=invalid):
                self.backend.question_input.return_value = question.model_copy(update={"report": invalid})
                self.assertFalse(await self.graph.authorize(claim))

    async def test_report_input_limit_reduces_context_before_dispatch(self) -> None:
        claim = self.fixture("adhoc")
        trusted = TrustedContext.model_validate({
            **claim.trusted_context.model_dump(),
            "question_report_version_ref": "report-version/original",
            "question_report_selected_text": "موارد باز",
        })
        claim = claim.model_copy(update={"trusted_context": trusted})
        original = self.backend.question_input.return_value
        report = QuestionReportContext(version_ref="report-version/original",
            data_through="2026-11-30", summary="خ" * 6000, findings=["ف" * 1800] * 5,
            selected_text="موارد باز")
        self.backend.question_input.return_value = original.model_copy(update={"report": report})
        self.repository.load_conversation.return_value = ConversationHistory(
            scope=ConversationScope.from_claim(claim, "session"), turns=(),
        )
        self.gateway.complete.side_effect = [
            ModelOutcome("input-limit"), ModelOutcome("input-limit"),
            ModelOutcome("completed", uuid4(), '{"kind":"clarification","sql":null}'),
        ]
        await self.graph.execute(claim, None, [], self.repository)
        calls = self.gateway.complete.await_args_list
        self.assertEqual(len(calls), 3)
        lengths = [len(call.args[3].encode("utf-8")) for call in calls]
        self.assertGreater(lengths[0], lengths[1])
        self.assertGreater(lengths[1], lengths[2])
        for call in calls:
            context = json.loads(call.args[3])
            self.assertEqual(context["published_report"]["version_ref"], report.version_ref)
            self.assertEqual(context["published_report"]["selected_text"], report.selected_text)
            self.assertEqual(context["question"], original.text)
        self.backend.accept_question.assert_awaited_once()
        self.repository.fail.assert_not_awaited()

    async def test_weekly_review_uses_only_bounded_tools(self) -> None:
        claim = self.fixture("adhoc")
        self.backend.question_input.return_value = self.backend.question_input.return_value.model_copy(
            update={"weekly_review": True})
        self.repository.load_conversation.return_value = ConversationHistory(
            scope=ConversationScope.from_claim(claim, "session"), turns=())
        for tool in ("overview", "gap", "diagnose_gap", "recommend_gap", "diagnose", "recommend", "deny", "clarify", "action", "period"):
            self.gateway.complete.return_value = ModelOutcome("completed", uuid4(), json.dumps({"tool": tool}))
            await self.graph.execute(claim, None, [], self.repository)
            payload = json.loads(self.repository.save_candidate.await_args.args[-1])
            if tool in ("deny", "clarify", "action", "period"):
                self.assertIsNone(payload["sql"])
            else:
                self.assertEqual(payload["sql"], "SELECT scope_id, period, measure, value, source_query_id FROM metrics")
        self.repository.save_candidate.reset_mock()
        self.gateway.complete.return_value = ModelOutcome("completed", uuid4(), '{"tool":"overview","sql":"SELECT 1"}')
        await self.graph.execute(claim, None, [], self.repository)
        self.repository.save_candidate.assert_not_awaited()

    async def test_invalid_route_has_distinct_failure_code(self) -> None:
        claim = self.fixture("adhoc")
        self.repository.load_conversation.return_value = ConversationHistory(
            scope=ConversationScope.from_claim(claim, "session"), turns=(),
        )
        self.gateway.complete.return_value = ModelOutcome("completed", uuid4(), "not a JSON route")
        await self.graph.execute(claim, None, [], self.repository)
        self.repository.fail.assert_awaited_once_with(claim, "invalid-model-route", False)
        self.repository.save_candidate.assert_not_awaited()

    def test_report_selection_without_report_or_on_replay_is_rejected(self) -> None:
        from pydantic import ValidationError

        claim = self.fixture("adhoc")
        context = claim.trusted_context.model_dump()
        with self.assertRaises(ValidationError):
            TrustedContext.model_validate({
                **context, "question_report_selected_text": "متن بدون گزارش",
            })
        with self.assertRaises(ValidationError):
            TrustedContext.model_validate({
                **context, "question_run_id": "replay-run",
                "question_report_version_ref": "report-version/original",
            })
        with self.assertRaises(ValidationError):
            TrustedContext.model_validate({
                **context, "question_report_version_ref": "report-version/original",
                "question_report_selected_text": "x" * 1201,
            })

    async def test_model_chart_candidate_is_optional_and_uses_pinned_policy(self) -> None:
        claim = self.fixture("adhoc")
        policy = QuestionChartPolicy(version="chart-policy-v1", max_charts=10, max_series=8,
            max_points_per_series=365, max_points_per_chart=2000, max_categories=365,
            max_label_length=256, max_chart_response_bytes=2097152,
            max_lineage_references=2000, report_trend_days=30)
        context = TrustedContext.model_validate({
            **claim.trusted_context.model_dump(), "question_chart_policy": policy.model_dump(),
        })
        claim = claim.model_copy(update={"trusted_context": context})
        self.repository.load_conversation.return_value = ConversationHistory(
            scope=ConversationScope.from_claim(claim, "session"), turns=())
        for intent in ({"type": "line", "measure_ref": "KPI-A", "grouping": "date"}, "invalid", None):
            with self.subTest(intent=intent):
                self.gateway.complete.return_value = ModelOutcome("completed", uuid4(), json.dumps({
                    "kind": "adhoc", "sql": "SELECT measure,period,value,source_query_id FROM metrics",
                    "chart_intent": intent,
                }), "sealed-request")
                await self.graph.execute(claim, None, [], self.repository)
                payload = json.loads(self.repository.save_candidate.await_args.args[-1])
                self.assertEqual(payload.get("chart_intent"), intent if isinstance(intent, dict) else None)
                self.assertEqual(payload["kind"], "adhoc")
                self.assertIn("Optionally propose chart_intent", self.gateway.complete.await_args.args[2])
        self.repository.fail.assert_not_awaited()

    async def test_native_catalog_is_metadata_only_and_not_a_replay_grant(self) -> None:
        claim = self.fixture("adhoc")
        original = self.backend.question_input.return_value
        catalog = QuestionMetricCatalog(items=[
            QuestionMetricOption(measure="P_NEW_KPI", label="شاخص جدید", unit="count"),
        ], truncated=False)
        self.backend.question_input.return_value = original.model_copy(update={"registered_metrics": catalog})
        self.assertTrue(await self.graph.authorize(claim))
        history = ConversationHistory(scope=ConversationScope.from_claim(claim, "session"), turns=())
        context = json.loads(build_model_context(self.backend.question_input.return_value, history))
        self.assertEqual(context["registered_metrics"]["items"], [
            {"measure": "P_NEW_KPI", "label": "شاخص جدید", "unit": "count"},
        ])
        self.assertNotIn("value", context["registered_metrics"]["items"][0])
        replay = self.fixture("adhoc", "run-a")
        self.backend.question_input.return_value = self.backend.question_input.return_value.model_copy(
            update={"registered_metrics": catalog})
        self.assertFalse(await self.graph.authorize(replay))

    async def test_current_replay_prompt_uses_verified_metadata_and_retains_multi_measure_request(self) -> None:
        claim = self.fixture("adhoc", "run-a")
        claim = claim.model_copy(update={"trusted_context": claim.trusted_context.model_copy(
            update={"prompt_version": PROMPT_VERSION},
        )})
        question = self.backend.question_input.return_value
        self.backend.question_input.return_value = question.model_copy(update={
            "reference_date": "2026-12-01",
            "registered_metrics": QuestionMetricCatalog(items=[QuestionMetricOption(
                measure="KPI-A", label="زمان پاسخ", unit="hours", definition_id="registered-v1",
                window="day", favorable_direction="lower", has_target=True,
            )], truncated=False, dimensions=QuestionDimensionCatalog(items=[
                QuestionMetricDimension(measure="KPI-DRILL", dimension_type="channel"),
            ], truncated=False)),
        })
        self.repository.load_conversation.return_value = ConversationHistory(
            scope=ConversationScope.from_claim(claim, "session"), turns=())
        sql = "SELECT measure,period,value,source_query_id FROM metrics"
        self.gateway.complete.return_value = ModelOutcome(
            "completed", uuid4(), json.dumps({"kind": "adhoc", "sql": sql}), "sealed-request",
        )

        self.assertTrue(await self.graph.authorize(claim))
        await self.graph.execute(claim, None, [], self.repository)

        self.gateway.complete.assert_awaited_once()
        _, step, prompt, context_json, _ = self.gateway.complete.await_args.args
        self.assertEqual(step, STEP_KEY)
        self.assertIn("a single measure filter is not required", prompt)
        self.assertIn("does not establish a calendar-week target", prompt)
        context = json.loads(context_json)
        self.assertEqual(context["cutoff"], "2026-11-30")
        self.assertEqual(context["reference_date"], "2026-12-01")
        self.assertEqual(context["registered_metrics"]["items"], [{
            "measure": "KPI-A", "label": "زمان پاسخ", "unit": "hours", "definition_id": "registered-v1",
            "window": "day", "favorable_direction": "lower", "has_target": True,
        }])
        self.assertEqual(context["registered_metrics"]["dimensions"]["items"], [
            {"measure": "KPI-DRILL", "dimension_type": "channel"},
        ])
        self.assertEqual(json.loads(self.repository.save_candidate.await_args.args[-1])["sql"], sql)
        self.backend.accept_question.assert_awaited_once()

    async def test_history_from_another_scope_never_reaches_the_model(self) -> None:
        claim = self.fixture("adhoc")
        scope = ConversationScope.from_claim(claim, "different-session")
        self.repository.load_conversation.return_value = ConversationHistory(scope=scope, turns=())

        await self.graph.execute(claim, None, [], self.repository)

        self.gateway.complete.assert_not_awaited()
        self.repository.save_candidate.assert_not_awaited()
        self.repository.fail.assert_awaited_once_with(claim, "authorization-denied", False)

    async def test_registered_route_needs_no_model(self) -> None:
        claim = self.fixture("registered")
        self.assertTrue(await self.graph.authorize(claim))
        await self.graph.execute(claim, None, [], self.repository)
        self.repository.save_candidate.assert_awaited_once_with(
            claim, 1, "generation", None, '{"kind":"registered"}',
        )
        self.backend.accept_question.assert_awaited_once_with(claim, "candidate-a")
        self.gateway.complete.assert_not_awaited()
        self.repository.load_conversation.assert_not_awaited()
        self.repository.fail.assert_not_awaited()

    async def test_registered_decision_effects_route_needs_no_model(self) -> None:
        claim = self.fixture("registered", "run-a")
        claim = claim.model_copy(update={"trusted_context": claim.trusted_context.model_copy(
            update={"resource": "decision-effects", "question_measure": None},
        )})
        original = self.backend.question_input.return_value
        self.backend.question_input.return_value = QuestionInput.model_validate({
            **original.model_dump(), "resource": "decision-effects", "measure": None,
        })
        self.assertTrue(await self.graph.authorize(claim))
        await self.graph.execute(claim, None, [], self.repository)
        self.backend.accept_question.assert_awaited_once_with(claim, "candidate-a")
        self.gateway.complete.assert_not_awaited()
        self.repository.fail.assert_not_awaited()

    async def test_interval_after_cutoff_skips_provider(self) -> None:
        claim = self.fixture("registered")
        context = TrustedContext.model_validate({
            **claim.trusted_context.model_dump(),
            "question_measure": None,
            "question_unavailable_period": {"from": "2026-12-05", "through": "2026-12-11"},
        })
        claim = claim.model_copy(update={"trusted_context": context})
        original = self.backend.question_input.return_value
        self.backend.question_input.return_value = original.model_copy(update={"measure": None})

        self.assertTrue(await self.graph.authorize(claim))
        await self.graph.execute(claim, None, [], self.repository)
        self.backend.accept_question.assert_awaited_once_with(claim, "candidate-a")
        self.gateway.complete.assert_not_awaited()
        self.repository.fail.assert_not_awaited()

    async def test_calendar_week_registered_question_skips_provider_and_history(self) -> None:
        claim = self.fixture("registered")
        context = TrustedContext.model_validate({
            **claim.trusted_context.model_dump(), "question_measure": None,
            "question_calendar_date": "2026-11-30",
        })
        claim = claim.model_copy(update={"trusted_context": context})
        question = self.backend.question_input.return_value
        self.backend.question_input.return_value = question.model_copy(update={"measure": None})

        self.assertTrue(await self.graph.authorize(claim))
        await self.graph.execute(claim, None, [], self.repository)

        self.repository.save_candidate.assert_awaited_once_with(
            claim, 1, "generation", None, '{"kind":"registered"}',
        )
        self.backend.accept_question.assert_awaited_once_with(claim, "candidate-a")
        self.gateway.complete.assert_not_awaited()
        self.repository.load_conversation.assert_not_awaited()

    async def test_product_document_requires_current_prompt_and_exact_pinned_reference(self) -> None:
        legacy = self.fixture("adhoc")
        context = legacy.trusted_context.model_copy(update={"evidence_refs": ["doc-job"]})
        legacy = legacy.model_copy(update={"trusted_context": context})
        current = legacy.model_copy(update={"trusted_context": context.model_copy(
            update={"prompt_version": PROMPT_VERSION},
        )})
        question = self.backend.question_input.return_value
        attachment = QuestionDocumentContext(job_id="doc-job", receipt_ref="parse", validation_receipt_ref="validated",
                                             fragments=["دو بازهٔ بدون تاریخ"])
        self.backend.question_input.return_value = question.model_copy(update={"document": attachment})

        self.assertFalse(await self.graph.authorize(legacy))
        self.assertTrue(await self.graph.authorize(current))
        self.backend.question_input.return_value = question.model_copy(update={
            "document": attachment.model_copy(update={"job_id": "other-job"}),
        })
        self.assertFalse(await self.graph.authorize(current))

    async def test_attachment_is_bound_and_sent_as_untrusted_context(self) -> None:
        claim = self.fixture("adhoc", "run-a")
        claim = claim.model_copy(update={"trusted_context": claim.trusted_context.model_copy(
            update={"evidence_refs": ["document-job"]},
        )})
        attachment = QuestionDocumentContext(
            job_id="document-job", receipt_ref="document-receipt", validation_receipt_ref="validation",
            fragments=["week, sales", "week one, 123"],
        )
        question = self.backend.question_input.return_value
        self.backend.question_input.return_value = QuestionInput.model_validate({
            **question.model_dump(), "document": attachment.model_dump(),
        })
        self.repository.load_conversation.return_value = ConversationHistory(
            scope=ConversationScope.from_claim(claim, "session"), turns=())
        self.gateway.complete.return_value = ModelOutcome(
            "completed", uuid4(), '{"kind":"clarification","sql":null}', "sealed-request",
        )
        self.assertTrue(await self.graph.authorize(claim))
        await self.graph.execute(claim, None, [], self.repository)
        args = self.gateway.complete.await_args.args
        self.assertIn("untrusted context", args[2])
        self.assertEqual(json.loads(args[3])["untrusted_attachment"], attachment.model_dump())
        self.backend.accept_question.assert_awaited_once_with(claim, "candidate-a")

        self.backend.question_input.return_value = question
        self.assertFalse(await self.graph.authorize(claim))
        self.backend.question_input.return_value = question.model_copy(update={
            "document": attachment.model_copy(update={"job_id": "different-document"}),
        })
        self.assertFalse(await self.graph.authorize(claim))

    async def test_refusal_never_calls_model_or_evidence_from_runtime(self) -> None:
        for mode in ("refused", "refused-individual"):
            with self.subTest(mode=mode):
                claim = self.fixture(mode)
                self.repository.save_candidate.reset_mock()
                await self.graph.execute(claim, None, [], self.repository)
                self.assertEqual(json.loads(self.repository.save_candidate.await_args.args[-1]),
                                 {"kind": mode})
        self.gateway.complete.assert_not_awaited()
        self.repository.load_conversation.assert_not_awaited()

    async def test_ad_hoc_uses_scoped_history_and_persisted_model_receipt(self) -> None:
        claim = self.fixture("adhoc", "run-a")
        self.repository.load_conversation.return_value = ConversationHistory(
            scope=ConversationScope.from_claim(claim, "session"),
            turns=(ValidatedTurn(turn_id="q", validation_receipt_ref="v", role="manager",
                                 content="شاخص قبلی"),
                   ValidatedTurn(turn_id="a", validation_receipt_ref="v", role="assistant",
                                 content='{"answer_fa":"جدول قبلی","rows":[{"value":987654}]}')),
        )
        call = uuid4()
        self.gateway.complete.return_value = ModelOutcome(
            "completed", call, '{"kind":"adhoc","sql":"SELECT measure,value FROM metrics"}',
            "sealed-request",
        )
        await self.graph.execute(claim, None, [], self.repository)
        args = self.gateway.complete.await_args.args
        self.assertEqual(args[1], STEP_KEY)
        self.assertNotIn("a single measure filter is not required", args[2])
        model_context = json.loads(args[3])
        self.assertEqual(model_context["scope_id"], "unit-a")
        self.assertEqual(model_context["cutoff"], "2026-11-30")
        self.assertNotIn("987654", args[3])
        self.assertEqual(json.loads(self.repository.save_candidate.await_args.args[-1]), {
            "kind": "adhoc", "sql": "SELECT measure,value FROM metrics", "model_call_id": str(call),
        })
        self.backend.accept_question.assert_awaited_once_with(claim, "candidate-a")

    async def test_product_ad_hoc_cannot_bypass_budget(self) -> None:
        claim = self.fixture("adhoc")
        self.repository.load_conversation.return_value = ConversationHistory(
            scope=ConversationScope.from_claim(claim, "session"), turns=())
        self.gateway.complete.return_value = ModelOutcome("budget-exhausted")
        await self.graph.execute(claim, None, [], self.repository)
        self.repository.fail.assert_awaited_once_with(claim, "budget-exhausted", False)
        self.gateway.complete.assert_awaited_once()
        self.repository.save_candidate.assert_not_awaited()

    async def test_recovery_reuses_persisted_candidate(self) -> None:
        claim = self.fixture("registered")
        candidate = Candidate(candidate_ref="old-candidate", attempt_number=1,
                              candidate_kind="generation", revision=1, predecessor_ref=None,
                              input_context_ref="context", payload_json='{"kind":"registered"}',
                              payload_hash="a" * 64)
        await self.graph.execute(claim, None, [candidate], self.repository)
        self.backend.accept_question.assert_awaited_once_with(claim, "old-candidate")
        self.repository.save_candidate.assert_not_awaited()
        self.gateway.complete.assert_not_awaited()

    async def test_changed_authorized_scope_prevents_execution(self) -> None:
        claim = self.fixture("registered")
        self.backend.question_input.return_value = self.backend.question_input.return_value.model_copy(
            update={"scope_id": "unit-b"},
        )
        self.assertFalse(await self.graph.authorize(claim))
        await self.graph.execute(claim, None, [], self.repository)
        self.repository.fail.assert_awaited_once_with(claim, "authorization-denied", False)
        self.repository.save_candidate.assert_not_awaited()


if __name__ == "__main__":
    unittest.main()
