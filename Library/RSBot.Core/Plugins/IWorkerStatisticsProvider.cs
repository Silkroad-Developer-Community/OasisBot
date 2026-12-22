using System;

namespace RSBot.Core.Plugins;

public interface IWorkerStatisticsProvider
{
    StatisticsReport GetStatisticsReport();
}

public sealed class StatisticsReport
{
    public bool BotRunning { get; set; }
    public bool GameReady { get; set; }
    public string Character { get; set; } = string.Empty;
    public int Level { get; set; }
    public DateTimeOffset CapturedAt { get; set; } = DateTimeOffset.Now;
    public StatisticsValue[] Values { get; set; } = Array.Empty<StatisticsValue>();
}

public sealed class StatisticsValue
{
    public string Name { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string ValueFormat { get; set; } = "{0}";
    public string UpdateType { get; set; } = string.Empty;
}
