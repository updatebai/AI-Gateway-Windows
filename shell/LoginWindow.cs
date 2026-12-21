using System;
using System.Drawing;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace AiGatewayWeb
{
    /// <summary>
    /// In-app login window for BROWSER-type providers (Doubao).
    ///
    /// Shows the real upstream login page (phone + SMS code / QR scan) inside its own
    /// WebView2 and polls the site's cookies. As soon as the site writes its session
    /// cookie (sessionid / sessionid_ss), the window closes itself and hands the whole
    /// cookie header back to <see cref="ShellWindow"/>, which forwards it to the page.
    /// The page then posts it to /ui/account/import so the backend turns it into an account.
    /// </summary>
    internal sealed class LoginWindow : Form
    {
        private readonly WebView2 _web = new WebView2();
        private readonly Label _hint = new Label();
        private readonly Timer _poll = new Timer();
        private readonly CoreWebView2Environment _env;
        private readonly string _providerId;
        private readonly string _startUrl;
        private readonly string _cookieUrl;
        private readonly Action<bool, string, string> _done;
        private bool _finished;
        private bool _checking;

        public LoginWindow(
            string providerId,
            string startUrl,
            string cookieUrl,
            CoreWebView2Environment env,
            Action<bool, string, string> done)
        {
            _providerId = providerId ?? "";
            _startUrl = startUrl ?? "";
            _cookieUrl = string.IsNullOrEmpty(cookieUrl) ? _startUrl : cookieUrl;
            _env = env;
            _done = done;

            Text = "\u767b\u5f55 - " + _providerId;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(520, 760);
            MinimumSize = new Size(380, 520);
            MaximizeBox = true;
            MinimizeBox = true;
            ShowInTaskbar = true;

            _hint.Dock = DockStyle.Top;
            _hint.Height = 32;
            _hint.TextAlign = ContentAlignment.MiddleLeft;
            _hint.Padding = new Padding(10, 0, 10, 0);
            _hint.BackColor = Color.FromArgb(238, 232, 255);
            _hint.ForeColor = Color.FromArgb(40, 36, 48);
            _hint.Text = "\u8bf7\u5728\u7a97\u53e3\u4e2d\u5b8c\u6210\u767b\u5f55\uff08\u624b\u673a\u53f7\u9a8c\u8bc1\u7801 / \u626b\u7801\uff09\uff0c\u767b\u5f55\u6210\u529f\u540e\u7a97\u53e3\u4f1a\u81ea\u52a8\u5173\u95ed\u3002";

            _web.Dock = DockStyle.Fill;
            Controls.Add(_web);
            Controls.Add(_hint);
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                if (_env != null) await _web.EnsureCoreWebView2Async(_env);
                else await _web.EnsureCoreWebView2Async();
                var core = _web.CoreWebView2;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.NewWindowRequested += (s, ev) =>
                {
                    // keep popups (e.g. OAuth consent) inside this window instead of leaking them
                    ev.Handled = true;
                    try
                    {
                        if (!string.IsNullOrEmpty(ev.Uri)) core.Navigate(ev.Uri);
                    }
                    catch { }
                };
                core.NavigationCompleted += async (s, ev) =>
                {
                    try { await CheckCookiesAsync(); } catch { }
                };
                _poll.Interval = 1200;
                _poll.Tick += async (s, ev) =>
                {
                    try { await CheckCookiesAsync(); } catch { }
                };
                _poll.Start();
                core.Navigate(_startUrl);
            }
            catch (Exception ex)
            {
                ServerLauncher.Log("[login] init failed: " + ex.Message);
                Finish(false, "", "init failed: " + ex.Message);
            }
        }

        private async Task CheckCookiesAsync()
        {
            if (_finished || _checking) return;
            var core = _web.CoreWebView2;
            if (core == null) return;
            _checking = true;
            try
            {
                var cookies = await core.CookieManager.GetCookiesAsync(_cookieUrl);
                bool hasSession = false;
                foreach (var c in cookies)
                {
                    if (string.IsNullOrEmpty(c.Value)) continue;
                    if (string.Equals(c.Name, "sessionid", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(c.Name, "sessionid_ss", StringComparison.OrdinalIgnoreCase))
                    {
                        hasSession = true;
                        break;
                    }
                }
                if (!hasSession) return;
                var sb = new StringBuilder();
                foreach (var c in cookies)
                {
                    if (string.IsNullOrEmpty(c.Name) || c.Value == null) continue;
                    if (sb.Length > 0) sb.Append("; ");
                    sb.Append(c.Name).Append('=').Append(c.Value);
                }
                ServerLauncher.Log("[login] session cookie captured for " + _providerId);
                Finish(true, sb.ToString(), "");
            }
            finally
            {
                _checking = false;
            }
        }

        private void Finish(bool ok, string cookies, string error)
        {
            if (_finished) return;
            _finished = true;
            try { _poll.Stop(); _poll.Dispose(); } catch { }
            try { Close(); } catch { }
            var cb = _done;
            if (cb != null)
            {
                try { cb(ok, cookies, error); } catch { }
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (_finished) return;
            _finished = true;
            try { _poll.Stop(); _poll.Dispose(); } catch { }
            var cb = _done;
            if (cb != null)
            {
                try { cb(false, "", "\u5df2\u53d6\u6d88\u767b\u5f55"); } catch { }
            }
        }
    }
}
