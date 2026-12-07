// Project: TeamOps.UI
// File: Forms/FormDashboardHtml.cs

using Dapper;
using Microsoft.Web.WebView2.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;
using TeamOps.Core.Common;
using TeamOps.Core.Entities;
using TeamOps.Data.Db;
using TeamOps.Data.Repositories;
using TeamOps.UI.Services;
using TeamOps.Core.Security;
using TeamOps.Data.Security;

namespace TeamOps.UI.Forms
{
    public partial class FormDashboardHtml : Form
    {
        private readonly User _user;
        private readonly Operator _currentOperator;
        private readonly Shift _currentShift;
        private readonly SqliteConnectionFactory _factory;
        private readonly bool _hasOperationalIdentity;
        private readonly AuthorizationService _authorization;
        private readonly SessionValidationService _sessionValidation;
        private readonly System.Windows.Forms.Timer _sessionValidationTimer;
        private bool _sessionEnding;
        public bool ReturnToLogin { get; private set; }

        public FormDashboardHtml(User user)
        {
            InitializeComponent();
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            WindowState = FormWindowState.Maximized;

            _user = user;

            var opRepo = new OperatorRepository(Program.ConnectionFactory);
            var operatorRecord = string.IsNullOrWhiteSpace(_user.CodigoFJ)
                ? null
                : opRepo.GetByCodigoFJ(_user.CodigoFJ);
            _hasOperationalIdentity = operatorRecord != null;
            _currentOperator = operatorRecord ?? new Operator
            {
                CodigoFJ = string.Empty,
                NameRomanji = _user.Name,
                NameNihongo = _user.Name,
                Status = true
            };

            var shiftRepo = new ShiftRepository(Program.ConnectionFactory);
            _currentShift = _hasOperationalIdentity
                ? shiftRepo.GetById(_currentOperator.ShiftId)
                    ?? throw new InvalidOperationException("Turno nao encontrado.")
                : new Shift { Id = 0, NamePt = "Administracao", NameJp = "管理" };

            _factory = Program.ConnectionFactory;
            _authorization = new AuthorizationService(_factory);
            _sessionValidation = new SessionValidationService(_factory);
            _sessionValidationTimer = new System.Windows.Forms.Timer { Interval = 5_000 };
            _sessionValidationTimer.Tick += (_, _) => EnsureCurrentSession();
            _sessionValidationTimer.Start();
            FormClosed += (_, _) => _sessionValidationTimer.Dispose();

            InitializeWebView();
        }

        private async void InitializeWebView()
        {
            await webViewDashboard.EnsureCoreWebView2Async(null);

            var core = webViewDashboard.CoreWebView2;

            core.Settings.IsWebMessageEnabled = true;
            core.Settings.AreDefaultScriptDialogsEnabled = true;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.AreDevToolsEnabled = true;

            core.WebMessageReceived += WebMessageReceived;

            core.SetVirtualHostNameToFolderMapping(
                "app",
                Path.Combine(Application.StartupPath, "ui", "dashboard"),
                CoreWebView2HostResourceAccessKind.Allow
            );

            core.NavigationCompleted += (s, e) => SendDashboard();
            core.Navigate("https://app/index.html");
        }

        private void WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (!EnsureCurrentSession())
                return;

            JsonDocument json;
            try { json = JsonDocument.Parse(e.WebMessageAsJson); }
            catch (JsonException) { return; }
            using var messageDocument = json;
            var root = json.RootElement;

            var action = ReadAction(root);
            var locale = ReadString(root, "locale");
            RefreshSectorSession();
            int? dialogSectorId = null;
            if (action.StartsWith("open:", StringComparison.Ordinal))
            {
                var resource = DashboardResourceCatalog.All.FirstOrDefault(item => item.Route == action);
                if (resource == null || !CanUseResource(resource))
                {
                    ShowAccessDeniedAsync();
                    SendDashboard();
                    return;
                }
                if (Program.CurrentSession?.SelectedSectorId == null
                    && action is "open:sobradepeca" or "open:haidai")
                {
                    dialogSectorId = SelectResourceSector(resource.Module, resource.Action);
                    if (!dialogSectorId.HasValue) return;
                }
            }

