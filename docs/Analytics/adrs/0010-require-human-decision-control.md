# 10. Require human control of decisions and actions

Date: 2026-11-14

## Status

Accepted

## Context

OrgPilot can identify conditions and propose options. An automated organization action could create operational or governance risk.

## Decision

OrgPilot creates suggestions and drafts. A human manager makes the decision and sends or executes the action. The system does not send a message, move staff, or execute an organization action.

The system proposes a success criterion on the decision card and the manager confirms it. The criterion contains a target KPI and target value (preferably return below the `warn` threshold or reach the dictionary `target`, not an arbitrary percentage), a measurement window of 3–5 days, and a guardrail KPI with its limit; "10% improvement" is only a fallback default. Follow-up results state the method (workload normalization or comparable case without the decision), assumptions, confidence, and confounding factors. If the effect cannot be isolated, the Persian result states «اثر قابل جدا کردن نیست», not "no effect". Exported effect direction is `improved`, `worsened`, `no_change`, or `too_early`; a guardrail breach is itself a business signal.

## Consequences

Decision cards need explicit confirmation before they enter the decision record. Decision and Follow-Up records decisions and observed results but does not execute the decision.

The [2026-12-05 amendment](#decision-authority-and-execution-follow-up) resolves the MVP approval authority and evidence-of-execution policy tracked in `ISSUE-V3-05`.

## Amendment (2026-12-05)

### Decision authority and execution follow-up

Accepted for the MVP. The Backend resolves the affected organizational scopes from the validated decision and the applicable organization hierarchy when it checks confirmation authority, including when another unit submitted the proposal.

| Effect of the decision | Authorized confirmer |
|---|---|
| Confined to one unit, including one or more of its teams | Unit Manager responsible for the affected unit |
| Across multiple units or at organization scope | Senior Manager for the affected organization |

The confirming manager schedules the execution tasks as part of confirmation, setting the responsible assignee and due time for each task. The Backend stores the confirmed decision and linked task plan together in PostgreSQL. A task can record a prerequisite when another task must finish first. Each authorized assignee reports progress on their assigned work. The decision history records who made each change and when. The system tracks this work while people carry out the organizational actions.

Actual execution is recorded by the responsible authorized assignee with the actual execution time and a supporting reference when available, such as the updated shift schedule. The record itself identifies the reporting actor and submission time. A scheduled task can become overdue while waiting for actual execution. The [effect evaluation window](0015-decision-effect-evaluator.md#decision) starts from the recorded effective execution time of the action being evaluated. For a decision carried out in several tasks, this is when the action relevant to the confirmed success criterion took effect.

The [Home worklists](../docs/09-web-application-components.md#home) show authorized progress, overdue tasks and the responsible assignee. The Senior Manager can follow the linked tasks for authorized cross-unit and organization-wide decisions. The assigned-task view is available to Senior Managers, Unit Managers, and Team Supervisors for their own authorized assignments. The [runtime flow](../docs/05-runtime-flows.md#decision-execution-follow-up-flow) defines the handoff to effect evaluation and reporting.

## Interim signal disposition policy (2026-12-06)

For the interim policy, only the authorized Senior Manager for the signal's organization may issue `CloseSignal` or `ReferSignal`. Decision and Follow-Up records the manager's action against the signal episode. Closing records that human follow-up has ended. Referring records a follow-up recipient who is already authorized for the signal's scope. The [Signal Engine](0017-signal-episode-contract.md#decision) continues to determine the episode owner and recipient status. A referral leaves the assigned owner responsible for the signal, and closing follow-up leaves future detection and escalation governed by the signal rules.

The [final disposition policy](../docs/08-risks-and-open-issues.md#open-decisions) remains open for review of delegation, eligible referral recipients and conditions for transferring ownership.

## Related requirements

- OrgPilot can propose a decision, but a human manager must confirm it.
- OrgPilot must not send or execute an organization action.
- Decision Effect evaluation must follow ADR-0015 without changing the output contract.
