using AzumiFloat.Shared.Logic;
using AzumiFloat.Shared.Models;
using Xunit;

namespace AzumiFloat.Tests;

public sealed class TaskSorterTests
{
    [Fact]
    public void SortIncomplete_FollowsExactPriorityDeadlineNullsCreatedOrder()
    {
        var now = DateTimeOffset.UtcNow;
        var idA = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var idB = Guid.Parse("00000000-0000-0000-0000-000000000002");

        var tasks = new List<TaskDto>
        {
            new() { Id = Guid.NewGuid(), Title = "低优先级 今天", Priority = 1, DeadlineUtc = now.AddHours(2), CreatedAtUtc = now },
            new() { Id = Guid.NewGuid(), Title = "中优先级 无截止", Priority = 2, DeadlineUtc = null, CreatedAtUtc = now },
            new() { Id = Guid.NewGuid(), Title = "中优先级 今天", Priority = 2, DeadlineUtc = now.AddHours(1), CreatedAtUtc = now },
            new() { Id = Guid.NewGuid(), Title = "高优先级 明天", Priority = 3, DeadlineUtc = now.AddDays(1), CreatedAtUtc = now },
            new() { Id = Guid.NewGuid(), Title = "高优先级 已逾期", Priority = 3, DeadlineUtc = now.AddHours(-3), CreatedAtUtc = now },
            new() { Id = idB, Title = "高优先级 同时间后创建", Priority = 3, DeadlineUtc = now.AddHours(4), CreatedAtUtc = now.AddSeconds(10) },
            new() { Id = idA, Title = "高优先级 同时间先创建", Priority = 3, DeadlineUtc = now.AddHours(4), CreatedAtUtc = now.AddSeconds(5) },
            new() { Id = Guid.NewGuid(), Title = "已完成高优", Priority = 3, CompletedAtUtc = now, CreatedAtUtc = now },
            new() { Id = Guid.NewGuid(), Title = "已删除高优", Priority = 3, DeletedAtUtc = now, CreatedAtUtc = now }
        };

        var sorted = TaskSorter.SortIncomplete(tasks).Select(t => t.Title).ToList();

        Assert.Equal(new[]
        {
            "高优先级 已逾期",
            "高优先级 同时间先创建",
            "高优先级 同时间后创建",
            "高优先级 明天",
            "中优先级 今天",
            "中优先级 无截止",
            "低优先级 今天"
        }, sorted);
    }
}