            Console.WriteLine($"[Dashboard HTML] Mensagem recebida: {action}");

            switch (action)
            {
                case "logoff":
                    LogOff();
                    break;
                case "select_sector":
                    try
                    {
                        if (ReadString(root, "scope") == "all")
                            Program.CurrentSession?.SelectSector(null);
                        else
                            Program.CurrentSession?.SelectSector(ReadInt(root, "sectorId"));
                        SendDashboard(ReadInt(root, "requestId"));
                    }
                    catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
                    {
                        ShowAccessDeniedAsync();
                        SendDashboard(ReadInt(root, "requestId"));
                    }
                    break;

                case "set_locale":
                    Program.SetCurrentLocale(locale);
                    SendLocale();
                    break;

                case "open:operadores":
                    if (!_authorization.IsAllowed(_user.Id, ModuleCodes.Operators, PermissionActions.View))
                        ShowAccessDeniedAsync();
                    else
                        OpenDialog(() => new HTMLFormOperators());
                    break;

                case "open:atribuir":
                    if (!CanOpen(ModuleCodes.AccessControl, PermissionActions.Administer))
                        ShowAccessDeniedAsync();
                    else
                        OpenDialog(() => new FormAssignments(_user));
                    break;

                case "open:relatorios":
                    if (!CanOpen(ModuleCodes.Reports))
                        ShowAccessDeniedAsync();
                    else
                        OpenDialog(() => new HTMLFormReports(
                            _currentOperator,
                            _currentShift,
                            new HikitsuguiRepository(_factory),
                            new HikitsuguiReadRepository(_factory),
                            new OperatorRepository(_factory),
                            _factory
                        ));
                    break;

                case "open:presence":
                    if (!CanOpen(ModuleCodes.Presence))
                        ShowAccessDeniedAsync();
                    else
                        OpenDialog(() => new HTMLFormPresenceLayout(
                            _factory,
                            _user,
                            _currentShift.Id
                        ));
                    break;

                case "open:haidai":
                    if (!CanOpen(ModuleCodes.Haidai))
                        ShowAccessDeniedAsync();
                    else
                        OpenDialog(() => new HTMLFormHaidai(
                            _factory,
                            _user,
                            _currentOperator
                        ), dialogSectorId);
                    break;

                case "open:followup":
                    if (!CanOpen(ModuleCodes.FollowUp))
                        ShowAccessDeniedAsync();
                    else
                        OpenDialog(() => new HTMLFormFollowUp(
                            _factory,
                            _user,
                            _currentOperator
                        ));
                    break;

                case "open:tasks":
                    if (!CanOpen(ModuleCodes.Tasks))
                        ShowAccessDeniedAsync();
                    else
                        OpenDialog(() => new HTMLFormTasks(
                            _factory,
                            _user,
                            _currentOperator
                        ));
                    break;

                case "open:mastercard":
                    if (!CanOpen(ModuleCodes.MasterCard))
                        ShowAccessDeniedAsync();
                    else
                        OpenDialog(() => new HTMLFormMasterCard(
                            _factory,
                            _user,
                            _currentOperator
                        ));
                    break;

                case "open:apldh":
                    if (new TeamOps.Data.Services.AplDhService(_factory, _user.Id, Program.CurrentSession?.SelectedSectorId)
                        .Sector(PermissionActions.View) > 0)
                        OpenDialog(() => new AplDhForm(_factory, _user, false));
                    else ShowAccessDeniedAsync();
                    break;

                case "open:production":
                    if (!CanOpen(ModuleCodes.Production))
                        ShowAccessDeniedAsync();
                    else if (Program.CurrentSession?.SelectedSectorId is int selectedProductionSector &&
                             new TeamOps.Data.Services.AplDhService(_factory, _user.Id, selectedProductionSector)
                                 .Sector(PermissionActions.View) == selectedProductionSector)
                        OpenDialog(() => new AplDhForm(_factory, _user, false));
                    else
                        OpenDialog(() => new HTMLFormProductionMonitor(
                            _factory,
                            _user,
                            _currentOperator
                        ));
                    break;

                case "open:hikitsugui":
                    if (!CanOpen(ModuleCodes.Hikitsugui, PermissionActions.Create))
                        ShowAccessDeniedAsync();
                    else
                        OpenDialog(() => new HTMLHikitsuguiCreate(
                            _factory,
                            _user,
                            _currentOperator
                        ));
                    break;

                case "open:hikitsugui_read":
                    if (!CanOpen(ModuleCodes.Hikitsugui))
                        ShowAccessDeniedAsync();
                    else
                        OpenDialog(() => new HTMLHikitsuguiLeaderRead(
                            _factory,
                            _user,
                            _currentOperator
                        ));
                    break;

                case "open:sobradepeca":
                    if (!CanOpen(ModuleCodes.SobraDePeca))
                        ShowAccessDeniedAsync();
                    else
                        OpenDialog(() => new HTMLFormSobraDePeca(
                            _factory,
                            _user,
                            _currentOperator
                        ), dialogSectorId);
                    break;

                case "open:pr":
                    if (!CanOpen(ModuleCodes.PrCl, PermissionActions.Create))
                        ShowAccessDeniedAsync();
                    else
                        OpenDialog(() => new HTMLFormPrCl(_factory, _user, _currentOperator, isPr: true));
                    break;

                case "open:cl":
                    if (!CanOpen(ModuleCodes.PrCl, PermissionActions.Create))
                        ShowAccessDeniedAsync();
                    else
                        OpenDialog(() => new HTMLFormPrCl(_factory, _user, _currentOperator, isPr: false));
                    break;

                case "open:yukyu":
                    if (!CanOpen(ModuleCodes.PaidLeave))
                        ShowAccessDeniedAsync();
                    else
                        OpenDialog(() => new FormPaidLeaveTracking(
                            _user,
                            _currentOperator,
                            _currentShift,
                            _factory
                        ));
                    break;

                case "open:admin":
                    if (!_authorization.IsAllowed(_user.Id, ModuleCodes.Organization, PermissionActions.Administer))
                        ShowAccessDeniedAsync();
                    else
                        OpenDialog(() => new HTMLFormAdmin());
                    break;

                case "open:accesscontrol":
                    if (!_authorization.IsAllowed(_user.Id, ModuleCodes.AccessControl, PermissionActions.Administer))
                        ShowAccessDeniedAsync();
                    else
                        OpenDialog(() => new HTMLFormAccessControl());
                    break;
            }
        }

