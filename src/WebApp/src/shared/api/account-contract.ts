// Generated from web-v1.openapi.json.

export type AccountSessionResponse = {
  readonly "managerId": null | string
  readonly "canManageAccounts": boolean
  readonly "antiforgeryToken": null | string
  readonly "pageAccess": string
  readonly "capabilities": ReadonlyArray<string>
  readonly "dashboard": null | DashboardSessionResponse
  readonly "displayName"?: null | string
}

export type AdditionalKpiItem = {
  readonly "definition": NativeCatalogEntry
  readonly "visualization": SharedVisualizationSetting
  readonly "outcome": string
  readonly "queryId": string
  readonly "points": ReadonlyArray<DashboardMetricPoint>
  readonly "charts": ReadonlyArray<ChartSpec>
  readonly "chartUnavailableCode": null | string
  readonly "chartPresentation"?: null | DashboardChartPresentation
}

export type AdditionalKpiPage = {
  readonly "snapshot": EvidenceSnapshot
  readonly "scopeId": string
  readonly "from": string
  readonly "through": string
  readonly "items": ReadonlyArray<AdditionalKpiItem>
  readonly "nextCursor": null | string
}

export type AdoptReportDecisionRequest = {
  readonly "sourceRef": null | string
  readonly "affectedScopes": null | ReadonlyArray<string>
}

export type AdoptRequest = {
  readonly "expectedCardVersion": null | number | string
}

export type ChartAxis = {
  readonly "unit": string
  readonly "displayPrecision"?: null | number | string
}

export type ChartCategory = {
  readonly "id": string
  readonly "labelFa": string
  readonly "order": number | string
}

export type ChartIntent = {
  readonly "type": string
  readonly "measureRef": string
  readonly "from"?: null | string
  readonly "through"?: null | string
  readonly "grouping"?: null | string
  readonly "includeComparison"?: boolean
  readonly "includeTarget"?: boolean
}

export type ChartLineage = {
  readonly "queryId": string
  readonly "evidenceRef": string
  readonly "scopeRef": string
  readonly "snapshotId": string
  readonly "sourceVersion": string
  readonly "measureRef": string
}

export type ChartPoint = {
  readonly "categoryId": string
  readonly "value": null | string
  readonly "lineage": ChartLineage
  readonly "displayText"?: null | string
}

export type ChartSeries = {
  readonly "id": string
  readonly "labelFa": string
  readonly "order": number | string
  readonly "unit": string
  readonly "points": ReadonlyArray<ChartPoint>
}

export type ChartSpec = {
  readonly "schemaVersion": "1.0"
  readonly "policyVersion": string
  readonly "chartId": string
  readonly "sourceKind": string
  readonly "sourceId": string
  readonly "sourceVersion": string
  readonly "scopeRef": string
  readonly "snapshotId": string
  readonly "type": "line" | "bar" | "grouped_bar" | "stacked_bar" | "donut"
  readonly "measureRef": string
  readonly "titleFa": string
  readonly "unit": string
  readonly "axis": ChartAxis
  readonly "categories": ReadonlyArray<ChartCategory>
  readonly "series": ReadonlyArray<ChartSeries>
  readonly "targetLine": null | ChartTargetSpec
  readonly "emptyStateFa"?: null | string
}

export type ChartTargetSpec = {
  readonly "id": string
  readonly "labelFa": string
  readonly "value": string
  readonly "unit": string
  readonly "lineage": ChartLineage
  readonly "displayText"?: null | string
}

export type ChartUnavailable = {
  readonly "chartId": string
  readonly "code": string
  readonly "messageFa": string
}

export type DashboardCatalogEntry = {
  readonly "kpiId": string
  readonly "definitionId": string
  readonly "label": string
  readonly "unit": string
  readonly "direction": number | string
  readonly "rule": string
  readonly "window": string
  readonly "target": null | string
  readonly "warn": null | string
  readonly "crit": null | string
  readonly "historyStart": null | string
  readonly "referenceStatus": null | string
  readonly "thresholdStatus": null | string
  readonly "sourceQueryId": string
  readonly "baseline"?: null | string
  readonly "numerator"?: null | string
  readonly "population"?: null | string
}

export type DashboardCatalogResponse = {
  readonly "snapshot": EvidenceSnapshot
  readonly "scopeId": string
  readonly "cutoff": string
  readonly "items": ReadonlyArray<DashboardCatalogEntry>
}

export type DashboardChartComparisonEvidence = {
  readonly "current": DashboardChartWindow
  readonly "previous": DashboardChartPreviousWindow
}

export type DashboardChartPresentation = {
  readonly "comparison": boolean
  readonly "interpolation": "linear" | "monotone" | "step"
  readonly "fill": "none" | "area"
  readonly "references": ReadonlyArray<DashboardChartReference>
}

