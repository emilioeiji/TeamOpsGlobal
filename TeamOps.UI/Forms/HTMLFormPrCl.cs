using ClosedXML.Excel;
using Microsoft.Web.WebView2.Core;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;
using TeamOps.Core.Entities;
using TeamOps.Core.Security;
using TeamOps.Config;
using TeamOps.Data.Db;
using TeamOps.Data.Repositories;
using TeamOps.Data.Security;
using TeamOps.UI.Services;

namespace TeamOps.UI.Forms
{
    public sealed class HTMLFormPrCl : Form
    {
        private readonly SqliteConnectionFactory _factory;
        private readonly Operator _currentOperator;
        private readonly User _currentUser;
        private readonly AuthorizationService _authorization;
        private readonly bool _isPr;
        private readonly int? _dashboardSectorId;
        private readonly Microsoft.Web.WebView2.WinForms.WebView2 _webView;

        public HTMLFormPrCl(SqliteConnectionFactory factory, User currentUser, Operator currentOperator, bool isPr)
        {
            _factory = factory;
            _currentUser = currentUser;
            _currentOperator = currentOperator;
            _isPr = isPr;
            _dashboardSectorId = Program.CurrentSession?.SelectedSectorId;
            _authorization = new AuthorizationService(factory);

            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Text = _isPr ? L("PR", "PR") : L("CL", "CL");
            Width = 1280;
            Height = 820;
            StartPosition = FormStartPosition.CenterParent;

            _webView = new Microsoft.Web.WebView2.WinForms.WebView2
            {
                Dock = DockStyle.Fill
            };

            Controls.Add(_webView);
            InitializeWebView();
        }

        private async void InitializeWebView()
        {
            await _webView.EnsureCoreWebView2Async(null);

            var core = _webView.CoreWebView2;
            core.Settings.IsWebMessageEnabled = true;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.AreDefaultScriptDialogsEnabled = true;
            core.Settings.AreDevToolsEnabled = true;
            core.WebMessageReceived += WebMessageReceived;

            core.SetVirtualHostNameToFolderMapping(
                "app",
                Path.Combine(Application.StartupPath, "ui", "pr-cl"),
                CoreWebView2HostResourceAccessKind.Allow);

            core.Navigate("https://app/index.html");
        }

        private void WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                using var json = JsonDocument.Parse(e.WebMessageAsJson);
                var root = json.RootElement;
                var action = ReadString(root, "action");

