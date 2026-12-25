using AzumiFloat.Shared.Models;

namespace AzumiFloat.Shared.Logic;

/// <summary>
/// Deterministic task sorter matching the canonical SQL order:
/// priority DESC, deadline IS NULL ASC, deadline ASC, created_at ASC, id ASC
/// </summary>
public sealed class TaskSorter : IComparer<TaskDto>
{
    public static readonly TaskSorter Instance = new();

    public int Compare(TaskDto? x, TaskDto? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return 1;
        if (y is null) return -1;

        // 1. priority DESC
        var priorityCmp = y.Priority.CompareTo(x.Priority);
        if (priorityCmp != 0) return priorityCmp;

        // 2. deadline IS NULL ASC (items with deadline come before nulls)
        var xHasDeadline = x.DeadlineUtc.HasValue;
        var yHasDeadline = y.DeadlineUtc.HasValue;
        if (xHasDeadline != yHasDeadline)
        {
            return xHasDeadline ? -1 : 1;
        }

        // 3. deadline ASC
        if (xHasDeadline && yHasDeadline)
        {
            var deadlineCmp = x.DeadlineUtc!.Value.CompareTo(y.DeadlineUtc!.Value);
            if (deadlineCmp != 0) return deadlineCmp;
        }

        // 4. created_at ASC
        var createdCmp = x.CreatedAtUtc.CompareTo(y.CreatedAtUtc);
        if (createdCmp != 0) return createdCmp;

        // 5. id ASC
        return x.Id.CompareTo(y.Id);
    }

    public static List<TaskDto> SortIncomplete(IEnumerable<TaskDto> tasks) =>
        tasks.Where(t => !t.IsDeleted && !t.IsCompleted)
             .OrderBy(t => t, Instance)
             .ToList();

    public static List<TaskDto> SortCompleted(IEnumerable<TaskDto> tasks) =>
        tasks.Where(t => !t.IsDeleted && t.IsCompleted)
             .OrderByDescending(t => t.CompletedAtUtc)
             .ThenBy(t => t, Instance)
             .ToList();
}
