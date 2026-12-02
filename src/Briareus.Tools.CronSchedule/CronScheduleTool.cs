using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.CronSchedule;

/// <summary>Registers the local Unix cron builder and explainer.</summary>
public sealed class CronScheduleTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "cron-schedule";

    /// <inheritdoc />
    public string Name => "Cron Schedule";

    /// <inheritdoc />
    public string Description => "Build Unix cron schedules and explain existing expressions in English.";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new CronScheduleView();
}
