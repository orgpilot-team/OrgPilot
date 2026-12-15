"""Day 62 actual job/graph, simulated provider transport only."""
import asyncio, json, os, pathlib, time, uuid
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
    def mock(request):
        body = json.loads(request.content)
        assert request.url.host == "fixture.invalid"
        ctx = json.loads(body["messages"][-1]["content"])
        assert ctx["scope_id"] == "ORG" and ctx["cutoff"] == "2026-09-21"
        assert ctx["reference_date"] == "2026-09-22"
        assert "K_ORG_ONTIME" in json.dumps(ctx["registered_metrics"])
        sql = ("SELECT measure,period,value,source_query_id FROM metric_history "
               "WHERE measure = 'K_ORG_ONTIME' AND period = '2026-09-21'")
        calls.append(1)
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
                "questionId":"day62-"+uuid.uuid4().hex,"conversationId":"day62-"+uuid.uuid4().hex,
                "text":"درصد تحویل به موقع سفارش‌ها در تاریخ ۲۰۲۶-۰۹-۲۱ چقدر بود؟",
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

asyncio.run(main())
