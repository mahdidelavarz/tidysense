using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TidySense.Common.Events;
using TidySense.Data;

namespace TidySense.Services;

/// <summary>
/// What a Task's event history says about it. Carry count and review acknowledgement are
/// derived here and never stored on the Task.
/// </summary>
internal sealed record TaskSignals(
    int CarryCount,
    DateTimeOffset? LastKeptAt,
    bool KeptSinceLastCarry,
    bool IndividuallyRescheduled)
{
    public static readonly TaskSignals None = new(0, null, false, false);
}

internal static class TaskHistory
{
    private static readonly string[] EventTypes =
        [TaskEventTypes.TaskCarried, TaskEventTypes.TaskReviewKept, TaskEventTypes.TaskUpdated, TaskEventTypes.TaskCarryUndone];

    public static async Task<IReadOnlyDictionary<Guid, TaskSignals>> LoadAsync(AppDbContext db,
        Guid userId, IReadOnlyCollection<Guid> taskIds, CancellationToken cancellationToken)
    {
        if (taskIds.Count == 0) return new Dictionary<Guid, TaskSignals>();
        var events = await db.DomainEvents.AsNoTracking()
            .Where(x => x.UserId == userId && x.AggregateType == "Task" &&
                taskIds.Contains(x.AggregateId) && EventTypes.Contains(x.EventType))
            .Select(x => new { x.EventId, x.AggregateId, x.EventType, x.OccurredAt, x.PayloadJson, x.CausationId, x.ReconcileSessionId, x.AggregateVersion })
            .ToListAsync(cancellationToken);
        // A Carry taken back with «بازگردان» (027 §6) never happened as far as the evidence is concerned.
        var undone = events.Where(x => x.EventType == TaskEventTypes.TaskCarryUndone && x.CausationId != null)
            .Select(x => x.CausationId!.Value).ToHashSet();
        events = events.Where(x => x.EventType != TaskEventTypes.TaskCarryUndone && !undone.Contains(x.EventId)).ToList();
        return events.GroupBy(x => x.AggregateId).ToDictionary(group => group.Key, group =>
        {
            var carryCount = 0;
            // Aggregate versions order decisions even when commands share a timestamp.
            long? lastCarryVersion = null, lastReviewVersion = null, lastKeepVersion = null;
            DateTimeOffset? lastKeptAt = null;
            var rescheduled = false;
            foreach (var item in group)
            {
                using var payload = JsonDocument.Parse(item.PayloadJson);
                var root = payload.RootElement;
                switch (item.EventType)
                {
                    case TaskEventTypes.TaskCarried:
                        if (root.GetProperty("wasDue").GetBoolean()) carryCount++;
                        if (root.GetProperty("scope").GetString() == TaskCarryScopes.Task) rescheduled = true;
                        if (lastCarryVersion is null || item.AggregateVersion > lastCarryVersion)
                            lastCarryVersion = item.AggregateVersion;
                        // A reschedule made in Reconcile is itself a review decision.
                        if (item.ReconcileSessionId is not null &&
                            (lastReviewVersion is null || item.AggregateVersion > lastReviewVersion))
                            lastReviewVersion = item.AggregateVersion;
                        break;
                    case TaskEventTypes.TaskReviewKept:
                        if (lastReviewVersion is null || item.AggregateVersion > lastReviewVersion)
                            lastReviewVersion = item.AggregateVersion;
                        if (lastKeepVersion is null || item.AggregateVersion > lastKeepVersion)
                        {
                            lastKeepVersion = item.AggregateVersion;
                            lastKeptAt = item.OccurredAt;
                        }
                        break;
                    default:
                        if (root.GetProperty("changedFields").EnumerateArray()
                            .Any(field => field.GetString() == "plannedDate")) rescheduled = true;
                        break;
                }
            }
            return new TaskSignals(carryCount, lastKeptAt,
                lastReviewVersion is not null && (lastCarryVersion is null || lastReviewVersion >= lastCarryVersion),
                rescheduled);
        });
    }
}
