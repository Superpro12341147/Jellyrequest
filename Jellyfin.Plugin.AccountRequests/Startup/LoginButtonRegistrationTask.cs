using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;

namespace Jellyfin.Plugin.AccountRequests.Startup;

/// <summary>
/// Registers the login button transformation with the File Transformation plugin on every start.
/// File transformations live in memory, so they must be registered again after a restart.
/// </summary>
public class LoginButtonRegistrationTask : IScheduledTask
{
    private static readonly Guid TransformationId = Guid.Parse("6f1d7c4e-2b8a-4c19-9f53-8d0a6e2b71c4");

    private readonly ILogger<LoginButtonRegistrationTask> _logger;

    /// <summary>Initializes a new instance of the <see cref="LoginButtonRegistrationTask"/> class.</summary>
    /// <param name="logger">Logger.</param>
    public LoginButtonRegistrationTask(ILogger<LoginButtonRegistrationTask> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Account Requests login button";

    /// <inheritdoc />
    public string Key => "Jellyfin.Plugin.AccountRequests.LoginButton";

    /// <inheritdoc />
    public string Description => "Adds the Request an account button to the Jellyfin sign-in page.";

    /// <inheritdoc />
    public string Category => "Startup Services";

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger };
    }

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var fileTransformation = AssemblyLoadContext.All
            .SelectMany(context => context.Assemblies)
            .FirstOrDefault(assembly =>
                string.Equals(
                    assembly.GetName().Name,
                    "Jellyfin.Plugin.FileTransformation",
                    StringComparison.Ordinal));

        if (fileTransformation is null)
        {
            _logger.LogWarning(
                "File Transformation is not installed, so the Request an account button cannot be added to the sign-in page");
            return Task.CompletedTask;
        }

        var pluginInterface = fileTransformation.GetType("Jellyfin.Plugin.FileTransformation.PluginInterface");
        var register = pluginInterface?.GetMethod(
            "RegisterTransformation",
            BindingFlags.Public | BindingFlags.Static);

        if (register is null)
        {
            _logger.LogWarning(
                "File Transformation does not expose RegisterTransformation, so the sign-in button was not registered");
            return Task.CompletedTask;
        }

        var payload = new JObject
        {
            ["id"] = TransformationId.ToString(),
            ["fileNamePattern"] = "index.html",
            ["callbackAssembly"] = typeof(Plugin).Assembly.FullName,
            ["callbackClass"] = typeof(LoginButtonPatcher).FullName,
            ["callbackMethod"] = nameof(LoginButtonPatcher.IndexHtml)
        };

        register.Invoke(null, [payload]);
        _logger.LogInformation("Registered the Request an account button on the sign-in page");

        return Task.CompletedTask;
    }
}
