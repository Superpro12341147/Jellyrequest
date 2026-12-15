using System;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.AccountRequests.Startup;

/// <summary>
/// File Transformation callback that adds the login button script to the served index.html.
/// </summary>
public static class LoginButtonPatcher
{
    private const string Marker = "data-account-requests=\"login-button\"";

    /// <summary>Inserts the script tag before the closing body tag.</summary>
    /// <param name="payload">Current file contents supplied by File Transformation.</param>
    /// <returns>The transformed contents.</returns>
    public static string IndexHtml(PatchRequestPayload payload)
    {
        var contents = payload?.Contents ?? string.Empty;
        if (contents.Contains(Marker, StringComparison.Ordinal))
        {
            return contents;
        }

        // The transformation pipeline also matches files such as
        // session-login-index-html.<hash>.chunk.js because "index.html" is used
        // as a regex. Only touch a full HTML document, never a JS chunk.
        if (!contents.Contains("<html", StringComparison.OrdinalIgnoreCase)
            || !contents.Contains("</body>", StringComparison.OrdinalIgnoreCase))
        {
            return contents;
        }

        var version = typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "1.0.0.0";
        var script = $"<script {Marker} src=\"../AccountRequests/api/login-button.js?v={version}\" defer></script>";

        return Regex.Replace(contents, "</body>", script + "</body>", RegexOptions.IgnoreCase);
    }

    /// <summary>Shape of the payload sent by File Transformation.</summary>
    public sealed class PatchRequestPayload
    {
        /// <summary>Gets or sets the current file contents.</summary>
        public string? Contents { get; set; }
    }
}
