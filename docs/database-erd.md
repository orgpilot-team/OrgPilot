# OrgPilot PostgreSQL ERD

The diagrams show the PostgreSQL schema through Stage 3. In the detailed ERDs, `PK` marks a primary key, `FK` marks a foreign key, and `UK` marks a unique column. Multiple `PK` columns in a table form one composite key.

## Full database overview

All 29 product tables and the four EF Core history tables are grouped by schema. An arrow points from the referenced table to the table that holds the foreign key. The dotted configuration link shows version IDs stored in the snapshot's JSON payload.

```mermaid
---
config:
  flowchart:
    nodeSpacing: 15
    rankSpacing: 30
    padding: 8
---
flowchart LR
    subgraph intake_schema["intake"]
        batch["batches"]
        orders["orders"]
        order_events["order_events"]
        tickets["tickets"]
        ticket_events["ticket_events"]
        csat["csat"]
        crm_leads["crm_leads"]
        crm_lead_events["crm_lead_events"]
        web_sessions["web_sessions"]
        mkt_daily["mkt_daily"]
        tasks["tasks"]
        task_events["task_events"]
        staff_availability["staff_availability"]

        batch --> orders & order_events & tickets & ticket_events & csat
        batch --> crm_leads & crm_lead_events & web_sessions & mkt_daily
        batch --> tasks & task_events & staff_availability
    end

    subgraph configuration_schema["configuration"]
        candidate["candidates"] --> approval["approvals"]
    end

    subgraph snapshot_schema["snapshots"]
        snapshot["snapshots"] --> batch_ref["batch_refs"]
    end

    subgraph kpi_schema["kpi"]
        definition["definitions"] --> parity["parity_receipts"]
        definition --> kpi_run["query_runs"] --> point["query_points"]
    end

    subgraph report_schema["report_evidence"]
        daily_result["daily_results"] -->|ResultId| internal_report["internal_reports"]
        daily_result -->|PredecessorId| daily_result
    end

    subgraph workflow_schema["workflow"]
        observation["workflow_observations"]
    end

    subgraph signal_schema["signals"]
        episode["episodes"] --> occurrence["occurrences"] --> recipient["recipients"]
        recipient --> escalation["escalations"] & suppression["suppressions"]
    end

    subgraph foundation_schema["foundation"]
        direction TB
        foundation_history["__EFMigrationsHistory"]
        configuration_history["__ConfigurationMigrationsHistory"]
        snapshot_kpi_history["__SnapshotKpiMigrationsHistory"]
        daily_analytics_history["__DailyAnalyticsMigrationsHistory"]
    end

    batch -->|BatchId| batch_ref
    candidate -.->|pinned version IDs| snapshot
    snapshot --> parity & kpi_run
    snapshot -->|SnapshotId| daily_result
    daily_result --> observation & episode
    kpi_run -->|QueryId| occurrence
    observation -->|WorkflowObservationId| occurrence
    observation -->|CauseReference| occurrence

    classDef result fill:#d8f1e9,stroke:#22796c,color:#0c3832,stroke-width:2px
    class daily_result result
```

