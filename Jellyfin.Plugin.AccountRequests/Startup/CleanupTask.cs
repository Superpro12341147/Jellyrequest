using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.AccountRequests.Storage;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AccountRequests.Startup;

/// <summary>
/// Deletes approved/rejected account requests and handled password requests after the retention period.
/// </summary>
public class CleanupTask : IScheduledTask
{
    private readonly ILogger<CleanupTask> _logger;

    /// <summary>Initializes a new instance of the <see cref="CleanupTask"/> class.</summary>
    /// <param name="logger">Logger.</param>
    public CleanupTask(ILogger<CleanupTask> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Account Requests cleanup";

    /// <inheritdoc />
    public string Key => "Jellyfin.Plugin.AccountRequests.Cleanup";

    /// <inheritdoc />
    public string Description => "Deletes handled account and password requests after the retention period.";

    /// <inheritdoc />
    public string Category => "Account Requests";

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger };
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.IntervalTrigger,
            IntervalTicks = TimeSpan.FromHours(12).Ticks
        };
    }

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var days = Math.Clamp(Plugin.Instance.Configuration.RetentionDays, 1, 365);
        var cutoff = DateTime.UtcNow.AddDays(-days);

        var accounts = RequestStore.Get(Plugin.Instance.DataFolderPath).PurgeDecided(cutoff);
        var passwords = PasswordRequestStore.Get(Plugin.Instance.DataFolderPath).PurgeDecided(cutoff);

        if (accounts + passwords > 0)
        {
            _logger.LogInformation(
                "Deleted {Accounts} handled account requests and {Passwords} handled password requests older than {Days} days",
                accounts,
                passwords,
                days);
        }

        progress.Report(100);
        return Task.CompletedTask;
    }
}