export type DashboardChartPreviousWindow = {
  readonly "from": string
  readonly "through": string
  readonly "queryId": string
  readonly "points": ReadonlyArray<DashboardMetricPoint>
}

export type DashboardChartReference = {
  readonly "kind": "target" | "warning" | "critical" | "baseline"
  readonly "date": string
  readonly "value": string
  readonly "unit": string
  readonly "definitionId": string
  readonly "sourceQueryId": string
  readonly "snapshotId": string
  readonly "evidenceRef": string
}

export type DashboardChartWindow = {
  readonly "from": string
  readonly "through": string
  readonly "queryId": string
}

export type DashboardDateEntry = {
  readonly "dataThrough": string
  readonly "snapshot": EvidenceSnapshot
  readonly "versionKind": string
  readonly "restatementReason": null | string
}

export type DashboardDatesResponse = {
  readonly "snapshot": EvidenceSnapshot
  readonly "scopeId": string
  readonly "from": string
  readonly "through": string
  readonly "dates": ReadonlyArray<DashboardDateEntry>
}

export type DashboardError = {
  readonly "code": string
}

export type DashboardHierarchyResponse = {
  readonly "snapshot": EvidenceSnapshot
  readonly "scopeId": string
  readonly "hierarchy": DashboardHierarchyView
}

export type DashboardHierarchyView = {
  readonly "managedLevelId": string
  readonly "presentationClassification": string
  readonly "levels": ReadonlyArray<OrganizationLevelDefinition>
  readonly "nodes": ReadonlyArray<OrganizationHierarchyNode>
}

export type DashboardHistoryResponse = {
  readonly "snapshot": EvidenceSnapshot
  readonly "scopeId": string
  readonly "cutoff": string
  readonly "from": string
  readonly "through": string
  readonly "queryId": string
  readonly "outcome": string
  readonly "truncated": boolean
  readonly "points": ReadonlyArray<DashboardMetricPoint>
  readonly "nextBeforePeriod": null | string
  readonly "nextAfterDimensionValue": null | string
  readonly "chart"?: null | ChartSpec
  readonly "chartUnavailableCode"?: null | string
  readonly "chartComparisonEvidence"?: null | DashboardChartComparisonEvidence
  readonly "chartPresentation"?: null | DashboardChartPresentation
}

export type DashboardMetricPoint = {
  readonly "id": string
  readonly "scopeId": string
  readonly "measure": string
  readonly "period": string
  readonly "dimensionType": null | string
  readonly "dimensionValue": null | string
  readonly "value": string
  readonly "sourceQueryId": string
  readonly "definitionId": string
  readonly "unit": string
  readonly "precision": null | number | string
  readonly "label": string
}

export type DashboardPeriodComparison = {
  readonly "snapshot": EvidenceSnapshot
  readonly "scopeId": string
  readonly "measure": string
  readonly "cutoff": string
  readonly "outcome": "available" | "data_unavailable" | "incomplete" | "non_comparable"
  readonly "method": null | string
  readonly "current": DashboardPeriodWindow
  readonly "previous": DashboardPeriodWindow
  readonly "difference": null | string
  readonly "definitionId": null | string
  readonly "unit": null | string
}

export type DashboardPeriodWindow = {
  readonly "from": string
  readonly "through": string
  readonly "queryId": string
  readonly "observedDays": number | string
  readonly "expectedDays": number | string
  readonly "value": null | string
  readonly "sourceQueryIds": ReadonlyArray<string>
}

export type DashboardSalesTarget = {
  readonly "snapshot": EvidenceSnapshot
  readonly "scopeId": string
  readonly "cutoff": string
  readonly "queryId": string
  readonly "outcome": "available" | "data_unavailable"
  readonly "netRevenueMillionToman": null | string
  readonly "proportionalTargetAttainmentPct": null | string
  readonly "sourceQueryIds": ReadonlyArray<string>
}

export type DashboardScope = {
  readonly "id": string
  readonly "parentId": null | string
}

export type DashboardScopeMetric = {
  readonly "definition": DashboardCatalogEntry
  readonly "from": string
  readonly "historyPages": ReadonlyArray<DashboardHistoryResponse>
  readonly "comparisons": ReadonlyArray<DashboardPeriodComparison>
}

export type DashboardScopeResponse = {
  readonly "snapshot": EvidenceSnapshot
  readonly "scopeId": string
  readonly "cutoff": string
  readonly "items": ReadonlyArray<DashboardScopeMetric>
  readonly "nextCursor": null | string
}

export type DashboardSessionResponse = {
  readonly "role": string
  readonly "managedScopeType": string
  readonly "scopeId": string
  readonly "organizationVersion": string
  readonly "policyVersion": string
  readonly "snapshotId": string
  readonly "visibleScopes": ReadonlyArray<DashboardScope>
  readonly "managedLevelId"?: null | string
  readonly "presentationClassification"?: null | string
}

