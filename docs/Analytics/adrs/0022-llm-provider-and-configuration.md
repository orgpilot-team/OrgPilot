# 22. LLM provider and configuration for the evaluation profile

Date: 2026-11-19

## Status

Accepted

## Context

The TA permits any API-accessible language-model provider. The model and version must be declared in documentation. No API key may exist inside the project or repository; only `.env.example` lists variable names. At run time the key is injected as an environment variable and revoked after Demo Day.

The evaluation host has no GPU and only the language-model API is reachable. The Model Gateway already applies token, time, retry, and cost limits (ADR-0008, ADR-0020). A model failure must not stop deterministic calculation or valid canonical JSON (ADR-0009). The TA recommends temperature zero for stable text, and the container is executed twice; generated text must not introduce instability into numbers or discovered signals.

The team has selected a concrete model for the current profile. Operational values below are accepted evaluation-profile defaults; they are bounded so they cannot break the five-minute/day budget or the two-run determinism contract (ADR-0026).

## Decision

The evaluation profile uses the following model configuration:

| Setting | Value | Source |
|---|---|---|
| `LLM_MODEL` | `deepseek/deepseek-v4.1-flash-1017` | Selected for this profile |
| `LLM_BASE_URL` | OpenAI-compatible endpoint of the provider | Injected at run time |
| `LLM_API_KEY` | Provider key | Injected at run time; never stored |
| `temperature` | `0` | TA recommendation for stable text |
| Other generation parameters | Provider and client defaults | Explicitly provisional |
| Model call timeout | 30 seconds hard per-call limit | Accepted evaluation default (ADR-0026) |
| Retry count | At most 2 retries with bounded exponential backoff | Accepted evaluation default (ADR-0026) |
| Fallback content | Deterministic rendering from canonical facts and already accepted authorized analysis; no new causes/cards or unaccepted Writer prose | [ADR-0009, IB-39](0009-publish-manager-reports-independently.md#partial-failure-and-replay-continuation-ib-39) |

The three environment variable names are declared in `.env.example` with no secret values. The provider, model identifier, and version are declared in this ADR and in the deployment documentation.

The Model Gateway is the only model path. It applies the approved token, time, retry, and cost controls to every call and records provider, model, token counts, cost, latency, status, and trace context for each call. Apply the daily budget, provider rates, and reconciliation in the [evaluation contract](../docs/15-implementation-contract.md#3-llm-provider-cost-and-secrets). It does not select scope, calculate numbers, or treat a completion as validated output.

All other generation parameters are defaults for now. They are not accepted architectural values. Implementation may tune them without an ADR change as long as the model identity, environment-variable contract, cost ceiling, and fail-open behavior are preserved.

## Consequences

The professor can run the image with the documented environment variables and no repository secret. The declared model and version satisfy the TA documentation requirement. Temperature zero and a pinned snapshot reduce text variation but do not guarantee identical wording or meaning. ADR-0026 defines semantic and computational determinism.

A provider or API failure or exhausted model budget follows the partial-failure and deterministic fallback policy in ADR-0009 (IB-39). The Runtime records the failure; Backend validates the report before publication and export.

The provisional values must not be reported as final tuned decisions. Any change to the model identity or the environment-variable names requires a new ADR.

## Related requirements

- No API key inside the project or repository; `.env.example` only.
- Model and version declared in documentation.
- Timeout and retry behavior on every model call.
- Model failure must not stop deterministic reports.
- Log input and output token counts for each call.

## Related model elements

- Agent Runtime: Model Gateway
- Agent Runtime: Bounded Agent Orchestrator
- Backend API: Output Validator
- Evaluation deployment entrypoint