        private void SendDashboard(int requestId = 0)
        {
            if (!EnsureCurrentSession()) return;
            RefreshSectorSession();
            var resources = new DashboardAccessService(_factory)
                .DescribeResources(_user.Id, Program.CurrentSession?.SelectedSectorId, _hasOperationalIdentity)
                .Select(item => new
            {
                buttonId = item.ButtonId, key = item.Key, route = item.Route,
                available = item.Available, common = item.Common, sectors = item.Sectors
            }).ToArray();
            var errors = new List<string>();
            T? Load<T>(string module, Func<T> query)
            {
                try { return query(); }
                catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
                {
                    System.Diagnostics.Trace.TraceError($"Dashboard {module}: {ex}");
                    errors.Add(module);
                    return default;
                }
            }
            var tasks = !_hasOperationalIdentity || !CanOpen(ModuleCodes.Tasks) ? null : Load<object>(ModuleCodes.Tasks, () => new
            {
                count = GetOpenTasksForCurrentShift(), items = GetPendingTaskItems()
            });
            var master = !_hasOperationalIdentity || !CanOpen(ModuleCodes.MasterCard) ? null : Load<object>(ModuleCodes.MasterCard, () => new
            {
                inProgress = GetMasterCardCountByStatus("in_progress"),
                follow = GetMasterCardCountByStatus("follow"), items = GetPendingMasterCardItems()
            });
            PostJson(new
            {
                type = "init",
                requestId,
                user = _user.Name,
                locale = Program.CurrentLocale,
                operatorNamePt = _currentOperator.NameRomanji,
                operatorNameJp = string.IsNullOrWhiteSpace(_currentOperator.NameNihongo)
                    ? _currentOperator.NameRomanji
                    : _currentOperator.NameNihongo,
                hierarchyRank = Program.CurrentSession?.Access.HierarchyRank ?? 0,
                shiftNamePt = _currentShift.NamePt,
                shiftNameJp = string.IsNullOrWhiteSpace(_currentShift.NameJp)
                    ? _currentShift.NamePt
                    : _currentShift.NameJp,
                dateIso = DateTime.Now.ToString("O"),
                taskSummary = tasks,
                masterSummary = master,
                errors = errors.Distinct().ToArray(),
                resources,
                profileCode = Program.CurrentSession?.Access.ProfileCode ?? string.Empty,
                selectedSectorId = Program.CurrentSession?.SelectedSectorId,
                canUseAggregateScope = Program.CurrentSession?.CanUseAggregateScope ?? false,
                sectors = Program.CurrentSession?.Sectors.Select(sector => new
                {
                    id = sector.Id,
                    code = sector.Code,
                    namePt = sector.NamePt,
                    nameJp = sector.NameJp
                }).ToArray() ?? []
            });
        }