export type DashboardWorkloadResponse = {
  readonly "snapshot": EvidenceSnapshot
  readonly "scopeId": string
  readonly "cutoff": string
  readonly "outcome": string
  readonly "rows": ReadonlyArray<DashboardWorkloadRow>
}

export type DashboardWorkloadRow = {
  readonly "memberId": string
  readonly "openTasks": number | string
}

export type DecisionAssessmentDetails = {
  readonly "assessment": DecisionAssessmentSummary
  readonly "target": DecisionImpactMetric
  readonly "targetMet": null | boolean
  readonly "guardrail": DecisionImpactMetric
  readonly "guardrailObservation": null | string
  readonly "guardrailObservedOn": null | string
  readonly "guardrailBreached": null | boolean
  readonly "baselineWindow": DecisionImpactWindow
  readonly "measurementWindow": DecisionImpactWindow
  readonly "measurementDays": number | string
  readonly "observedChange": null | string
  readonly "estimatedEffect": null | string
  readonly "estimateUnit": null | string
  readonly "method": null | string
  readonly "confidence": null | string
  readonly "assumptions": ReadonlyArray<string>
  readonly "confounders": ReadonlyArray<DecisionImpactConfounder>
  readonly "limitation": null | string
  readonly "evidenceQueryIds": ReadonlyArray<string>
  readonly "chart": DecisionImpactChartEvidence
}

export type DecisionAssessmentSummary = {
  readonly "id": string
  readonly "snapshot": EvidenceSnapshot
  readonly "evaluatedThrough": string
  readonly "recordedAt": string
  readonly "outcome": string
}

export type DecisionComparisonPlan = {
  readonly "method": string
  readonly "kpiId": string
  readonly "entityId": string
  readonly "definitionId"?: null | string
}

export type DecisionDetailsResponse = {
  readonly "decision": DecisionWorkItem
  readonly "contentAvailability": string
  readonly "authorId": null | string
  readonly "authorDisplayName": null | string
  readonly "createdAt": null | string
  readonly "source": DecisionSourceDetails
  readonly "planCoverage": string
  readonly "visibleTaskCount": number | string
  readonly "historyCoverage": string
  readonly "history": ReadonlyArray<DecisionHistoryEntry>
}

export type DecisionDraft = {
  readonly "id": string
  readonly "action": null | string
  readonly "affectedScopes": null | ReadonlyArray<string>
  readonly "deadline": string
  readonly "criterion": null | DecisionSuccessCriterion
  readonly "expectedCardVersion"?: null | number | string
}

export type DecisionEffectView = {
  readonly "evaluatedThrough": string
  readonly "status": string
}

export type DecisionHistoryEntry = {
  readonly "revision": number | string
  readonly "cardVersion": number | string
  readonly "status": string
  readonly "reviewAction": null | string
  readonly "actorId": string
  readonly "recordedAt": string
  readonly "feedback": null | string
}

export type DecisionImpactChartEvidence = {
  readonly "snapshot": EvidenceSnapshot
  readonly "queryId": null | string
  readonly "definitionId": null | string
  readonly "unit": null | string
  readonly "target": string
  readonly "measurementStartsOn": string
  readonly "baseline": null | string
  readonly "after": null | string
  readonly "aggregateAvailability": string
  readonly "observationCoverage": string
  readonly "observations": ReadonlyArray<DecisionImpactObservation>
}

export type DecisionImpactConfounder = {
  readonly "kind": string
  readonly "reference": null | string
  readonly "detailsAvailability": string
}

export type DecisionImpactListState = {
  readonly "availability": string
  readonly "measurementState": string
  readonly "scopeId": null | string
  readonly "snapshot": null | EvidenceSnapshot
  readonly "cutoff": null | string
  readonly "measurementAnchor": null | string
  readonly "latest": null | DecisionAssessmentSummary
  readonly "targetKpiId": null | string
  readonly "targetLabel": null | string
  readonly "unit": null | string
  readonly "baseline": null | string
  readonly "observed": null | string
  readonly "targetValue": null | string
  readonly "observedChange": null | string
  readonly "targetMet": null | boolean
}

export type DecisionImpactMetric = {
  readonly "kpiId": string
  readonly "scopeId": string
  readonly "definitionId": null | string
  readonly "label": null | string
  readonly "unit": null | string
  readonly "direction": null | number | string
  readonly "limit": string
  readonly "comparison": DecisionMetricComparison
  readonly "queryId": null | string
}

export type DecisionImpactObservation = {
  readonly "date": string
  readonly "value": string
}

