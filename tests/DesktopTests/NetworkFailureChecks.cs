using Shiye;
using WebError = Microsoft.Web.WebView2.Core.CoreWebView2WebErrorStatus;

static partial class Program
{
    static void CheckNetworkFailureMessages()
    {
        var fallback = MainWindow.NetworkFailure(WebError.Unknown);
        Check(MainWindow.NetworkFailure((WebError)int.MaxValue) == fallback);
        foreach (var status in Enum.GetValues<WebError>())
        {
            var message = MainWindow.NetworkFailure(status);
            Check(!string.IsNullOrWhiteSpace(message.Title) && !string.IsNullOrWhiteSpace(message.Detail));
            if (status is not (WebError.Unknown or WebError.UnexpectedError))
                Check(message != fallback);
        }

        foreach (var status in new[] { WebError.CertificateCommonNameIsIncorrect, WebError.CertificateExpired,
            WebError.CertificateRevoked, WebError.CertificateIsInvalid, WebError.ClientCertificateContainsErrors })
        {
            var (title, detail) = MainWindow.NetworkFailure(status);
            Check(title.Contains("证书") && detail.Contains("公司 IT"));
            Check(!detail.Contains("跳过") && !detail.Contains("忽略"));
        }
        Check(MainWindow.NetworkFailure(WebError.CertificateIsInvalid).Detail.Contains("CA"));
        Check(MainWindow.NetworkFailure(WebError.HostNameNotResolved).Detail.Contains("DNS"));
        Check(MainWindow.NetworkFailure(WebError.CannotConnect).Detail.Contains("端口"));
        Check(MainWindow.NetworkFailure(WebError.Timeout).Title.Contains("超时"));
        Check(MainWindow.NetworkFailure(WebError.ConnectionReset).Title.Contains("重置"));
        Check(MainWindow.NetworkFailure(WebError.ValidProxyAuthenticationRequired).Title.Contains("代理"));
        Check(MainWindow.NetworkFailure(WebError.ValidAuthenticationCredentialsRequired).Title.Contains("网站"));
    }
}