        private void SendLocale()
        {
            PostJson(new
            {
                type = "locale_changed",
                locale = Program.CurrentLocale
            });
        }

        private int GetOpenTasksForCurrentShift()
        {
            if (!CanOpen(ModuleCodes.Tasks))
                return 0;

            var sectorIds = GetDashboardSectorIds(ModuleCodes.Tasks);
            if (sectorIds.Length == 0)
                return 0;

            using var conn = _factory.CreateOpenConnection();

            var tasksTableExists = conn.ExecuteScalar<int>(
                @"SELECT COUNT(1)
                  FROM sqlite_master
                  WHERE type = 'table'
                    AND name = 'Tasks'"
            ) > 0;

            if (!tasksTableExists)
                throw new InvalidOperationException("Tasks schema unavailable.");

            return conn.ExecuteScalar<int>(
                @"SELECT COUNT(1)
                  FROM Tasks
                  WHERE ShiftId = @ShiftId
                    AND SectorId IN @SectorIds
                    AND Status NOT IN ('completed', 'cancelled')",
                new
                {
                    ShiftId = _currentShift.Id,
                    SectorIds = sectorIds
                }
            );
        }

        private IReadOnlyList<object> GetPendingTaskItems()
        {
            if (!CanOpen(ModuleCodes.Tasks))
                return Array.Empty<object>();

            var sectorIds = GetDashboardSectorIds(ModuleCodes.Tasks);
            if (sectorIds.Length == 0)
                return Array.Empty<object>();

            using var conn = _factory.CreateOpenConnection();

            var tasksTableExists = conn.ExecuteScalar<int>(
                @"SELECT COUNT(1)
                  FROM sqlite_master
                  WHERE type = 'table'
                    AND name = 'Tasks'"
            ) > 0;

            if (!tasksTableExists)
                throw new InvalidOperationException("Tasks schema unavailable.");

            return conn.Query<DashboardTaskPendingRow>(
                @"SELECT
                      t.Id, t.SectorId, sector.NamePt AS SectorNamePt, sector.NameJp AS SectorNameJp,
                      COALESCE(t.Description, '') AS Description,
                      substr(t.DueDate, 1, 10) AS DueDate,
                      COALESCE(t.Status, '') AS Status,
                      COALESCE(op.NameRomanji, t.AssigneeCodigoFJ, '') AS AssigneeNamePt,
                      COALESCE(NULLIF(op.NameNihongo, ''), op.NameRomanji, t.AssigneeCodigoFJ, '') AS AssigneeNameJp
                  FROM Tasks t
                  JOIN Sectors sector ON sector.Id = t.SectorId
                  LEFT JOIN Operators op ON op.CodigoFJ = t.AssigneeCodigoFJ
                  WHERE t.ShiftId = @ShiftId
                    AND t.SectorId IN @SectorIds
                    AND t.Status NOT IN ('completed', 'cancelled')
                  ORDER BY date(t.DueDate) ASC, t.Id DESC
                  LIMIT 6;",
                new
                {
                    ShiftId = _currentShift.Id,
                    SectorIds = sectorIds
                })
                .Select(item => new
                {
                    id = item.Id,
                    sectorId = item.SectorId, sectorNamePt = item.SectorNamePt, sectorNameJp = item.SectorNameJp,
                    description = item.Description,
                    dueDate = item.DueDate,
                    status = item.Status,
                    assigneeNamePt = item.AssigneeNamePt,
                    assigneeNameJp = item.AssigneeNameJp
                })
                .Cast<object>()
                .ToList();
        }