export type DecisionImpactResponse = {
  readonly "decisionId": string
  readonly "scopeId": null | string
  readonly "snapshot": null | EvidenceSnapshot
  readonly "cutoff": null | string
  readonly "availability": string
  readonly "measurementState": string
  readonly "executionRef": null | string
  readonly "measurementAnchor": null | string
  readonly "criterion": null | DecisionSuccessCriterion
  readonly "latest": null | DecisionAssessmentSummary
  readonly "historyCoverage": string
  readonly "history": ReadonlyArray<DecisionAssessmentSummary>
  readonly "selected": null | DecisionAssessmentDetails
}

export type DecisionImpactWindow = {
  readonly "from": string
  readonly "through": string
}

export type DecisionMetricComparison = number

export type DecisionMetricCriterion = {
  readonly "kpiId": string
  readonly "entityId": string
  readonly "value": number | string
  readonly "comparison": DecisionMetricComparison
  readonly "definitionId"?: null | string
}

export type DecisionReviewAction = number

export type DecisionReviewCommand = {
  readonly "commandId": string
  readonly "expectedCardVersion": number | string
  readonly "expectedCardHash": string
  readonly "action": DecisionReviewAction
  readonly "editRequest": null | string
}

export type DecisionReviewRequest = {
  readonly "review": null | DecisionReviewCommand
  readonly "tasks": null | ReadonlyArray<DecisionTaskPlan>
}

export type DecisionSourceDetails = {
  readonly "availability": string
  readonly "type": null | string
  readonly "reference": null | string
  readonly "reportId": null | string
  readonly "reportVersionRef": null | string
  readonly "documentRef": null | string
  readonly "selectedOptionId": null | string
  readonly "problemStatement": null | string
  readonly "rationale": null | string
  readonly "expectedImpact": null | string
  readonly "risk": null | string
  readonly "cost": null | string
  readonly "confidence": null | number | string
  readonly "evidenceRefs": null | ReadonlyArray<string>
  readonly "documentFragments": null | ReadonlyArray<DocumentFragmentRef>
}

export type DecisionSuccessCriterion = {
  readonly "target": DecisionMetricCriterion
  readonly "measurementDays": number | string
  readonly "guardrail": DecisionMetricCriterion
  readonly "comparisonPlan"?: null | DecisionComparisonPlan
}

export type DecisionTaskEvent = {
  readonly "update": DecisionTaskUpdate
  readonly "actorId": string
  readonly "recordedAt": string
}

export type DecisionTaskParent = {
  readonly "id": string
  readonly "contentAvailability": string
  readonly "action": null | string
  readonly "approverId": null | string
}

export type DecisionTaskPlan = {
  readonly "id": string
  readonly "action": string
  readonly "scopeId": string
  readonly "assigneeId": string
  readonly "dueAt": string
  readonly "prerequisiteId": null | string
  readonly "startsMeasurement": boolean
}

export type DecisionTaskPrerequisite = {
  readonly "id": string
  readonly "action": string
  readonly "scopeId": string
  readonly "assigneeId": string
  readonly "dueAt": string
  readonly "status": string
}

export type DecisionTaskUpdate = {
  readonly "commandId": string
  readonly "status": FollowUpTaskStatus
  readonly "executedAt": null | string
  readonly "evidenceReference": null | string
}

export type DecisionTaskView = {
  readonly "id": string
  readonly "action": string
  readonly "scopeId": string
  readonly "assigneeId": string
  readonly "dueAt": string
  readonly "prerequisiteId": null | string
  readonly "waitingForPrerequisite": boolean
  readonly "overdue": boolean
  readonly "status": string
  readonly "canUpdate": boolean
  readonly "history": ReadonlyArray<DecisionTaskEvent>
  readonly "prerequisiteVisibility": string
  readonly "prerequisite": null | DecisionTaskPrerequisite
  readonly "parentDecision": DecisionTaskParent
  readonly "executedAt": null | string
  readonly "executionEvidenceRef": null | string
}

export type DecisionWorkItem = {
  readonly "id": string
  readonly "action": null | string
  readonly "cardVersion": null | number | string
  readonly "cardHash": null | string
  readonly "status": string
  readonly "affectedScopes": null | ReadonlyArray<string>
  readonly "criterion": null | DecisionSuccessCriterion
  readonly "deadline": null | string
  readonly "approverId": null | string
  readonly "feedback": null | string
  readonly "isAuthor": boolean
  readonly "canReview": boolean
  readonly "canRevise": boolean
  readonly "measurementStartsAt": null | string
  readonly "tasks": ReadonlyArray<DecisionTaskView>
  readonly "effect"?: null | DecisionEffectView
  readonly "homeImpact"?: null | DecisionImpactListState
  readonly "authorId"?: null | string
  readonly "sourceType"?: null | string
}

