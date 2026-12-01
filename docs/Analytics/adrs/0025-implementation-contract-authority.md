# 25. Implementation contract from TA clarifications is authoritative

Date: 2026-11-19

## Status

Accepted

## Context

The project brief contains several values that were later corrected by the instructor Q&A (`ta.txt`): the per-day time budget (15 vs 5 minutes), the KPI parity tolerance (zero vs ±1%), and the treatment of signals created by late-arrival recomputation. Leaving both versions active would let an implementer follow the wrong one and fail acceptance.

## Decision

`docs/15-implementation-contract.md` is the authoritative implementation contract for accepted instructor clarifications and Project Lead-confirmed evaluation requirements. It wins over older brief statements where they disagree. Specifically:

- **5 minutes** maximum processing per day, not 15.
- **USD 5 per evaluation day**, as confirmed by the Project Lead. Apply the [cost calculation and reconciliation rules](../docs/15-implementation-contract.md#3-llm-provider-cost-and-secrets).
- **±1%** KPI parity tolerance; "zero tolerance" applies only to matching report-text numbers to JSON `value`/`query_id` pairs.
- A late-arrival recomputation that creates a genuine signal publishes it that same morning; the data issue itself is never a business signal.
- All other TA rules (dedup keys, missing-file cadence, abandoned leads, direction-based R5, workflow stage owners, Q03 `U_SAL` target, `data_unavailable` vs `refused_out_of_scope`, decision-effect confounders and success metrics) are captured verbatim in the contract.

The brief was updated to remove the contradictions. Gaps `ISSUE-V3-02`, `DOC-GAP-V3-04`, and `ISSUE-V3-09` are closed for the Evaluation profile by this contract. `ISSUE-V3-01` remains open only for the access projection matrix entries required by `docs/04-security-and-trust.md`.

The Project Lead confirmed the evaluation chronology, existing input and output contracts, and noninteractive delivery. The [implementation contract](../docs/15-implementation-contract.md#4-docker-entrypoint-and-paths) records these requirements. Preserve the existing single Docker build and run, resource, reference KPI, and output requirements.

## Consequences

- One source of truth for implementation values; acceptance tests cite the contract.
- Documentation conflicts are resolved rather than averaged.
- Any future instructor clarification requires a new ADR and a contract update.

## Related

- `docs/15-implementation-contract.md`, ADR-0002, ADR-0008, ADR-0016, ADR-0021, ADR-0022
