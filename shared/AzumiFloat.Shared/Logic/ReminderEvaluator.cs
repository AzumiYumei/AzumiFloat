using AzumiFloat.Shared.Models;

namespace AzumiFloat.Shared.Logic;

public enum ReminderTriggerKind
{
    None = 0,
    Lead = 1,
    Due = 2,
    OverdueRepeat = 3
}

public sealed record ReminderTrigger(
    ReminderTriggerKind Kind,
    int? LeadMinutes,
    string Summary);

public enum DeadlineUrgency
{
    None = 0,
    Normal = 1,
    DueSoon = 2,
    Overdue = 3
}

public static class ReminderEvaluator
{
    /// <summary>
    /// Evaluates whether a reminder should fire for the given task at <paramref name="nowUtc"/>.
    /// Does not mutate the task; caller updates FiredLeadMinutes / DueReminderFired / LastRemindedAtUtc upon delivery.
    /// </summary>
    public static ReminderTrigger Evaluate(
        TaskDto task,
        DateTimeOffset nowUtc,
        bool globalRepeatOverdueEnabled = true,
        bool isStartupCheck = false)
    {
        if (task.IsDeleted || task.IsCompleted || !task.DeadlineUtc.HasValue)
        {
            return new ReminderTrigger(ReminderTriggerKind.None, null, string.Empty);
        }

        var config = task.ReminderConfig ?? ReminderConfig.ForPriority(task.PriorityEnum);
        if (!config.Enabled)
        {
            return new ReminderTrigger(ReminderTriggerKind.None, null, string.Empty);
        }

        if (config.SnoozedUntilUtc.HasValue && nowUtc < config.SnoozedUntilUtc.Value)
        {
            return new ReminderTrigger(ReminderTriggerKind.None, null, string.Empty);
        }

        var deadline = task.DeadlineUtc.Value;
        var remaining = deadline - nowUtc;

        // Overdue
        if (remaining <= TimeSpan.Zero)
        {
            var overdueSpan = -remaining;
            if (!config.DueReminderFired)
            {
                var summary = overdueSpan.TotalMinutes < 1
                    ? "任务已到期"
                    : $"已逾期 {FormatDuration(overdueSpan)}";
                return new ReminderTrigger(ReminderTriggerKind.Due, 0, summary);
            }

            if (globalRepeatOverdueEnabled && config.RepeatOverdueMinutes is > 0)
            {
                var repeatInterval = TimeSpan.FromMinutes(config.RepeatOverdueMinutes.Value);
                if (isStartupCheck || !config.LastRemindedAtUtc.HasValue || (nowUtc - config.LastRemindedAtUtc.Value) >= repeatInterval)
                {
                    return new ReminderTrigger(
                        ReminderTriggerKind.OverdueRepeat,
                        null,
                        $"已逾期 {FormatDuration(overdueSpan)}");
                }
            }

            return new ReminderTrigger(ReminderTriggerKind.None, null, string.Empty);
        }

        // Upcoming lead reminders: check from smallest lead time to largest so we fire the most urgent milestone
        var firedSet = config.FiredLeadMinutes ?? new List<int>();
        foreach (var lead in config.LeadMinutes.Where(m => m > 0).Distinct().OrderBy(m => m))
        {
            if (remaining <= TimeSpan.FromMinutes(lead) && !firedSet.Contains(lead))
            {
                return new ReminderTrigger(
                    ReminderTriggerKind.Lead,
                    lead,
                    $"距离截止还有 {FormatDuration(remaining)}");
            }
        }

        return new ReminderTrigger(ReminderTriggerKind.None, null, string.Empty);
    }

    public static void MarkTriggered(TaskDto task, ReminderTrigger trigger, DateTimeOffset nowUtc)
    {
        var config = task.ReminderConfig ?? ReminderConfig.ForPriority(task.PriorityEnum);
        switch (trigger.Kind)
        {
            case ReminderTriggerKind.Lead when trigger.LeadMinutes.HasValue:
                // Mark this lead and any larger lead milestones as fired so older ones don't spam later
                foreach (var lead in config.LeadMinutes.Where(m => m >= trigger.LeadMinutes.Value))
                {
                    if (!config.FiredLeadMinutes.Contains(lead))
                    {
                        config.FiredLeadMinutes.Add(lead);
                    }
                }
                config.LastRemindedAtUtc = nowUtc;
                break;

            case ReminderTriggerKind.Due:
                config.DueReminderFired = true;
                config.LastRemindedAtUtc = nowUtc;
                break;

            case ReminderTriggerKind.OverdueRepeat:
                config.LastRemindedAtUtc = nowUtc;
                break;
        }
        task.ReminderConfig = config;
    }

    public static DeadlineUrgency GetUrgency(TaskDto task, DateTimeOffset nowUtc)
    {
        if (!task.DeadlineUtc.HasValue) return DeadlineUrgency.None;
        if (task.IsCompleted || task.IsDeleted) return DeadlineUrgency.Normal;

        var remaining = task.DeadlineUtc.Value - nowUtc;
        if (remaining <= TimeSpan.Zero) return DeadlineUrgency.Overdue;
        if (remaining <= TimeSpan.FromHours(2)) return DeadlineUrgency.DueSoon;
        return DeadlineUrgency.Normal;
    }

    public static string FormatDeadline(DateTimeOffset? deadlineUtc, DateTimeOffset nowUtc, TimeZoneInfo? localTimeZone = null)
    {
        if (!deadlineUtc.HasValue) return "无截止时间";

        var tz = localTimeZone ?? TimeZoneInfo.Local;
        var localDeadline = TimeZoneInfo.ConvertTime(deadlineUtc.Value, tz);
        var localNow = TimeZoneInfo.ConvertTime(nowUtc, tz);

        var remaining = deadlineUtc.Value - nowUtc;
        if (remaining < TimeSpan.Zero)
        {
            return $"已逾期 {FormatDuration(-remaining)}";
        }

        if (localDeadline.Date == localNow.Date)
        {
            return $"今天 {localDeadline:HH:mm}";
        }

        if (localDeadline.Date == localNow.Date.AddDays(1))
        {
            return $"明天 {localDeadline:HH:mm}";
        }

        if (localDeadline.Year == localNow.Year)
        {
            return $"{localDeadline:MM/dd HH:mm}";
        }

        return $"{localDeadline:yyyy/MM/dd HH:mm}";
    }

    public static string FormatDuration(TimeSpan span)
    {
        if (span.TotalMinutes < 1) return "不到 1 分钟";
        if (span.TotalHours < 1) return $"{Math.Max(1, (int)Math.Round(span.TotalMinutes))} 分钟";
        if (span.TotalDays < 1)
        {
            var hours = (int)span.TotalHours;
            var mins = span.Minutes;
            return mins == 0 ? $"{hours} 小时" : $"{hours} 小时 {mins} 分";
        }
        var days = (int)span.TotalDays;
        var remHours = span.Hours;
        return remHours == 0 ? $"{days} 天" : $"{days} 天 {remHours} 小时";
    }
}
