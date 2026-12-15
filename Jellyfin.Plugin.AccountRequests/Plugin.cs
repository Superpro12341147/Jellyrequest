using System;
using System.Collections.Generic;
using Jellyfin.Plugin.AccountRequests.Configuration;
using Jellyfin.Plugin.AccountRequests.Storage;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.AccountRequests;

/// <summary>
/// Main plugin entry point.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>Stable plugin id.</summary>
    public const string PluginId = "b7f3c2a1-9d4e-4f6a-8b2c-1e5d7a9c3f40";

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
        SecretBox.Initialize(DataFolderPath);
    }

    /// <summary>Gets the active plugin instance.</summary>
    public static Plugin Instance { get; private set; } = null!;

    /// <inheritdoc />
    public override string Name => "Account Requests";

    /// <inheritdoc />
    public override Guid Id => Guid.Parse(PluginId);

    /// <inheritdoc />
    public override string Description => "Lets people request an account or a password reset. An administrator approves each request.";

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        return new[]
        {
            new PluginPageInfo
            {
                Name = "AccountRequests",
                DisplayName = "Account Requests",
                MenuIcon = "person_add",
                EnableInMainMenu = true,
                EmbeddedResourcePath = "Jellyfin.Plugin.AccountRequests.Web.configPage.html"
            }
        };
    }
}