`report_evidence.daily_results.SnapshotId` points to `snapshots.snapshots.Id`. `PredecessorId` is a nullable reference to an earlier row in `daily_results`. The workflow observations, signal episodes, and manager reports all point back to the daily result through `ResultId`. The [SQL view inventory](#configuration-and-approvals) is listed with the configuration diagram.

## Stage 3 — workflows, signals, and report evidence

```mermaid
---
config:
  er:
    nodeSpacing: 25
    rankSpacing: 30
    entityPadding: 8
---
erDiagram
    direction TB

    SNAPSHOT["snapshots.snapshots"] {
        varchar(64) Id PK
    }
    KPI_RUN["kpi.query_runs"] {
        varchar(64) Id PK
    }
    DAILY_RESULT["report_evidence.daily_results"] {
        text Id PK
        text SnapshotId FK
        text PredecessorId FK "nullable"
        integer ReportDay
        date Cutoff
        text PolicyVersion
        text ContentHash
    }
    WORKFLOW_OBSERVATION["workflow.workflow_observations"] {
        text ResultId PK, FK
        text ObservationId PK
        text WorkflowId
        integer Stage
        text OwnerId
        numeric MedianHours
        integer WithinSla
        integer Backlog
        jsonb SourceReferences
    }
    SIGNAL_EPISODE["signals.episodes"] {
        text ResultId PK, FK
        text EpisodeId PK
        text OwnerId
        integer OpenedDay
        integer LastObservedDay
        integer EscalationHistory
    }
    SIGNAL_OCCURRENCE["signals.occurrences"] {
        text ResultId PK, FK
        text EpisodeId PK, FK
        text QueryId FK "nullable"
        text WorkflowObservationId FK "nullable"
        text CauseReference FK "nullable"
        text FollowUpId
        date ObservedOn
        text Kind
        numeric Value
    }
    SIGNAL_RECIPIENT["signals.recipients"] {
        text ResultId PK, FK
        text EpisodeId PK, FK
        text ManagerId PK
        integer Status
    }
    SIGNAL_ESCALATION["signals.escalations"] {
        text ResultId PK, FK
        text EpisodeId PK, FK
        text ManagerId PK, FK
        integer Reasons
    }
    SIGNAL_SUPPRESSION["signals.suppressions"] {
        text ResultId PK, FK
        text EpisodeId PK, FK
        text ManagerId PK, FK
        text Reason
    }
    INTERNAL_REPORT["report_evidence.internal_reports"] {
        text ResultId PK, FK
        text ManagerId PK
        text ScopeId
        text OrganizationVersion
        text ReportId UK
        text EvidenceId UK
        jsonb Candidate
        jsonb Evidence
    }

    SNAPSHOT ||..o{ DAILY_RESULT : "pins"
    DAILY_RESULT |o..o{ DAILY_RESULT : "precedes"
    DAILY_RESULT ||--o{ WORKFLOW_OBSERVATION : "observes stages"
    DAILY_RESULT ||--o{ SIGNAL_EPISODE : "tracks episodes"
    DAILY_RESULT ||--o{ INTERNAL_REPORT : "stores reports"
    SIGNAL_EPISODE ||--o| SIGNAL_OCCURRENCE : "has occurrence"
    SIGNAL_OCCURRENCE ||--o{ SIGNAL_RECIPIENT : "has recipients"
    SIGNAL_RECIPIENT ||--o| SIGNAL_ESCALATION : "has escalation"
    SIGNAL_RECIPIENT ||--o| SIGNAL_SUPPRESSION : "has suppression"
    KPI_RUN |o..o{ SIGNAL_OCCURRENCE : "KPI evidence"
    WORKFLOW_OBSERVATION |o..o{ SIGNAL_OCCURRENCE : "workflow evidence"
    WORKFLOW_OBSERVATION |o..o{ SIGNAL_OCCURRENCE : "cause evidence"
```

- A daily result has an optional predecessor. Several replay branches can reuse the same predecessor or snapshot.
- The two workflow references in an occurrence are independent composite foreign keys. Each pairs `ResultId` with either `WorkflowObservationId` or `CauseReference`.
- Recipient status is stored per `(ResultId, EpisodeId, ManagerId)`. Manager and scope identifiers come from pinned organization data. `FollowUpId`, record citations in `SourceReferences`, and document citations in `Candidate` and `Evidence` are application references.

Source migrations [Daily analytics evidence](../src/BackgroundWorker/Persistence/DailyAnalytics/Migrations/20261128150511_DailyAnalyticsEvidence.cs) and [observation dates](../src/BackgroundWorker/Persistence/DailyAnalytics/Migrations/20261128151248_SignalObservationDates.cs).

## Stage 2 — intake batches, snapshots, and KPI results

```mermaid
---
config:
  er:
    nodeSpacing: 25
    rankSpacing: 30
    entityPadding: 8
---
erDiagram
    direction LR

    INTAKE_BATCH["intake.batches"] {
        varchar(64) Id PK
        integer DropDay
        jsonb Payload
    }
    SNAPSHOT["snapshots.snapshots"] {
        varchar(64) Id PK
        integer ReportDay
        jsonb Payload
    }
    SNAPSHOT_BATCH["snapshots.batch_refs"] {
        varchar(64) SnapshotId PK, FK
        integer Ordinal PK
        varchar(64) BatchId FK
    }
    KPI_DEFINITION["kpi.definitions"] {
        varchar(64) Id PK
        text KpiId
        text EntityId
        text Rule
        text Owner
        varchar(64) DictionaryHash
    }
    PARITY_RECEIPT["kpi.parity_receipts"] {
        varchar(64) Id PK
        varchar(64) DefinitionId FK
        varchar(64) SnapshotId FK
        boolean Passed
        integer ReferenceCount
        integer ProductCount
    }
    KPI_RUN["kpi.query_runs"] {
        varchar(64) Id PK
        varchar(64) SnapshotId FK
        varchar(64) DefinitionId FK
        text KpiId
        text ProjectionHash
        text ResultHash
    }
    KPI_POINT["kpi.query_points"] {
        varchar(64) QueryId PK, FK
        integer Ordinal PK
        date Date
        text Dimension
        numeric Value
        text Status
    }

    INTAKE_BATCH ||..o{ SNAPSHOT_BATCH : "is selected by"
    SNAPSHOT ||--o{ SNAPSHOT_BATCH : "orders batches"
    SNAPSHOT ||..o{ PARITY_RECEIPT : "supplies parity input"
    KPI_DEFINITION ||..o{ PARITY_RECEIPT : "receives receipts"
    SNAPSHOT ||..o{ KPI_RUN : "supplies query input"
    KPI_DEFINITION ||..o{ KPI_RUN : "defines queries"
    KPI_RUN ||--o{ KPI_POINT : "records output points"
```

- `snapshots.batch_refs` also has a unique index on `(SnapshotId, BatchId)`. `kpi.query_runs` permits at most one row per `(SnapshotId, DefinitionId)`.
- The batch payload stores drop metadata and issues. The snapshot payload stores the business cutoff and pinned version references. KPI parity receipts and product query runs refer independently to the snapshot and definition.

Source migrations [Intake and KPIs](../src/BackgroundWorker/Persistence/IntakeSnapshotsKpis/Migrations/20261126193000_InitialIntakeAndKpis.cs) and [relational intake and KPIs](../src/BackgroundWorker/Persistence/IntakeSnapshotsKpis/Migrations/20261127194938_RelationalIntakeAndKpis.cs).

## Stage 2 — canonical intake records

Each canonical table has the composite primary key `(BatchId, RecordNumber)` and the common columns `Key`, `EffectiveDate`, `SchemaVersion`, `ArchiveSha256`, and `ArchiveSize`. Business identifiers such as `order_id` and `ticket_id` are used to connect records across batches during processing.

### Orders, support, and CRM

```mermaid
---
config:
  er:
    nodeSpacing: 25
    rankSpacing: 30
    entityPadding: 8
---
erDiagram
    direction LR

    BATCH["intake.batches"] {
        varchar(64) Id PK
    }
    ORDERS["intake.orders"] {
        varchar(64) BatchId PK, FK
        integer RecordNumber PK
        text order_id
    }
    ORDER_EVENTS["intake.order_events"] {
        varchar(64) BatchId PK, FK
        integer RecordNumber PK
        text order_id
        text event
        timestamp at
    }
    TICKETS["intake.tickets"] {
        varchar(64) BatchId PK, FK
        integer RecordNumber PK
        text ticket_id
        text order_id
    }
    TICKET_EVENTS["intake.ticket_events"] {
        varchar(64) BatchId PK, FK
        integer RecordNumber PK
        text ticket_id
        text event
        timestamp at
    }
    CSAT["intake.csat"] {
        varchar(64) BatchId PK, FK
        integer RecordNumber PK
        text ticket_id
        bigint score
    }
    CRM_LEADS["intake.crm_leads"] {
        varchar(64) BatchId PK, FK
        integer RecordNumber PK
        text lead_id
    }
    CRM_EVENTS["intake.crm_lead_events"] {
        varchar(64) BatchId PK, FK
        integer RecordNumber PK
        text lead_id
        text event
        timestamp at
    }

    BATCH ||--o{ ORDERS : "contains"
    BATCH ||--o{ ORDER_EVENTS : "contains"
    BATCH ||--o{ TICKETS : "contains"
    BATCH ||--o{ TICKET_EVENTS : "contains"
    BATCH ||--o{ CSAT : "contains"
    BATCH ||--o{ CRM_LEADS : "contains"
    BATCH ||--o{ CRM_EVENTS : "contains"
```

### Web, marketing, and operations

```mermaid
---
config:
  er:
    nodeSpacing: 25
    rankSpacing: 30
    entityPadding: 8
---
erDiagram
    direction LR

    BATCH["intake.batches"] {
        varchar(64) Id PK
    }
    WEB_SESSIONS["intake.web_sessions"] {
        varchar(64) BatchId PK, FK
        integer RecordNumber PK
        date date
        text channel
        bigint sessions
    }
    MARKETING["intake.mkt_daily"] {
        varchar(64) BatchId PK, FK
        integer RecordNumber PK
        date date
        text source
        bigint spend_toman
    }
    TASKS["intake.tasks"] {
        varchar(64) BatchId PK, FK
        integer RecordNumber PK
        text task_id
        text team_id
        date due_date
    }
    TASK_EVENTS["intake.task_events"] {
        varchar(64) BatchId PK, FK
        integer RecordNumber PK
        text task_id
        text event
        timestamp at
    }
    AVAILABILITY["intake.staff_availability"] {
        varchar(64) BatchId PK, FK
        integer RecordNumber PK
        date date
        text staff_id
        text status
    }

    BATCH ||--o{ WEB_SESSIONS : "contains"
    BATCH ||--o{ MARKETING : "contains"
    BATCH ||--o{ TASKS : "contains"
    BATCH ||--o{ TASK_EVENTS : "contains"
    BATCH ||--o{ AVAILABILITY : "contains"
```

Source migration [Canonical intake tables](../src/BackgroundWorker/Persistence/IntakeSnapshotsKpis/Migrations/RelationalIntakeAndKpis.CanonicalData.cs).

## Configuration and approvals

```mermaid
---
config:
  er:
    nodeSpacing: 25
    rankSpacing: 30
    entityPadding: 8
---
erDiagram
    direction LR

    CANDIDATE["configuration.candidates"] {
        varchar(64) Id PK
        text CommandId UK
        integer Kind
        text Key
        integer SubmittedDay
        integer EffectiveDay
        text ActorId
        text PayloadJson
    }
    APPROVAL["configuration.approvals"] {
        varchar(64) CandidateId PK, FK
        integer ApprovedDay
        text ActorId
        text ValidationReference
    }

    CANDIDATE ||--o| APPROVAL : "receives approval"
```

| SQL view | Source tables |
|---|---|
| `configuration.approved_versions` | `configuration.candidates`, `configuration.approvals` |
| `configuration.approved_report_inputs` | `configuration.candidates`, `configuration.approvals` |
| `kpi.catalog` | `kpi.definitions` |
| `kpi.eligible_versions` | `kpi.definitions`, `kpi.parity_receipts` |

The `foundation` schema holds the four EF Core migration history tables. Each has `MigrationId` as its primary key and a `ProductVersion` column.

Source migrations [Configuration candidates](../src/BackendApi/Modules/Configuration/Persistence/Migrations/20261126200000_ConfigurationCandidates.cs), [configuration metadata](../src/BackendApi/Modules/Configuration/Persistence/Migrations/20261127194941_ConfigurationMetadata.cs), and [approved report inputs](../src/BackendApi/Modules/Configuration/Persistence/Migrations/20261128150327_ApprovedReportInputs.cs).
