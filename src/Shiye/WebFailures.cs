using WebError = Microsoft.Web.WebView2.Core.CoreWebView2WebErrorStatus;

namespace Shiye;

public partial class MainWindow
{
    internal static (string Title, string Detail) NetworkFailure(WebError status) => status switch
    {
        WebError.CertificateCommonNameIsIncorrect => ("证书与网站域名不匹配",
            "请核对应用链接中的域名。如果地址无误，请联系公司 IT 核实网站证书。"),
        WebError.CertificateExpired => ("网站证书已过期",
            "请检查电脑的日期、时间和时区。如果时间正确，请联系公司 IT 核实并更新网站证书。"),
        WebError.CertificateRevoked => ("网站证书已被吊销",
            "请暂停访问并联系公司 IT 核实网站证书，待证书更换后再试。"),
        WebError.ClientCertificateContainsErrors => ("客户端证书有误",
            "请联系公司 IT 核实本机用于登录该网站的客户端证书是否有效。"),
        WebError.CertificateIsInvalid => ("无法验证网站证书",
            "请联系公司 IT 核实网站证书和颁发机构（CA）是否可信。如果使用公司代理，也请核实代理证书。"),

        WebError.HostNameNotResolved => ("无法解析网站域名",
            "请核对应用链接中的域名。访问内网站点时，请确认已连接公司网络或 VPN，并能使用公司的 DNS 服务。"),
        WebError.Disconnected => ("网络已断开",
            "请检查无线网络或网线，恢复网络连接后重试。"),
        WebError.ServerUnreachable => ("无法到达服务器",
            "请确认已连接网站所需的网络或 VPN。如果仍无法访问，请联系公司 IT 检查网络路由。"),
        WebError.CannotConnect => ("无法连接到服务器",
            "请核对网站地址和端口，检查服务器是否正常运行。如果使用代理，请检查代理服务是否可用。"),
        WebError.Timeout => ("连接超时",
            "服务器未能及时响应。请检查网络、VPN 或代理连接，稍后重试。"),
        WebError.ConnectionReset => ("连接被重置",
            "请稍后重试。如果反复出现，请联系公司 IT 检查服务器或代理是否中断了连接。"),
        WebError.ConnectionAborted => ("连接已中止",
            "请确认网络连接稳定后重试。如果使用 VPN 或代理，请检查连接状态。"),
        WebError.ErrorHttpInvalidServerResponse => ("服务器响应无效",
            "请核对应用链接的协议和端口是否正确。如果地址无误，请联系公司 IT 检查服务器或代理的响应。"),
        WebError.RedirectFailed => ("网页跳转失败",
            "请核对应用入口地址。如果登录后反复跳转，请联系公司 IT 检查登录跳转配置。"),
        WebError.ValidProxyAuthenticationRequired => ("代理服务器需要身份验证",
            "请检查系统代理设置并完成代理认证。如果仍无法访问，请联系公司 IT 核实代理权限。"),
        WebError.ValidAuthenticationCredentialsRequired => ("网站需要身份验证",
            "请在网站的登录提示中完成身份验证。如果无法登录，请联系公司 IT 核实网站访问权限。"),
        WebError.OperationCanceled => ("网页加载已取消", "如需继续访问，请重试。"),
        _ => ("无法打开网页", "请核对网站地址，检查网络和公司内网连接后重试。")
    };

    void ShowNetworkFailure(WebTab tab, WebError status)
    {
        var (title, detail) = NetworkFailure(status);
        PageFailure(tab, title, detail, retryNavigation: true, networkError: status);
    }
}