        private IReadOnlyList<object> GetPendingMasterCardItems()
        {
            if (!CanOpen(ModuleCodes.MasterCard))
                return Array.Empty<object>();

            var sectorIds = GetDashboardSectorIds(ModuleCodes.MasterCard);
            if (sectorIds.Length == 0)
                return Array.Empty<object>();

            using var conn = _factory.CreateOpenConnection();

            return conn.Query<DashboardMasterCardPendingRow>(
                @"SELECT
                      m.Id, m.SectorId, sector.NamePt AS SectorNamePt, sector.NameJp AS SectorNameJp,
                      COALESCE(op.NameRomanji, m.OperatorCodigoFJ, '') AS OperatorNamePt,
                      COALESCE(NULLIF(op.NameNihongo, ''), op.NameRomanji, m.OperatorCodigoFJ, '') AS OperatorNameJp,
                      COALESCE(eq.NamePt, eq.NameJp, '') AS EquipmentNamePt,
                      COALESCE(NULLIF(eq.NameJp, ''), eq.NamePt, '') AS EquipmentNameJp,
                      COALESCE(m.Status, '') AS Status,
                      COALESCE(substr(m.FollowDate, 1, 10), '') AS FollowDate
                  FROM MasterCards m
                  JOIN Sectors sector ON sector.Id = m.SectorId
                  LEFT JOIN Operators op ON op.CodigoFJ = m.OperatorCodigoFJ
                  LEFT JOIN Equipments eq ON eq.Id = m.EquipmentId
                  WHERE m.Status IN ('in_progress', 'follow')
                    AND m.SectorId IN @SectorIds
                  ORDER BY
                      CASE m.Status WHEN 'follow' THEN 0 ELSE 1 END,
                      date(COALESCE(m.FollowDate, m.StartDate)) ASC,
                      m.Id DESC
                  LIMIT 6;",
                new { SectorIds = sectorIds })
                .Select(item => new
                {
                    id = item.Id,
                    sectorId = item.SectorId, sectorNamePt = item.SectorNamePt, sectorNameJp = item.SectorNameJp,
                    operatorNamePt = item.OperatorNamePt,
                    operatorNameJp = item.OperatorNameJp,
                    equipmentNamePt = item.EquipmentNamePt,
                    equipmentNameJp = item.EquipmentNameJp,
                    status = item.Status,
                    followDate = item.FollowDate
                })
                .Cast<object>()
                .ToList();
        }