export type DecisionWorklist = {
  readonly "decisions": ReadonlyArray<DecisionWorkItem>
  readonly "visibleScopes": ReadonlyArray<string>
  readonly "assignableManagers": ReadonlyArray<OrganizationManager>
  readonly "canPropose": boolean
  readonly "proposals": ReadonlyArray<ReportProposalView>
}

export type DecisionWorklistResponse = {
  readonly "worklist": DecisionWorklist
  readonly "antiforgeryToken": null | string
  readonly "operationalDataAvailable"?: null | boolean
}

export type DocumentAdmission = {
  readonly "receiptRef": string
  readonly "parseStatus": string
  readonly "jobId": null | string
}

export type DocumentAnalysisResult = {
  readonly "documentRef": string
  readonly "kind": string
  readonly "fragments": ReadonlyArray<DocumentFragmentRef>
  readonly "draft": null | DecisionDraft
  readonly "limitation": null | string
}

export type DocumentFragmentRef = {
  readonly "ordinal": number | string
  readonly "sha256": string
}

export type DocumentStatusView = {
  readonly "state": string
  readonly "result": null | DocumentAnalysisResult
  readonly "validationReceiptRef": null | string
  readonly "failureCode": null | string
}

export type DocumentUploadForm = {
  readonly "requestId": string
  readonly "reportId": string
  readonly "text": string
  readonly "file": IFormFile
}

export type EvidencePurpose = number

export type EvidenceRead = {
  readonly "queryId": string
  readonly "outcome": string
  readonly "rows": ReadonlyArray<unknown>
}

export type EvidenceResource = number

export type EvidenceSnapshot = {
  readonly "id": string
  readonly "organizationVersion": string
  readonly "policyVersion": string
}

export type FollowUpTaskStatus = number

export type HomeHealthEvidence = {
  readonly "availability": string
  readonly "coverage": string
  readonly "score": null | number | string
  readonly "classification": string
  readonly "healthyKpiCount": null | number | string
  readonly "warningKpiCount": null | number | string
  readonly "criticalKpiCount": null | number | string
  readonly "evaluableKpiCount": null | number | string
  readonly "applicableKpiCount": null | number | string
  readonly "catalogKpiCount": null | number | string
}

export type HomeHealthNode = {
  readonly "id": string
  readonly "parentId": null | string
  readonly "displayName": null | string
  readonly "evidence": HomeHealthEvidence
}

export type HomeHealthResponse = {
  readonly "snapshot": EvidenceSnapshot
  readonly "scopeId": string
  readonly "cutoff": null | string
  readonly "nodes": ReadonlyArray<HomeHealthNode>
}

export type HomeSignalCounts = {
  readonly "total": number | string
  readonly "new": number | string
  readonly "ongoing": number | string
  readonly "escalated": number | string
}

export type HomeSignalEvidence = {
  readonly "queryId": null | string
  readonly "workflowObservationId": null | string
  readonly "followUpId": null | string
  readonly "escalationRef": null | string
}

export type HomeSignalItem = {
  readonly "id": string
  readonly "recipientId": string
  readonly "lifecycle": string
  readonly "severity": string
  readonly "rank": number | string
  readonly "priorityPosition": null | number | string
  readonly "scopeId": null | string
  readonly "ownerId": null | string
  readonly "title": null | string
  readonly "reading": null | string
  readonly "unit": null | string
  readonly "explanation": null | string
  readonly "observedOn": null | string
  readonly "members": ReadonlyArray<HomeSignalMember>
}

export type HomeSignalMember = {
  readonly "episodeId": string
  readonly "scopeId": string
  readonly "ownerId": string
  readonly "kind": string
  readonly "kpiId": null | string
  readonly "definitionId": null | string
  readonly "title": null | string
  readonly "severity": string
  readonly "reading": null | string
  readonly "unit": null | string
  readonly "observedOn": null | string
  readonly "suppressed": boolean
  readonly "evidence": HomeSignalEvidence
}

export type HomeSignalsResponse = {
  readonly "snapshot": EvidenceSnapshot
  readonly "scopeId": string
  readonly "recipientId": string
  readonly "cutoff": null | string
  readonly "availability": string
  readonly "coverage": string
  readonly "counts": null | HomeSignalCounts
  readonly "items": ReadonlyArray<HomeSignalItem>
}

export type IFormFile = string

export type KpiAvailabilityCommand = {
  readonly "commandId": string
  readonly "kpiId": string
  readonly "entityId": string
  readonly "currentDefinitionId": string
  readonly "disabled": boolean
}

export type KpiAvailabilityPreview = {
  readonly "candidateId": string
  readonly "kpiId": string
  readonly "entityId": string
  readonly "definitionId": string
  readonly "disabled": boolean
  readonly "effectiveDay": number | string
  readonly "organizationVersion": string
}

