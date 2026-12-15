"""Day 62 actual job/graph, simulated provider transport only."""
import asyncio, json, os, pathlib, re, subprocess, time, uuid
from decimal import Decimal
import httpx
from graphs.interactive_question import InteractiveQuestionGraph
from graphs.question_backend import QuestionBackend
from jobs.job_runner import JobRunner
from jobs.repository import JobRepository
from model_gateway.gateway import ModelConfig, ModelGateway

async def main():
    root = pathlib.Path(os.environ["RUNNER_TEMP"]) / "day62"
    out = pathlib.Path(os.environ["RUNNER_TEMP"]) / "day62-chat-results"
    oracle = json.loads((root / "oracle.json").read_text())
    assert oracle["count"] == 1 and oracle["value"] is not None, "Expected one persisted KPI observation"
    calls = []
    first_text = "درصد تحویل به موقع سفارش‌ها در تاریخ ۲۰۲۶-۰۹-۲۱ چقدر بود؟"
    followup_text = "نسبت به روز قبل چطور بوده؟"
    conversation_id = "day62-" + uuid.uuid4().hex
    def mock(request):
        body = json.loads(request.content)
        assert request.url.host == "fixture.invalid"
        ctx = json.loads(body["messages"][-1]["content"])
        assert ctx["scope_id"] == "ORG" and ctx["cutoff"] == "2026-09-21"
        assert ctx["reference_date"] == "2026-09-22"
        assert "K_ORG_ONTIME" in json.dumps(ctx["registered_metrics"])
        if not calls:
            assert ctx["question"] == first_text and not ctx["history"]
            sql = ("SELECT measure,period,value,source_query_id FROM metric_history "
                   "WHERE measure = 'K_ORG_ONTIME' AND period = '2026-09-21'")
        else:
            assert len(calls) == 1 and ctx["question"] == followup_text
            history = ctx["history"]
            assert any(turn["role"] == "manager" and turn["content"] == first_text
                       for turn in history), "Original question missing from model history"
            assert any(turn["role"] == "assistant" and turn["content"].strip()
                       for turn in history), "Validated assistant turn missing from model history"
            sql = ("SELECT measure,period,value,source_query_id FROM metric_history "
                   "WHERE measure = 'K_ORG_ONTIME' AND period >= '2026-09-20' "
                   "AND period <= '2026-09-21'")
        calls.append(ctx["question"])
        return httpx.Response(200, json={"choices":[{"message":{"content":json.dumps({"kind":"adhoc","sql":sql})},"finish_reason":"stop"}],
                                        "usage":{"prompt_tokens":250,"completion_tokens":40}})
    repo = JobRepository(os.environ["AGENT_DATABASE_DSN"])
    policy = await repo.policy()
    config = ModelConfig("https://fixture.invalid/v1/chat/completions","fixture-not-secret",
                         "fixture-model",131072,1024,Decimal(0),Decimal(0))
    async with httpx.AsyncClient(base_url="http://127.0.0.1:5080",trust_env=False,timeout=60) as backend:
        async with httpx.AsyncClient(transport=httpx.MockTransport(mock),trust_env=False) as model:
            graph = InteractiveQuestionGraph(QuestionBackend(backend),repo,ModelGateway(repo,config,model),1)
            runner = JobRunner(repo,{"AnswerManagerQuestion":graph.workload()},policy)
            started = time.perf_counter()
            admission = await backend.post("/_day62/submit",json={
                "questionId":"day62-"+uuid.uuid4().hex,"conversationId":conversation_id,
                "text":first_text,
                "scopeId":"ORG","resource":"metrics","mode":"adhoc"})
            admission.raise_for_status()
            job = admission.json()["jobId"]
            admitted = time.perf_counter()
            claim = await repo.claim(("AnswerManagerQuestion",))
            assert claim is not None and claim.job_id == job, "Unexpected job claimed"
            await runner._run_claim(claim,asyncio.Event())
            completed = time.perf_counter()
            response = await backend.get("/_day62/status/"+job)
            response.raise_for_status()
            status = response.json()
            answer = status.get("answer") or {}
            rows = answer.get("rows") or []
            result = {
                "state":status.get("state"),"failure_code":status.get("failureCode"),
                "answer_status":answer.get("answer_status"),
                "provider_mock_calls":len(calls),"actual_provider_calls":0,
                "admission_ms":round((admitted-started)*1000),
                "runtime_ms":round((completed-admitted)*1000),
                "end_to_end_ms":round((time.perf_counter()-started)*1000),
                "numeric_match":any(row.get("value") is not None and Decimal(str(row["value"])) == Decimal(str(oracle["value"])) for row in rows),
                "manager_match":answer.get("manager_id")=="M01",
                "receipt_present":bool(status.get("validationReceiptRef")),
                "replay_executed":False
            }
            (out/"summary.json").write_text(json.dumps(result,indent=2))
            print(json.dumps(result,indent=2),flush=True)
            assert result["state"]=="succeeded" and result["answer_status"]=="answered" and result["numeric_match"] and result["manager_match"] and result["receipt_present"] and len(calls)==1

            # Independent read-only fixture oracle, not part of the model or product request.
            snapshot = admission.json()["snapshotId"]
            assert re.fullmatch(r"[A-Za-z0-9_-]{1,200}", snapshot)
            oracle_sql = (
                "SELECT COALESCE(json_agg(json_build_object('period',period,'value',value)), '[]'::json) "
                "FROM scoped_evidence.metric_history_points "
                f"WHERE snapshot_id='{snapshot}' AND scope_id='ORG' AND measure='K_ORG_ONTIME' "
                "AND period BETWEEN DATE '2026-09-20' AND DATE '2026-09-21' "
                "AND dimension_type = '' AND dimension_value = ''"
            )
            expected_rows = json.loads(subprocess.check_output(
                ["docker", "exec", "day62-chat-db", "psql", "-X", "-qAt", "-v", "ON_ERROR_STOP=1",
                 "-U", "orgpilot_admin", "-d", "orgpilot", "-c", oracle_sql], text=True))
            # Physical history rows use empty strings for the undimensioned series;
            # only the scoped SQL view maps those strings to NULL.
            assert len(expected_rows) == 2 and all(row["value"] is not None for row in expected_rows), (
                "Expected two consecutive persisted KPI observations; found periods: "
                + repr([row["period"] for row in expected_rows]))
            expected = {row["period"]: Decimal(str(row["value"])) for row in expected_rows}
            assert expected["2026-09-21"] == Decimal(str(oracle["value"]))

            followup_started = time.perf_counter()
            admission2 = await backend.post("/_day62/submit", json={
                "questionId": "day62-" + uuid.uuid4().hex, "conversationId": conversation_id,
                "text": followup_text, "scopeId": "ORG", "resource": "metrics", "mode": "adhoc"})
            admission2.raise_for_status()
            assert admission2.json()["snapshotId"] == snapshot
            job2 = admission2.json()["jobId"]
            assert job2 != job
            claim2 = await repo.claim(("AnswerManagerQuestion",))
            assert claim2 is not None and claim2.job_id == job2
            await runner._run_claim(claim2, asyncio.Event())
            response2 = await backend.get("/_day62/status/" + job2)
            response2.raise_for_status()
            status2 = response2.json()
            answer2 = status2.get("answer") or {}
            rows2 = answer2.get("rows") or []
            actual = {row.get("period"): Decimal(str(row["value"])) for row in rows2
                      if row.get("value") is not None}
            followup = {
                "state": status2.get("state"), "failure_code": status2.get("failureCode"),
                "answer_status": answer2.get("answer_status"),
                "numeric_match": len(rows2) == 2 and actual == expected,
                "manager_match": answer2.get("manager_id") == "M01",
                "receipt_present": bool(status2.get("validationReceiptRef")),
                "distinct_receipt": status2.get("validationReceiptRef") != status.get("validationReceiptRef"),
                "history_verified": len(calls) == 2,
                "provider_mock_calls": len(calls), "actual_provider_calls": 0,
                "end_to_end_ms": round((time.perf_counter() - followup_started) * 1000),
            }
            (out / "followup-summary.json").write_text(json.dumps(followup, indent=2))
            print(json.dumps(followup, indent=2), flush=True)
            assert (followup["state"] == "succeeded" and followup["answer_status"] == "answered"
                    and followup["numeric_match"] and followup["manager_match"]
                    and followup["receipt_present"] and followup["distinct_receipt"]
                    and followup["history_verified"])

asyncio.run(main())
