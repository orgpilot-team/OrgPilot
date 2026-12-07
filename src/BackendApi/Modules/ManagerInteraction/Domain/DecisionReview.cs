namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal enum DecisionReviewAction { Confirm, Edit, Reject }
internal enum DecisionReviewStatus { Pending, Confirmed, RevisionRequested, Rejected }
internal enum DecisionMetricComparison { GreaterThan, AtLeast, LessThan, AtMost }

internal sealed record DecisionMetricCriterion(string KpiId, string EntityId, decimal Value,
    DecisionMetricComparison Comparison, string? DefinitionId = null);

// A comparison is part of the reviewed card, not an inference made by the model.
internal sealed record DecisionComparisonPlan(string Method, string KpiId, string EntityId,
    string? DefinitionId = null);

internal sealed record DecisionSuccessCriterion(DecisionMetricCriterion Target, int MeasurementDays,
    DecisionMetricCriterion Guardrail,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    DecisionComparisonPlan? ComparisonPlan = null);

// Only the Output Validator may supply a card for human review. The card hash covers the exact proposed content.
internal sealed record ReviewableDecisionCard(string DecisionId, int CardVersion, string ScopeId, string CardHash,
    string ValidationReceiptRef, string? OwnerId, string? ActionDraft, DateOnly? Deadline, DecisionSuccessCriterion? Criterion);

internal sealed record DecisionReviewCommand(Guid CommandId, int ExpectedCardVersion, string ExpectedCardHash,
    DecisionReviewAction Action, string? EditRequest);

// Trusted proof from the authorization boundary, never a browser or model DTO.
internal sealed record AuthorizedDecisionReview(string DecisionId, string ScopeId, string ActorId,
    DecisionReviewAction Action, string AuthorizationReceiptRef);

internal sealed record DecisionReviewReceipt(DecisionReviewCommand Command, string ActorId,
    string AuthorizationReceiptRef, DateOnly ReviewedOn, DateTimeOffset? RecordedAt = null);

internal sealed record DecisionReviewState(ReviewableDecisionCard Card, DecisionReviewStatus Status,
    DecisionReviewReceipt? Receipt = null);

internal static class DecisionReview
{
    // The caller commits this immutable transition against the reviewed card version. Creating a new
    // card revision and recording actual human execution are separate operations.
    internal static DecisionReviewState Apply(DecisionReviewState current, DecisionReviewCommand command,
        AuthorizedDecisionReview authorization, DateOnly businessDate, DateTimeOffset? recordedAt = null)
    {
        var card = current.Card;
        if (authorization.DecisionId != card.DecisionId || authorization.ScopeId != card.ScopeId ||
            authorization.Action != command.Action || string.IsNullOrWhiteSpace(authorization.ActorId) ||
            string.IsNullOrWhiteSpace(authorization.AuthorizationReceiptRef))
        {
            throw new InvalidOperationException("The review is not authorized for the exact decision and scope.");
        }

        if (card.CardVersion <= 0 || string.IsNullOrWhiteSpace(card.ValidationReceiptRef) ||
            string.IsNullOrWhiteSpace(card.CardHash) || command.CommandId == Guid.Empty ||
            command.ExpectedCardVersion != card.CardVersion || command.ExpectedCardHash != card.CardHash)
        {
            throw new InvalidOperationException("The review does not identify the validated card version.");
        }

        if (current.Receipt is { } prior && prior.Command.CommandId == command.CommandId)
        {
            if (prior.Command != command || prior.ActorId != authorization.ActorId)
            {
                throw new InvalidOperationException("The decision review command was already recorded with different input.");
            }

            return current;
        }

        if (current.Status != DecisionReviewStatus.Pending || current.Receipt is not null)
        {
            throw new InvalidOperationException("The decision card has already been reviewed.");
        }

        var next = command.Action switch
        {
            DecisionReviewAction.Confirm when command.EditRequest is null && IsComplete(card, businessDate) =>
                DecisionReviewStatus.Confirmed,
            DecisionReviewAction.Edit when !string.IsNullOrWhiteSpace(command.EditRequest) =>
                DecisionReviewStatus.RevisionRequested,
            DecisionReviewAction.Reject when command.EditRequest is null => DecisionReviewStatus.Rejected,
            _ => throw new InvalidOperationException("The review cannot be applied to the supplied card and feedback.")
        };
        return current with
        {
            Status = next,
            Receipt = new(command, authorization.ActorId, authorization.AuthorizationReceiptRef, businessDate, recordedAt)
        };
    }

    private static bool IsComplete(ReviewableDecisionCard card, DateOnly businessDate) =>
        !string.IsNullOrWhiteSpace(card.OwnerId) && !string.IsNullOrWhiteSpace(card.ActionDraft) &&
        card.Deadline >= businessDate && card.Criterion is { MeasurementDays: >= 3 and <= 5 } success &&
        HasMetric(success.Target) && HasMetric(success.Guardrail);

    private static bool HasMetric(DecisionMetricCriterion metric) =>
        !string.IsNullOrWhiteSpace(metric.KpiId) && !string.IsNullOrWhiteSpace(metric.EntityId) &&
        Enum.IsDefined(metric.Comparison);
}
