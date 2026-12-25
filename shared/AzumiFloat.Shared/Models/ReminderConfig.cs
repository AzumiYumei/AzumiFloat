using System.Text.Json.Serialization;

namespace AzumiFloat.Shared.Models;

public sealed class ReminderConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("leadMinutes")]
    public List<int> LeadMinutes { get; set; } = new();

    [JsonPropertyName("repeatOverdueMinutes")]
    public int? RepeatOverdueMinutes { get; set; }

    [JsonPropertyName("lastRemindedAtUtc")]
    public DateTimeOffset? LastRemindedAtUtc { get; set; }

    [JsonPropertyName("snoozedUntilUtc")]
    public DateTimeOffset? SnoozedUntilUtc { get; set; }

    /// <summary>
    /// Tracks which lead reminder milestones (in minutes) have already fired for the current deadline.
    /// </summary>
    [JsonPropertyName("firedLeadMinutes")]
    public List<int> FiredLeadMinutes { get; set; } = new();

    [JsonPropertyName("dueReminderFired")]
    public bool DueReminderFired { get; set; }

    public ReminderConfig Clone() => new()
    {
        Enabled = Enabled,
        LeadMinutes = new List<int>(LeadMinutes),
        RepeatOverdueMinutes = RepeatOverdueMinutes,
        LastRemindedAtUtc = LastRemindedAtUtc,
        SnoozedUntilUtc = SnoozedUntilUtc,
        FiredLeadMinutes = new List<int>(FiredLeadMinutes),
        DueReminderFired = DueReminderFired
    };

    public static ReminderConfig ForPriority(TaskPriority priority) => priority switch
    {
        TaskPriority.High => new ReminderConfig
        {
            Enabled = true,
            LeadMinutes = new List<int> { 1440, 60, 10 },
            RepeatOverdueMinutes = 30
        },
        TaskPriority.Medium => new ReminderConfig
        {
            Enabled = true,
            LeadMinutes = new List<int> { 60, 10 },
            RepeatOverdueMinutes = 120
        },
        _ => new ReminderConfig
        {
            Enabled = true,
            LeadMinutes = new List<int> { 30 },
            RepeatOverdueMinutes = null
        }
    };
}
