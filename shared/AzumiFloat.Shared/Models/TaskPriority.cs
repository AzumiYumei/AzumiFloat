namespace AzumiFloat.Shared.Models;

public enum TaskPriority
{
    Low = 1,
    Medium = 2,
    High = 3
}

public static class TaskPriorityExtensions
{
    public static string ToDisplayName(this TaskPriority priority) => priority switch
    {
        TaskPriority.High => "高",
        TaskPriority.Medium => "中",
        _ => "低"
    };

    public static string ToColorHex(this TaskPriority priority) => priority switch
    {
        TaskPriority.High => "#D47A79",
        TaskPriority.Medium => "#C6A66C",
        _ => "#727D8B"
    };

    public static TaskPriority Next(this TaskPriority priority) => priority switch
    {
        TaskPriority.Low => TaskPriority.Medium,
        TaskPriority.Medium => TaskPriority.High,
        _ => TaskPriority.Low
    };
}