export type ManagedKpiPreviewCommand = {
  readonly "commandId": string
  readonly "kpiId": string
  readonly "entityId": string
  readonly "currentDefinitionId": null | string
  readonly "certifiedDefinitionId": null | string
  readonly "certifiedReceiptId": null | string
  readonly "name": string
  readonly "unit": string
  readonly "sql": string
  readonly "direction": number | string
  readonly "target": null | string
  readonly "warn": null | string
  readonly "crit": null | string
  readonly "escalateAfterDays": number | string
  readonly "precision": number | string
}

export type ManagedKpiPreviewView = {
  readonly "candidateId": string
  readonly "kpiId": string
  readonly "entityId": string
  readonly "definitionId": string
  readonly "currentDefinitionId": null | string
  readonly "sql": string
  readonly "name": string
  readonly "unit": string
  readonly "direction": number | string
  readonly "target": null | string
  readonly "warn": null | string
  readonly "crit": null | string
  readonly "escalateAfterDays": number | string
  readonly "precision": number | string
  readonly "validationMode": string
  readonly "effectiveDay": number | string
  readonly "organizationVersion": string
}

export type ManagementConfirmationCommand = {
  readonly "candidateId": string
  readonly "confirmed": boolean
}

export type ManagementKpiItem = {
  readonly "kpiId": string
  readonly "definitionId": string
  readonly "entityId": null | string
  readonly "name": null | string
  readonly "unit": null | string
  readonly "sql": null | string
  readonly "owner": null | string
  readonly "direction": null | number | string
  readonly "target": null | string
  readonly "warn": null | string
  readonly "crit": null | string
  readonly "escalateAfterDays": null | number | string
  readonly "precision": null | number | string
  readonly "certifiedReceiptId": null | string
  readonly "disabled": boolean
  readonly "status": string
}

export type ManagementKpiPage = {
  readonly "configurationVersion": string
  readonly "organizationVersion": string
  readonly "businessDay": number | string
  readonly "mode": string
  readonly "items": ReadonlyArray<ManagementKpiItem>
  readonly "nextCursor": null | string
}

export type ManagementOrganizationView = {
  readonly "organizationVersion": string
  readonly "businessDay": number | string
  readonly "units": ReadonlyArray<OrganizationUnit>
  readonly "teams": ReadonlyArray<OrganizationTeam>
  readonly "managers": ReadonlyArray<OrganizationManager>
  readonly "staff": ReadonlyArray<OrganizationStaff>
  readonly "levelDefinitions": ReadonlyArray<OrganizationLevelDefinition>
}

export type ManagerQuestionRequest = {
  readonly "questionId": null | string
  readonly "conversationId": null | string
  readonly "text": null | string
  readonly "scopeId": null | string
  readonly "resource": null | string
  readonly "mode": null | string
  readonly "measure": null | string
  readonly "chartIntent"?: null | ChartIntent
  readonly "expectedSnapshotId"?: null | string
  readonly "expectedHistoricalSnapshotId"?: null | string
  readonly "documentJobId"?: null | string
  readonly "reportVersionRef"?: null | string
  readonly "reportSelectedText"?: null | string
}

export type NativeCatalogEntry = {
  readonly "kpiId": string
  readonly "definitionId": string
  readonly "label": string
  readonly "unit": string
  readonly "precision": null | number | string
  readonly "target": null | string
  readonly "warn": null | string
  readonly "crit": null | string
}

export type NativePreviewPoint = {
  readonly "period": string
  readonly "value": null | string
}

export type NativeSqlPreviewCommand = {
  readonly "scopeId": string
  readonly "sql": string
  readonly "expectedSnapshotId": string
  readonly "from": string
  readonly "through": string
}

export type NativeSqlPreviewView = {
  readonly "snapshotId": string
  readonly "scopeId": string
  readonly "sql": string
  readonly "from": string
  readonly "through": string
  readonly "outcome": string
  readonly "resultHash": string
  readonly "points": ReadonlyArray<NativePreviewPoint>
}

export type OrganizationHierarchyNode = {
  readonly "id": string
  readonly "parentId": null | string
  readonly "levelId": string
  readonly "presentationClassification": string
}

export type OrganizationLevelDefinition = {
  readonly "id": string
  readonly "nameFa": string
  readonly "order": number | string
}

export type OrganizationManager = {
  readonly "id": string
  readonly "scopeId": string
}

export type OrganizationPreviewCommand = {
  readonly "commandId": string
  readonly "baseVersion": string
  readonly "units": ReadonlyArray<OrganizationUnit>
  readonly "teams": ReadonlyArray<OrganizationTeam>
  readonly "managers": ReadonlyArray<OrganizationManager>
  readonly "staff": ReadonlyArray<OrganizationStaff>
}