        private int GetMasterCardCountByStatus(string status)
        {
            if (!CanOpen(ModuleCodes.MasterCard))
                return 0;

            var sectorIds = GetDashboardSectorIds(ModuleCodes.MasterCard);
            if (sectorIds.Length == 0)
                return 0;

            using var conn = _factory.CreateOpenConnection();
            return conn.ExecuteScalar<int>(
                @"SELECT COUNT(1)
                  FROM MasterCards
                  WHERE Status = @Status
                    AND SectorId IN @SectorIds;",
                new { Status = status, SectorIds = sectorIds });
        }

        private int[] GetDashboardSectorIds(string moduleCode) =>
            _authorization.GetModuleContext(_user.Id, moduleCode, Program.CurrentSession?.SelectedSectorId)
                .AuthorizedSectorIds.ToArray();

        private bool CanOpen(string moduleCode, string actionCode = PermissionActions.View)
        {
            return new DashboardAccessService(_factory).CanOpen(
                _user.Id, moduleCode, actionCode, Program.CurrentSession?.SelectedSectorId);
        }

        private bool CanUseResource(DashboardResource resource) =>
            (!resource.RequiresOperationalIdentity || _hasOperationalIdentity)
            && CanOpen(resource.Module, resource.Action);

        private void RefreshSectorSession()
        {
            var access = _authorization.GetContext(_user.Id);
            Program.CurrentSession = new UserSession(access, _authorization.GetAuthorizedSectors(access),
                Program.CurrentSession?.SelectedSectorId);
        }

