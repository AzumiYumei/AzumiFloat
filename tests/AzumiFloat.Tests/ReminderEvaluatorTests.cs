using AzumiFloat.Shared.Logic;
using AzumiFloat.Shared.Models;
using Xunit;

namespace AzumiFloat.Tests;

public sealed class ReminderEvaluatorTests
{
    [Fact]
    public void DefaultPolicies_MatchDesignSpec()
    {
        var high = ReminderConfig.ForPriority(TaskPriority.High);
        Assert.Equal(new[] { 1440, 60, 10 }, high.LeadMinutes);
        Assert.Equal(30, high.RepeatOverdueMinutes);

        var med = ReminderConfig.ForPriority(TaskPriority.Medium);
        Assert.Equal(new[] { 60, 10 }, med.LeadMinutes);
        Assert.Equal(120, med.RepeatOverdueMinutes);

        var low = ReminderConfig.ForPriority(TaskPriority.Low);
        Assert.Equal(new[] { 30 }, low.LeadMinutes);
        Assert.Null(low.RepeatOverdueMinutes);
    }

    [Fact]
    public void Evaluate_TriggersLeadDueAndOverdueRepeat()
    {
        var now = DateTimeOffset.UtcNow;
        var task = new TaskDto
        {
            Title = "提交报告",
            Priority = (int)TaskPriority.High,
            DeadlineUtc = now.AddMinutes(9),
            ReminderConfig = ReminderConfig.ForPriority(TaskPriority.High)
        };

        // 1. Lead reminder (10 min)
        var t1 = ReminderEvaluator.Evaluate(task, now);
        Assert.Equal(ReminderTriggerKind.Lead, t1.Kind);
        Assert.Equal(10, t1.LeadMinutes);
        ReminderEvaluator.MarkTriggered(task, t1, now);

        // No duplicate right after
        Assert.Equal(ReminderTriggerKind.None, ReminderEvaluator.Evaluate(task, now.AddSeconds(30)).Kind);

        // 2. Due reminder
        var dueNow = task.DeadlineUtc!.Value.AddMinutes(1);
        var t2 = ReminderEvaluator.Evaluate(task, dueNow);
        Assert.Equal(ReminderTriggerKind.Due, t2.Kind);
        ReminderEvaluator.MarkTriggered(task, t2, dueNow);

        // 3. Overdue repeat after 30 minutes
        Assert.Equal(ReminderTriggerKind.None, ReminderEvaluator.Evaluate(task, dueNow.AddMinutes(10)).Kind);
        var t3 = ReminderEvaluator.Evaluate(task, dueNow.AddMinutes(31));
        Assert.Equal(ReminderTriggerKind.OverdueRepeat, t3.Kind);

        // Disabled globally suppresses repeat
        Assert.Equal(ReminderTriggerKind.None, ReminderEvaluator.Evaluate(task, dueNow.AddMinutes(31), globalRepeatOverdueEnabled: false).Kind);
    }

    [Fact]
    public void Evaluate_RespectsSnooze()
    {
        var now = DateTimeOffset.UtcNow;
        var task = new TaskDto
        {
            Title = "测试延后",
            Priority = (int)TaskPriority.High,
            DeadlineUtc = now.AddMinutes(-5),
            ReminderConfig = new ReminderConfig
            {
                Enabled = true,
                LeadMinutes = new List<int> { 10 },
                RepeatOverdueMinutes = 30,
                SnoozedUntilUtc = now.AddMinutes(10)
            }
        };

        Assert.Equal(ReminderTriggerKind.None, ReminderEvaluator.Evaluate(task, now).Kind);
        Assert.Equal(ReminderTriggerKind.Due, ReminderEvaluator.Evaluate(task, now.AddMinutes(11)).Kind);
    }
}