                switch (action)
                {
                    case "load":
                        SendInit();
                        break;

                    case "save":
                        SaveDocument(root);
                        break;
                }
            }
            catch (Exception ex)
            {
                PostJson(new
                {
                    type = "error",
                    message = ex.Message
                });
            }
        }

        private void SendInit()
        {
            _authorization.Demand(_currentUser.Id, ModuleCodes.PrCl, PermissionActions.Create);
            var authorizedSectorIds = GetCreateSectorIds(null);
            var sectors = new SectorRepository(_factory).GetAll()
                .Where(item => authorizedSectorIds.Contains(item.Id))
                .Select(item => new { id = item.Id, namePt = item.NamePt, nameJp = item.NameJp })
                .ToArray();
            var categories = _isPr
                ? new PRCategoriaRepository(_factory).GetAll()
                : new CLCategoriaRepository(_factory).GetAll();
            var priorities = _isPr
                ? new PRPrioridadeRepository(_factory).GetAll()
                : new CLPrioridadeRepository(_factory).GetAll();

            PostJson(new
            {
                type = "init",
                data = new
                {
                    locale = Program.CurrentLocale,
                    kind = _isPr ? "PR" : "CL",
                    author = string.IsNullOrWhiteSpace(_currentOperator.NameNihongo)
                        ? _currentOperator.NameRomanji
                        : _currentOperator.NameNihongo,
                    emissionDate = DateTime.Now.ToString("yyyy-MM-dd"),
                    nextId = GetNextId(),
                    defaultSectorId = _dashboardSectorId,
                    sectors,
                    categories = categories.Select(item => new { id = item.Id, namePt = item.NamePt, nameJp = item.NameJp }),
                    priorities = priorities.Select(item => new { id = item.Id, namePt = item.NamePt, nameJp = item.NameJp })
                }
            });
        }

        private void SaveDocument(JsonElement root)
        {
            var input = new DocumentInput(
                ReadInt(root, "sectorId"),
                ReadInt(root, "categoryId"),
                ReadInt(root, "priorityId"),
                ReadString(root, "title").Trim(),
                ReadString(root, "fileName").Trim(),
                root.TryGetProperty("operatorSectorIds", out var operatorSectorIds) && operatorSectorIds.ValueKind == JsonValueKind.Array
                    ? operatorSectorIds.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var id) ? id : 0).ToArray()
                    : []);

            ValidateInput(input);
            DemandDocumentSectors(input);

            var template = ResolveTemplate(
                _isPr ? "PRTemplate" : "CLTemplate",
                _isPr ? "ModeloPR.xlsx" : "ModeloCL.xlsx");
            var directory = StoragePathResolver.GetRequiredPath(_isPr ? "PRDirectory" : "CLDirectory");
            Directory.CreateDirectory(directory);
            var finalPath = Path.Combine(directory, input.FileName);
            var temporaryPath = Path.Combine(directory, $"{Guid.NewGuid():N}.xlsx");
            var priorities = _isPr
                ? new PRPrioridadeRepository(_factory).GetAll()
                : new CLPrioridadeRepository(_factory).GetAll();
            var priority = priorities.FirstOrDefault(item => item.Id == input.PriorityId);
            var emittedAt = DateTime.Now;

            using var conn = _factory.CreateOpenConnection();
            using var transaction = conn.BeginTransaction();
            DemandDocumentSectors(input);
            var operators = new OperatorRepository(_factory).GetActiveForDocument(input.OperatorSectorIds);
            var id = _isPr
                ? new PRRepository(_factory).Add(new PR
                {
                    SetorId = input.SectorId,
                    CategoriaId = input.CategoryId,
                    PrioridadeId = input.PriorityId,
                    Titulo = input.Title,
                    NomeArquivo = input.FileName,
                    DataEmissao = emittedAt,
                    AutorCodigoFJ = _currentOperator.CodigoFJ
                }, transaction)
                : new CLRepository(_factory).Add(new CL
                {
                    SetorId = input.SectorId,
                    CategoriaId = input.CategoryId,
                    PrioridadeId = input.PriorityId,
                    Titulo = input.Title,
                    NomeArquivo = input.FileName,
                    DataEmissao = emittedAt,
                    AutorCodigoFJ = _currentOperator.CodigoFJ
                }, transaction);

            var published = false;
            try
            {
                using (var workbook = new XLWorkbook(template))
                {
                    FillExcel(workbook, id, input, priority?.NamePt ?? string.Empty, emittedAt);
                    PrClOperatorWorksheet.Fill(workbook, operators);
                    workbook.SaveAs(temporaryPath);
                }
                File.Move(temporaryPath, finalPath);
                published = true;
                transaction.Commit();
            }
            catch
            {
                if (published) File.Delete(finalPath);
                throw;
            }
            finally
            {
                File.Delete(temporaryPath);
            }

            PostJson(new
            {
                type = "saved",
                data = new
                {
                    message = L("Documento salvo e arquivo gerado com sucesso.", "文書を保存し、ファイルを作成しました。"),
                    path = finalPath,
                    nextId = GetNextId()
                }
            });
            try
            {
                Process.Start(new ProcessStartInfo { FileName = finalPath, UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Trace.TraceError($"PR/CL: {ex}");
            }
        }

        private void FillExcel(XLWorkbook wb, int documentId, DocumentInput input, string priorityName, DateTime emittedAt)
        {
            var ws = wb.Worksheet("PR\u6587\u66f8");

            ws.Cell("D4").Value = documentId;
            ws.Cell("F5").Value = input.Title;
            ws.Cell("D1").Value = priorityName;
            ws.Cell("T2").Value = emittedAt.ToString("yyyy-MM-dd");
            ws.Cell("T4").Value = string.IsNullOrWhiteSpace(_currentOperator.NameNihongo)
                ? _currentOperator.NameRomanji
                : _currentOperator.NameNihongo;

            switch (input.CategoryId)
            {
                case 1:
                    ws.Cell("D7").Value = "\u2714";
                    break;
                case 2:
                    ws.Cell("D9").Value = "\u2714";
                    break;
                case 3:
                    ws.Cell("N7").Value = "\u2714";
                    break;
                case 4:
                    ws.Cell("N9").Value = "\u2714";
                    break;
            }
        }

        private static string ResolveTemplate(string settingKey, string bundledFileName)
        {
            var configuredPath = StoragePathResolver.GetRequiredPath(settingKey);
            if (File.Exists(configuredPath))
                return configuredPath;

            var bundledPath = Path.Combine(AppContext.BaseDirectory, "Modelos", bundledFileName);
            if (!File.Exists(bundledPath))
            {
                throw new InvalidOperationException(L(
                    $"Arquivo modelo nao encontrado: {configuredPath}",
                    $"Template file not found: {configuredPath}"));
            }

            var targetDirectory = Path.GetDirectoryName(configuredPath);
            if (string.IsNullOrWhiteSpace(targetDirectory))
                throw new InvalidOperationException(L("Caminho do modelo invalido.", "Invalid template path."));

            Directory.CreateDirectory(targetDirectory);
            File.Copy(bundledPath, configuredPath, overwrite: false);
            return configuredPath;
        }

        private int GetNextId()
        {
            return _isPr
                ? new PRRepository(_factory).GetLastId() + 1
                : new CLRepository(_factory).GetLastId() + 1;
        }

        private System.Collections.Generic.IReadOnlySet<int> GetCreateSectorIds(int? sectorId) =>
            _authorization.GetModuleContext(_currentUser.Id, ModuleCodes.PrCl, sectorId, PermissionActions.Create).AuthorizedSectorIds;

        private void DemandDocumentSectors(DocumentInput input)
        {
            var allowed = GetCreateSectorIds(null);
            if (!allowed.Contains(input.SectorId) || input.OperatorSectorIds.Any(id => !allowed.Contains(id)))
                throw new UnauthorizedAccessException(L("O acesso a um dos setores selecionados mudou. Revise a seleção.",
                    "選択したセクターへのアクセス権が変更されました。選択内容を確認してください。"));
        }

        private static void ValidateInput(DocumentInput input)
        {
            if (input.SectorId <= 0)
                throw new InvalidOperationException(L("Selecione o setor responsável.", "担当セクターを選択してください。"));
            if (input.OperatorSectorIds.Length == 0)
                throw new InvalidOperationException(L("Selecione pelo menos um setor para a lista de operadores.", "作業者一覧に含めるセクターを一つ以上選択してください。"));
            if (input.CategoryId <= 0)
                throw new InvalidOperationException(L("Selecione a categoria.", "Select the category."));
            if (input.PriorityId <= 0)
                throw new InvalidOperationException(L("Selecione a prioridade.", "Select the priority."));
            if (string.IsNullOrWhiteSpace(input.Title))
                throw new InvalidOperationException(L("Digite o titulo.", "Enter the title."));
            if (string.IsNullOrWhiteSpace(input.FileName)
                || !string.Equals(Path.GetExtension(input.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase)
                || input.FileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidOperationException(L("Nome do arquivo inválido.", "ファイル名が無効です。"));
        }

        private void PostJson(object payload)
        {
            var json = JsonSerializer.Serialize(payload);
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() =>
                {
                    _webView.CoreWebView2?.PostWebMessageAsJson(json);
                }));
                return;
            }

            _webView.CoreWebView2?.PostWebMessageAsJson(json);
        }

        private static int ReadInt(JsonElement root, string propertyName)
        {
            return root.TryGetProperty(propertyName, out var property) && property.TryGetInt32(out var value)
                ? value
                : 0;
        }

        private static string ReadString(JsonElement root, string propertyName)
        {
            return root.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
                ? property.GetString() ?? string.Empty
                : string.Empty;
        }

        private static string L(string pt, string en)
        {
            return string.Equals(Program.CurrentLocale, "ja-JP", StringComparison.OrdinalIgnoreCase)
                ? en
                : pt;
        }

        private sealed record DocumentInput(int SectorId, int CategoryId, int PriorityId, string Title, string FileName, int[] OperatorSectorIds);
    }
}
