using System.IO;
using Microsoft.Web.WebView2.Core;
using System.Text.Json;
using TeamOps.Core.Entities;
using TeamOps.Core.Security;
using TeamOps.Data.Db;
using TeamOps.Data.Services;

namespace TeamOps.UI.Forms;

public sealed class AplDhForm : Form
{
    private readonly Microsoft.Web.WebView2.WinForms.WebView2 browser = new() { Dock = DockStyle.Fill };
    private bool busy;

    public AplDhForm(SqliteConnectionFactory factory, User user, bool report)
    {
        Text = "TeamOps · APL-DH";
        WindowState = FormWindowState.Maximized;
        Controls.Add(browser);
        var service = new AplDhService(factory, user.Id, Program.CurrentSession?.SelectedSectorId);
        Shown += async (_, _) =>
        {
            try
            {
                await browser.EnsureCoreWebView2Async();
                if (IsDisposed) return;
                var core = browser.CoreWebView2;
                core.SetVirtualHostNameToFolderMapping("app", Path.Combine(Application.StartupPath, "ui", "apl-dh"),
                    CoreWebView2HostResourceAccessKind.DenyCors);
                core.WebMessageReceived += async (_, args) =>
                {
                    if (busy || args.Source != "https://app/index.html") return;
                    busy = true;
                    try
                    {
                        using var request = JsonDocument.Parse(args.WebMessageAsJson);
                        var root = request.RootElement;
                        string Read(string name) => root.GetProperty(name).GetString() ?? "";
                        var action = Read("action");
                        if (report && action != "refresh") throw new UnauthorizedAccessException();
                        var from = DateOnly.ParseExact(Read("from"), "yyyy-MM-dd");
                        var to = DateOnly.ParseExact(Read("to"), "yyyy-MM-dd");
                        if (to < from) throw new InvalidDataException("Período inválido / 期間エラー");
                        var shift = Read("shift");
                        var locale = Program.CurrentLocale;
                        var response = await Task.Run(() => JsonSerializer.Serialize(new {
                            locale, user = user.Login, canEdit = !report && service.Sector(PermissionActions.Edit) > 0,
                            data = service.Run(action, from, to, shift)
                        }, JsonSerializerOptions.Web));
                        if (!IsDisposed) core.PostWebMessageAsJson(response);
                    }
                    catch (Exception ex)
                    {
                        if (!IsDisposed) core.PostWebMessageAsJson(JsonSerializer.Serialize(new { error = ex.Message }));
                    }
                    finally { busy = false; }
                };
                core.Navigate("https://app/index.html");
            }
            catch (Exception ex) { if (!IsDisposed) MessageBox.Show(this, ex.Message); }
        };
    }
}
