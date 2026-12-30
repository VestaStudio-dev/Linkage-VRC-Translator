using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VrcTranslator;

/// <summary>
/// The proxy that Windows is set to right now. .NET itself only looks once, so turning a proxy on or off,
/// which people in mainland China do all the time, would have no effect until the program is restarted.
/// </summary>
public sealed class CurrentProxy : IWebProxy
{
    private const string Settings = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Internet Settings";

    public ICredentials? Credentials { get; set; }

    public bool IsBypassed(Uri host) => GetProxy(host) == null;

    public Uri? GetProxy(Uri destination)
    {
        // Without encryption, a proxy could read the key on its way to another PC at home.
        if (destination.IsLoopback ||
            destination.Scheme is "http" or "ws" && !TranslationConfig.IsOpenToOthers(destination.AbsoluteUri)) return null;
        // Rare setups that .NET understands better than this class: a script, or variables set by hand.
        if (new[] { "HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY" }.Any(name => Environment.GetEnvironmentVariable(name) != null) || Read("AutoConfigURL") is string { Length: > 0 })
            return HttpClient.DefaultProxy.IsBypassed(destination) ? null : HttpClient.DefaultProxy.GetProxy(destination);
        return Read("ProxyEnable") is 1 ? Choose(destination, Read("ProxyServer") as string ?? "", Read("ProxyOverride") as string ?? "") : null;

        static object? Read(string name) => Registry.GetValue(Settings, name, null);
    }

    /// <param name="servers">One for everything, such as "127.0.0.1:7890", or several like "http=…;https=…;socks=…".</param>
    /// <param name="exceptions">Such as "localhost;192.168.*;&lt;local&gt;".</param>
    public static Uri? Choose(Uri destination, string servers, string exceptions)
    {
        foreach (var exception in exceptions.Split([';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (exception == "<local>" ? !destination.Host.Contains('.')
                : Regex.IsMatch(destination.Host, "^" + Regex.Escape(exception).Replace(@"\*", ".*") + "$", RegexOptions.IgnoreCase)) return null;
        }

        var byKind = servers.Split([';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry => entry.Split('=', 2)).ToLookup(entry => entry.Length > 1 ? entry[0].ToLowerInvariant() : "", entry => entry[^1]);
        var kind = destination.Scheme switch { "wss" => "https", "ws" => "http", var scheme => scheme };
        var server = byKind[kind].Concat(byKind[""]).FirstOrDefault();
        if (server == null && byKind["socks"].FirstOrDefault() is { } socks) server = "socks5://" + socks;
        if (server == null) return null;
        return Uri.TryCreate(server.Contains("://") ? server : "http://" + server, UriKind.Absolute, out var proxy) ? proxy : null;
    }
}