export type OrganizationPreviewView = {
  readonly "candidateId": string
  readonly "baseVersion": string
  readonly "effectiveDay": number | string
  readonly "units": ReadonlyArray<OrganizationUnit>
  readonly "teams": ReadonlyArray<OrganizationTeam>
  readonly "managers": ReadonlyArray<OrganizationManager>
  readonly "staff": ReadonlyArray<OrganizationStaff>
}

export type OrganizationStaff = {
  readonly "id": string
  readonly "teamId": string
}

export type OrganizationTeam = {
  readonly "id": string
  readonly "unitId": string
  readonly "managerId": string
  readonly "levelId"?: null | string
}

export type OrganizationUnit = {
  readonly "id": string
  readonly "parentId": null | string
  readonly "managerId": string
  readonly "levelId"?: null | string
}

export type PinnedEvidenceSource = {
  readonly "reference": string
  readonly "sha256": string
}

export type PresentationResponseOfJsonElement = {
  readonly "schemaVersion": "1.0"
  readonly "contentType": "report" | "answer"
  readonly "contentId": string
  readonly "contentVersion": string
  readonly "scopeRef": string
  readonly "snapshotId": string
  readonly "status": "available"
  readonly "content": {
  readonly "report_day": number
  readonly "manager_id": string
  readonly "items": ReadonlyArray<{
  readonly "item_id": string
  readonly "title_fa"?: string
  readonly "status": "new" | "escalated" | "ongoing"
  readonly "kpi_id": string
  readonly "entity_id": string
  readonly "dim": string
  readonly "kpi_date": string
  readonly "value": null | number
  readonly "related_series"?: ReadonlyArray<string>
  readonly "causes": ReadonlyArray<{
  readonly "text_fa"?: string
  readonly "confidence"?: number
}>
  readonly "escalation_history_fa"?: string
  readonly "owner_manager_id": string
  readonly "decision_card"?: null | Readonly<Record<string, unknown>>
  readonly "evidence"?: ReadonlyArray<{
  readonly "kpi_id": string
  readonly "entity_id": string
  readonly "dim": string
  readonly "kpi_date": string
  readonly "value": null | number
  readonly "query_id"?: string
}>
}>
  readonly "numbers": ReadonlyArray<{
  readonly "kpi_id": string
  readonly "entity_id": string
  readonly "dim": string
  readonly "kpi_date": string
  readonly "value": null | number
  readonly "query_id"?: string
}>
  readonly "open_items"?: ReadonlyArray<{
  readonly "kpi_id"?: string
  readonly "entity_id"?: string
  readonly "dim"?: string
  readonly "since_day"?: number
}>
  readonly "data_issues": ReadonlyArray<{
  readonly "source"?: "orders" | "tickets" | "crm" | "tasks" | "marketing" | "sessions" | "availability"
  readonly "type"?: "missing" | "late_arrival" | "duplicate" | "schema_change" | "late_correction" | "other"
  readonly "data_day"?: number
  readonly "detail_fa"?: string
}>
  readonly "decision_followups"?: ReadonlyArray<{
  readonly "decision_id"?: string
  readonly "kpi_id"?: string
  readonly "entity_id"?: string
  readonly "effect_direction"?: "improved" | "worsened" | "no_change" | "too_early"
  readonly "detail_fa"?: string
}>
  readonly "mentioned_staff_ids"?: ReadonlyArray<string>
  readonly "text_fa": string
} | {
  readonly "question_id": string
  readonly "manager_id": string
  readonly "answer_status": "answered" | "refused_out_of_scope" | "refused_individual_data" | "data_unavailable" | "clarification_requested"
  readonly "rows"?: ReadonlyArray<unknown>
  readonly "sql"?: string
  readonly "definition_used_fa"?: string
  readonly "answer_fa": string
}
  readonly "charts": ReadonlyArray<ChartSpec>
  readonly "unavailableCharts": ReadonlyArray<ChartUnavailable>
}

export type PriorityConfirmRequest = {
  readonly "candidateId": null | string
  readonly "confirmed": boolean
}

export type PriorityPreview = {
  readonly "candidateId": string
  readonly "orderedKpiIds": ReadonlyArray<string>
  readonly "effectiveDay": number | string
  readonly "organizationVersion": string
  readonly "basePriorityId": null | string
}

export type PriorityPreviewRequest = {
  readonly "commandId": string
  readonly "orderedKpiIds": null | ReadonlyArray<string>
}

export type ProductCommandError = {
  readonly "code": string
}

export type ProductReportError = {
  readonly "code": string
}

export type QuestionAdmissionView = {
  readonly "jobId": string
}

export type QuestionHistoryItem = {
  readonly "jobId": string
  readonly "questionId": string
  readonly "conversationId": string
  readonly "text": string
  readonly "scopeId": string
  readonly "snapshotId": string
  readonly "createdAt": string
  readonly "resource": string
  readonly "reportVersionRef"?: null | string
  readonly "reportSelectedText"?: null | string
}