        private int? SelectResourceSector(string module, string action)
        {
            var applicable = _authorization.GetModuleContext(_user.Id, module, null, action).AuthorizedSectorIds;
            var sectors = Program.CurrentSession!.Sectors.Where(item => applicable.Contains(item.Id)).ToList();
            if (sectors.Count == 0) return null;
            if (sectors.Count == 1) return sectors[0].Id;
            using var dialog = new Form { Text = Program.CurrentLocale == "ja-JP" ? "セクターを選択" : "Selecione o setor",
                Width = 420, Height = 160, StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
            var choices = new ComboBox { Left = 16, Top = 16, Width = 365, DropDownStyle = ComboBoxStyle.DropDownList };
            choices.Items.AddRange(sectors.Select(item => (object)(Program.CurrentLocale == "ja-JP" ? item.NameJp : item.NamePt)).ToArray());
            var accept = new Button { Text = "OK", Left = 280, Top = 58, Width = 100, DialogResult = DialogResult.OK, Enabled = false };
            choices.SelectedIndexChanged += (_, _) => accept.Enabled = choices.SelectedIndex >= 0;
            dialog.Controls.AddRange([choices, accept]);
            dialog.AcceptButton = accept;
            return dialog.ShowDialog(this) == DialogResult.OK && choices.SelectedIndex >= 0
                ? sectors[choices.SelectedIndex].Id
                : null;
        }
        private void ShowAccessDenied()
        {
            MessageBox.Show(
                "Acesso negado. Permissao insuficiente.",
                "Acesso Negado",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );
        }

        private void ShowAccessDeniedAsync()
        {
            BeginInvoke(new Action(ShowAccessDenied));
        }

        private bool EnsureCurrentSession()
        {
            if (_sessionEnding)
                return false;

            try
            {
                _sessionValidation.DemandCurrent(_user);
                _authorization.GetContext(_user.Id);
                return true;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                _sessionEnding = true;
                ReturnToLogin = true;
                _sessionValidationTimer.Stop();
                Program.CurrentSession = null;
                Program.CurrentUser = null;

                foreach (Form ownedForm in OwnedForms)
                    ownedForm.Close();

                MessageBox.Show(
                    "Sua sessao foi encerrada. Entre novamente para continuar.",
                    "Sessao encerrada",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                BeginInvoke(new Action(Close));
                return false;
            }
        }

        private void OpenDialog(Func<Form> factory, int? dialogSectorId = null)
        {
            BeginInvoke(new Action(() =>
            {
                if (_sessionEnding || !EnsureCurrentSession()) return;
                var dashboardSession = Program.CurrentSession;
                try
                {
                    if (dialogSectorId.HasValue && dashboardSession != null)
                        Program.CurrentSession = new UserSession(dashboardSession.Access, dashboardSession.Sectors, dialogSectorId);
                    using var form = factory();
                    form.ShowDialog(this);
                }
                finally
                {
                    if (dialogSectorId.HasValue && !_sessionEnding)
                        Program.CurrentSession = dashboardSession;
                }
                SendDashboard();
            }));
        }

        private void LogOff()
        {
            if (_sessionEnding) return;
            _sessionEnding = true;
            ReturnToLogin = true;
            _sessionValidationTimer.Stop();
            Program.ClearSession();
            try
            {
                using var connection = _factory.CreateOpenConnection();
                connection.Execute(@"INSERT INTO SecurityAudit (ActorUserId, EventType, TargetType, TargetId, Details)
                    VALUES (@id, 'UserLoggedOff', 'User', @targetId, 'Interactive logoff');",
                    new { id = _user.Id, targetId = _user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or InvalidOperationException)
            {
                System.Diagnostics.Trace.TraceError($"Logoff audit unavailable: {ex.Message}");
            }
            finally
            {
                foreach (Form owned in OwnedForms.ToArray()) owned.Close();
                Close();
            }
        }

        private void PostJson(object payload)
        {
            var json = JsonSerializer.Serialize(payload);

            if (InvokeRequired)
            {
                BeginInvoke(new Action(() =>
                {
                    if (webViewDashboard.CoreWebView2 != null)
                        webViewDashboard.CoreWebView2.PostWebMessageAsJson(json);
                }));
                return;
            }

            if (webViewDashboard.CoreWebView2 != null)
                webViewDashboard.CoreWebView2.PostWebMessageAsJson(json);
        }

        private static string ReadAction(JsonElement root)
        {
            if (root.ValueKind == JsonValueKind.String)
                return root.GetString() ?? "";

            if (root.ValueKind == JsonValueKind.Object)
                return ReadString(root, "action");

            return "";
        }

        private static string ReadString(JsonElement root, string name)
        {
            return root.ValueKind == JsonValueKind.Object &&
                   root.TryGetProperty(name, out var prop)
                && prop.ValueKind == JsonValueKind.String
                ? prop.GetString() ?? ""
                : "";
        }

        private static int ReadInt(JsonElement root, string name)
        {
            return root.ValueKind == JsonValueKind.Object
                   && root.TryGetProperty(name, out var prop)
                   && prop.ValueKind == JsonValueKind.Number
                   && prop.TryGetInt32(out var value)
                ? value
                : 0;
        }

        private sealed class DashboardTaskPendingRow
        {
            public int Id { get; set; }
            public int SectorId { get; set; }
            public string SectorNamePt { get; set; } = string.Empty;
            public string SectorNameJp { get; set; } = string.Empty;
            public string Description { get; set; } = string.Empty;
            public string DueDate { get; set; } = string.Empty;
            public string Status { get; set; } = string.Empty;
            public string AssigneeNamePt { get; set; } = string.Empty;
            public string AssigneeNameJp { get; set; } = string.Empty;
        }

        private sealed class DashboardMasterCardPendingRow
        {
            public int Id { get; set; }
            public int SectorId { get; set; }
            public string SectorNamePt { get; set; } = string.Empty;
            public string SectorNameJp { get; set; } = string.Empty;
            public string OperatorNamePt { get; set; } = string.Empty;
            public string OperatorNameJp { get; set; } = string.Empty;
            public string EquipmentNamePt { get; set; } = string.Empty;
            public string EquipmentNameJp { get; set; } = string.Empty;
            public string Status { get; set; } = string.Empty;
            public string FollowDate { get; set; } = string.Empty;
        }
    }
}
