using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace Shiye.Core;

public enum WebProxyMode { System, Direct, Http, Https, Socks5 }

public sealed record WebProxySettings(WebProxyMode Mode = WebProxyMode.System, string Host = "", int Port = 0)
{
    public WebProxySettings Normalize()
    {
        if (Mode is WebProxyMode.System or WebProxyMode.Direct) return new(Mode);
        if (Mode is not (WebProxyMode.Http or WebProxyMode.Https or WebProxyMode.Socks5))
            throw new ArgumentException("请选择有效的代理模式。");
        if (Port is < 1 or > 65535)
            throw new ArgumentException("代理端口必须是 1 到 65535 之间的整数。");
        return this with { Host = NormalizeHost(Host) };
    }

    static string NormalizeHost(string host)
    {
        const string error = "请输入有效的代理主机名或 IP 地址，不含协议、端口、账号、空格或路径。";
        if (string.IsNullOrEmpty(host) || host.Length > 253 ||
            host.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format))
            throw new ArgumentException(error);

        // Accept a bare or bracketed IPv6 address, but never an endpoint with a port or zone ID.
        if (host.Contains(':'))
        {
            var literal = host[0] == '[' && host[^1] == ']' ? host[1..^1] : host;
            if (literal.Any(c => !(char.IsAsciiHexDigit(c) || c is ':' or '.')) ||
                !IPAddress.TryParse(literal, out var ip) || ip.AddressFamily != AddressFamily.InterNetworkV6)
                throw new ArgumentException(error);
            return ip.ToString();
        }

        string ascii;
        try { ascii = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(host).ToLowerInvariant(); }
        catch (ArgumentException) { throw new ArgumentException(error); }

        // Avoid ambiguous abbreviated, hexadecimal or octal IPv4 interpretations in the browser.
        if (IPAddress.TryParse(ascii, out var address))
        {
            if (address.AddressFamily != AddressFamily.InterNetwork || address.ToString() != host)
                throw new ArgumentException(error);
            return ascii;
        }
        var labels = ascii.Split('.');
        if (ascii.Length > 253 || labels[^1].All(char.IsAsciiDigit) ||
            labels.Any(label => label.Length is < 1 or > 63 || label[0] == '-' || label[^1] == '-' ||
                label.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')))
            throw new ArgumentException(error);
        return ascii;
    }

    public string BrowserArguments
    {
        get
        {
            var proxy = Normalize();
            if (proxy.Mode == WebProxyMode.System) return "";
            if (proxy.Mode == WebProxyMode.Direct) return "--no-proxy-server";
            string host = proxy.Host.Contains(':') ? $"[{proxy.Host}]" : proxy.Host;
            string scheme = proxy.Mode.ToString().ToLowerInvariant();
            return FormattableString.Invariant($"--proxy-server={scheme}://{host}:{proxy.Port}");
        }
    }
}

public sealed partial class LocalStore
{
    public WebProxySettings GetWebProxy() =>
        ReadRows("SELECT mode, host, port FROM web_proxy WHERE account_id = 1", row =>
        {
            // Never silently fall back to system routing on a malformed saved configuration.
            const string error = "本机代理配置无效，请在「网络代理」中重新配置。";
            var mode = row.GetValue(0) switch
            {
                "system" => WebProxyMode.System,
                "direct" => WebProxyMode.Direct,
                "http" => WebProxyMode.Http,
                "https" => WebProxyMode.Https,
                "socks5" => WebProxyMode.Socks5,
                _ => throw new InvalidDataException(error)
            };
            if (row.GetValue(1) is not string host || row.GetValue(2) is not long port || port is < 0 or > 65535)
                throw new InvalidDataException(error);
            var value = new WebProxySettings(mode, host, (int)port);
            try
            {
                if (value.Normalize() != value) throw new InvalidDataException(error);
                return value;
            }
            catch (ArgumentException) { throw new InvalidDataException(error); }
        }).SingleOrDefault() ?? new WebProxySettings();

    public void SetWebProxy(WebProxySettings value)
    {
        lock (_gate)
        {
            RequireLogin();
            var proxy = value?.Normalize() ?? throw new ArgumentException("请设置代理模式。");
            Change("""
                INSERT OR REPLACE INTO web_proxy(account_id, mode, host, port) VALUES (1, $mode, $host, $port)
                """, ("$mode", proxy.Mode.ToString().ToLowerInvariant()), ("$host", proxy.Host), ("$port", proxy.Port));
        }
    }
}