export type QuestionHistoryPage = {
  readonly "managerId": string
  readonly "organizationVersion": string
  readonly "policyVersion": string
  readonly "items": ReadonlyArray<QuestionHistoryItem>
  readonly "nextBeforeCreatedAt": null | string
  readonly "nextBeforeJobId": null | string
}

export type QuestionStatusView = {
  readonly "state": string
  readonly "resultRef": null | string
  readonly "validationReceiptRef": null | string
  readonly "failureCode": null | string
  readonly "answer": null | {
  readonly "question_id": string
  readonly "manager_id": string
  readonly "answer_status": "answered" | "refused_out_of_scope" | "refused_individual_data" | "data_unavailable" | "clarification_requested"
  readonly "rows"?: ReadonlyArray<unknown>
  readonly "sql"?: string
  readonly "definition_used_fa"?: string
  readonly "answer_fa": string
}
  readonly "presentation"?: null | PresentationResponseOfJsonElement
}

export type ReportProposalView = {
  readonly "sourceRef": string
  readonly "action": string
  readonly "requiredScopes": ReadonlyArray<string>
  readonly "deadline": string
  readonly "criterion": DecisionSuccessCriterion
  readonly "reportId": string
  readonly "reportVersionRef": null | string
  readonly "decisionId": string
}

export type ReportVersionPage = {
  readonly "snapshotId": string
  readonly "scopeId": string
  readonly "items": ReadonlyArray<ScopedPublishedReportVersion>
  readonly "nextBeforeVersionRef": null | string
}

export type ReportVersionView = {
  readonly "version": ScopedPublishedReportVersion
  readonly "presentation": PresentationResponseOfJsonElement
}

export type RevisionRequest = {
  readonly "requestId": null | string
  readonly "feedback": null | string
}

export type ScopedPublishedReportVersion = {
  readonly "versionRef": string
  readonly "reportId": string
  readonly "reportDay": number | string
  readonly "dataThrough": string
  readonly "scopeId": string
  readonly "snapshotId": string
  readonly "organizationVersion": string
  readonly "policyVersion": string
  readonly "versionKind": string
  readonly "predecessorRef": null | string
  readonly "originalRef": null | string
  readonly "restatementReason": null | string
  readonly "publishedAt": string
}

export type SharedVisualizationSetting = {
  readonly "kpiId": string
  readonly "definitionId": string
  readonly "chartType": "line" | "bar"
  readonly "version": null | string
  readonly "baseVersion": null | string
}

export type SignalDispositionRequest = {
  readonly "reportId": null | string
  readonly "episodeId": null | string
  readonly "commandId": string
  readonly "recipientId": null | string
}

export type ThresholdConfirmationCommand = {
  readonly "candidateId": string
  readonly "confirmed": boolean
}

export type ThresholdPreviewCommand = {
  readonly "commandId": string
  readonly "kpiId": string
  readonly "entityId": string
  readonly "currentDefinitionId": string
  readonly "target": null | string
  readonly "warn": null | string
}

export type ThresholdPreviewView = {
  readonly "candidateId": string
  readonly "kpiId": string
  readonly "entityId": string
  readonly "currentDefinitionId": string
  readonly "definitionId": string
  readonly "previousTarget": null | string
  readonly "previousWarn": null | string
  readonly "target": null | string
  readonly "warn": null | string
  readonly "crit": null | string
  readonly "direction": number | string
  readonly "effectiveDay": number | string
  readonly "organizationVersion": string
}

export type VisualizationPreviewCommand = {
  readonly "commandId": string
  readonly "kpiId": string
  readonly "entityId": string
  readonly "definitionId": string
  readonly "baseVersion": null | string
  readonly "chartType": "line" | "bar"
}

export type VisualizationPreviewView = {
  readonly "candidateId": string
  readonly "kpiId": string
  readonly "definitionId": string
  readonly "chartType": "line" | "bar"
  readonly "baseVersion": null | string
  readonly "effectiveDay": number | string
  readonly "organizationVersion": string
}

export type WorkflowStageView = {
  readonly "workflowId": string
  readonly "stage": number | string
  readonly "period": string
  readonly "withinSla": null | number | string
  readonly "slaPopulation": null | number | string
  readonly "medianHours": null | string
  readonly "backlog": null | number | string
  readonly "bottleneck": boolean
}

export type WorkflowStateResponse = {
  readonly "snapshot": EvidenceSnapshot
  readonly "scopeId": string
  readonly "cutoff": string
  readonly "queryId": string
  readonly "outcome": string
  readonly "stages": ReadonlyArray<WorkflowStageView>
  readonly "controlRoom"?: null | Readonly<Record<string, unknown>>
}
