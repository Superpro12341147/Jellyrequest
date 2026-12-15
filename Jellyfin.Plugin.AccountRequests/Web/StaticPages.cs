using System;
using System.IO;
using System.Reflection;

namespace Jellyfin.Plugin.AccountRequests.Web;

/// <summary>Loads the embedded HTML pages once.</summary>
internal static class StaticPages
{
    private static readonly Lazy<string> RegisterLazy = new(() => Load("register.html"));
    private static readonly Lazy<string> ForgotLazy = new(() => Load("forgot.html"));
    private static readonly Lazy<string> AdminLazy = new(() => Load("admin.html"));
    private static readonly Lazy<string> LoginButtonLazy = new(() => Load("login-button.js"));

    public static string Register => RegisterLazy.Value;

    public static string Forgot => ForgotLazy.Value;

    public static string Admin => AdminLazy.Value;

    public static string LoginButton => LoginButtonLazy.Value;

    private static string Load(string fileName)
    {
        var assembly = typeof(StaticPages).Assembly;
        var resource = "Jellyfin.Plugin.AccountRequests.Web." + fileName;
        using var stream = assembly.GetManifestResourceStream(resource);
        if (stream is null)
        {
            return "<!DOCTYPE html><html><body><h1>Page missing</h1><p>Resource "
                   + System.Net.WebUtility.HtmlEncode(resource) + " was not found.</p></body></html>";
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
