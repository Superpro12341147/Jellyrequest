using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.AccountRequests.Configuration;

/// <summary>
/// Plugin settings, editable from the admin page.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Gets or sets a value indicating whether new requests may be submitted.</summary>
    public bool RegistrationOpen { get; set; } = true;

    /// <summary>Gets or sets the message shown on the request form.</summary>
    public string WelcomeMessage { get; set; } =
        "Request an account on this server. Choose your own username and password. An administrator will review your request before the account is activated.";

    /// <summary>Gets or sets the minimum accepted password length.</summary>
    public int MinPasswordLength { get; set; } = 8;

    /// <summary>Gets or sets the maximum number of requests that may wait for review at once.</summary>
    public int MaxPendingRequests { get; set; } = 50;

    /// <summary>
    /// Gets or sets a value indicating whether the sign-in page's Forgot Password link opens
    /// the password help form instead of Jellyfin's built-in reset flow.
    /// </summary>
    public bool PasswordHelpEnabled { get; set; } = true;

    /// <summary>Gets or sets how many days handled requests are kept before they are deleted.</summary>
    public int RetentionDays { get; set; } = 7;
}
