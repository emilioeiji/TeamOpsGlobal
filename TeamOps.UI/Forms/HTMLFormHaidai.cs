using Microsoft.Web.WebView2.Core;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;
using TeamOps.Core.Entities;
using TeamOps.Core.Security;
using TeamOps.Data.Db;
using TeamOps.Data.Security;
using TeamOps.UI.Services;

namespace TeamOps.UI.Forms
{
    public sealed class HTMLFormHaidai : Form
    {
        private readonly User _currentUser;
        private readonly Operator _currentOperator;
        private readonly SqliteConnectionFactory _factory;
        private readonly HaidaiModuleService _service;
        private readonly AuthorizationService _authorization;
        private readonly Microsoft.Web.WebView2.WinForms.WebView2 _webView;

        public HTMLFormHaidai(
            SqliteConnectionFactory factory,
            User currentUser,
            Operator currentOperator)
        {
            _currentUser = currentUser;
            _currentOperator = currentOperator;
            _factory = factory;
            _service = new HaidaiModuleService(factory);
            _authorization = new AuthorizationService(factory);

            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Text = L("Haidai", "Haidai");
            WindowState = FormWindowState.Maximized;
            Width = 1480;
            Height = 940;
            StartPosition = FormStartPosition.CenterParent;

            _webView = new Microsoft.Web.WebView2.WinForms.WebView2
            {
                Dock = DockStyle.Fill
            };

            Controls.Add(_webView);
            InitializeWebView();
        }

        private bool _allowClose, _editorReady;
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (!_editorReady || _allowClose || e.Cancel || e.CloseReason != CloseReason.UserClosing ||
                _webView.CoreWebView2 is not { } core || core.Source != "https://app/index.html") return;
            e.Cancel = true;
            PostJson(new { type = "request_close" });
        }

        private async void InitializeWebView()
        {
            _service.RefreshSectorTopology();

            await _webView.EnsureCoreWebView2Async(null);

            var core = _webView.CoreWebView2;
            core.Settings.IsWebMessageEnabled = true;
            core.Settings.AreDefaultScriptDialogsEnabled = true;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.AreDevToolsEnabled = true;
            core.WebMessageReceived += WebMessageReceived;

            core.SetVirtualHostNameToFolderMapping(
                "app",
                Path.Combine(Application.StartupPath, "ui", "haidai"),
                CoreWebView2HostResourceAccessKind.Allow);

            core.Navigate("https://app/index.html");
        }

        private async void WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                using var json = JsonDocument.Parse(e.WebMessageAsJson);
                var root = json.RootElement;
                var action = ReadString(root, "action");

                switch (action)
                {
                    case "allow_close":
                        _allowClose = true;
                        BeginInvoke(new Action(Close));
                        break;
                    case "previous_plan":
                        var previous = new DateTime(ReadInt(root, "year"), ReadInt(root, "month"), 1).AddMonths(-1);
                        SendMonthlyPlan(previous.Year, previous.Month, ReadInt(root, "shiftId"), ReadInt(root, "sectorId"), true);
                        break;
                    case "load":
                        _editorReady = true;
                        SendInit();
                        break;

                    case "load_month_plan":
                        SendMonthlyPlan(
                            ReadInt(root, "year", DateTime.Today.Year),
                            ReadInt(root, "month", DateTime.Today.Month),
                            ReadInt(root, "shiftId"),
                            ReadInt(root, "sectorId"));
                        break;

                    case "refresh":
                        SendBoard(ReadDate(root, "date"), ReadInt(root, "shiftId"), ReadInt(root, "sectorId"));
                        break;

                    case "save_month_plan":
                        SaveMonthlyPlan(root);
                        break;

                    case "save_assignment":
                        SaveAssignment(root);
                        break;

                    case "mark_exception":
                        MarkException(root);
                        break;

                    case "clear_exception":
                        var clearDate = ReadDate(root, "date");
                        var clearShiftId = ReadInt(root, "shiftId");
                        var clearSectorId = ReadInt(root, "sectorId");
                        Demand(PermissionActions.Edit, clearSectorId);
                        var clearOperatorCodigoFJ = ReadString(root, "operatorCodigoFJ");
                        DemandOperator(PermissionActions.Edit, clearOperatorCodigoFJ);
                        _service.ClearException(clearDate, clearOperatorCodigoFJ);
                        SendBoard(clearDate, clearShiftId, clearSectorId);
                        SendMonthlyPlan(clearDate.Year, clearDate.Month, clearShiftId, clearSectorId);
                        PostNotify(L("Excecao removida.", "Exception cleared."));
                        break;

                    case "register_movement":
                        RegisterMovement(root);
                        break;

                    case "delete_movement":
                        DeleteMovement(root);
                        break;

                    case "restore_lineup":
                        var restoreDate = ReadDate(root, "date");
                        var restoreShiftId = ReadInt(root, "shiftId");
                        var restoreSectorId = ReadInt(root, "sectorId");
                        Demand(PermissionActions.Edit, restoreSectorId);
                        DemandOperator(PermissionActions.Edit, ReadString(root, "operatorCodigoFJ"));
                        _service.RestoreLineup(
                            restoreDate,
                            restoreShiftId,
                            restoreSectorId,
                            ReadString(root, "operatorCodigoFJ"));
                        SendBoard(restoreDate, restoreShiftId, restoreSectorId);
                        SendMonthlyPlan(restoreDate.Year, restoreDate.Month, restoreShiftId, restoreSectorId);
                        PostNotify(L("Operador recolocado na linha.", "Operator restored to lineup."));
                        break;

                    case "export_html":
                        await ExportHtmlAsync(root);
                        break;

                    case "preview_html":
                        PreviewHtml(root);
                        break;

                    case "load_display_settings":
                        SendDisplaySettings(ReadInt(root, "sectorId"));
                        break;
                }
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                PostJson(new
                {
                    type = "error",
                    message = ex.Message
                });
            }
        }

        private void SendInit()
        {
            _authorization.Demand(_currentUser.Id, ModuleCodes.Haidai, PermissionActions.View);
            var authorizedSectorIds = _authorization.GetModuleContext(_currentUser.Id, ModuleCodes.Haidai, null).AuthorizedSectorIds;
            var editable = _authorization.GetModuleContext(_currentUser.Id, ModuleCodes.Haidai, null, PermissionActions.Edit).AuthorizedSectorIds;
            var defaultSectorId = Program.CurrentSession?.SelectedSectorId
                ?? (authorizedSectorIds.Contains(_currentOperator.SectorId)
                    ? _currentOperator.SectorId
                    : authorizedSectorIds.FirstOrDefault());
            var init = _service.GetInitialPayload(_currentOperator.ShiftId, defaultSectorId);
            var sharedTopologyEnabled = init.SharedSectorTopology.IsEnabled
                && init.SharedSectorTopology.SharedSectorId.HasValue
                && authorizedSectorIds.Contains(init.SharedSectorTopology.SharedSectorId.Value)
                && init.SharedSectorTopology.MemberSectorIds.All(authorizedSectorIds.Contains);

            PostJson(new
            {
                type = "init",
                data = new
                {
                    locale = Program.CurrentLocale,
                    userId = _currentUser.Id,
                    currentUser = _currentUser.Name,
                    currentOperatorName = _currentOperator.NameRomanji,
                    sharedSectorTopology = new
                    {
                        isEnabled = sharedTopologyEnabled,
                        sharedSectorId = init.SharedSectorTopology.SharedSectorId,
                        memberSectorIds = init.SharedSectorTopology.MemberSectorIds
                    },
                    defaults = new
                    {
                        dateIso = init.DateIso,
                        monthIso = init.DateIso.Length >= 7 ? init.DateIso[..7] : DateTime.Today.ToString("yyyy-MM"),
                        shiftId = init.ShiftId,
                        sectorId = init.SectorId
                    },
                    displaySettings = ToDisplaySettingsPayload(_service.GetDisplaySettings(init.SectorId)),
                    shifts = init.Shifts.Select(item => new { id = item.Id, name = item.Name }),
                    sectors = init.Sectors
                        .Where(item => authorizedSectorIds.Contains(item.Id))
                        .Select(item => new { id = item.Id, name = item.Name, canEdit = editable.Contains(item.Id) }),
                    locals = init.Locals
                        .Where(item => authorizedSectorIds.Contains(item.SectorId))
                        .Select(item => new
                    {
                        id = item.Id,
                        sectorId = item.SectorId,
                        name = item.Name,
                        area = Program.CurrentLocale == "ja-JP" && item.AreaJp.Length > 0 ? item.AreaJp : item.AreaPt,
                        shortCode = item.ShortCode
                    }),
                    operators = init.Operators
                        .Where(item => authorizedSectorIds.Contains(item.SectorId) || item.LinkedSectorIds.Any(authorizedSectorIds.Contains))
                        .Select(item => new
                    {
                        linkedSectorIds = item.LinkedSectorIds.Where(authorizedSectorIds.Contains),
                        codigoFJ = item.CodigoFJ,
                        name = item.Name,
                        sectorId = item.SectorId,
                        shiftId = item.ShiftId,
                        groupId = item.GroupId,
                        groupName = item.GroupName,
                        trainer = item.Trainer,
                        canLead = item.CanLead,
                        isLeader = item.IsLeader
                    })
                }
            });
        }

        private void SendMonthlyPlan(int year, int month, int shiftId, int sectorId, bool previous = false)
        {
            if (shiftId <= 0)
            {
                throw new InvalidOperationException(L("Selecione um turno valido.", "Valid shift required."));
            }

            if (sectorId <= 0)
            {
                throw new InvalidOperationException(L("Selecione um setor valido.", "Valid sector required."));
            }

            Demand(PermissionActions.View, sectorId);

            var plan = _service.GetMonthlyPlan(
                year,
                month,
                shiftId,
                sectorId,
                _authorization.GetModuleContext(_currentUser.Id, ModuleCodes.Haidai, null).AuthorizedSectorIds);

            PostJson(new
            {
                type = previous ? "previous_plan" : "month_plan",
                data = new
                {
                    year = plan.Year,
                    month = plan.Month,
                    monthIso = $"{plan.Year:0000}-{plan.Month:00}",
                    shiftId = plan.ShiftId,
                    sectorId = plan.SectorId,
                    days = plan.Days,
                    groups = plan.Groups.Select(group => new
                    {
                        groupId = group.GroupId,
                        groupName = group.GroupName,
                        operatorCount = group.Operators.Count,
                        operators = group.Operators.Select(op => new
                        {
                            codigoFJ = op.CodigoFJ,
                            name = op.Name,
                            nameJp = op.NameJp,
                            groupId = op.GroupId,
                            groupName = op.GroupName,
                            cells = op.Cells.Select(cell => new
                            {
                                day = cell.Day,
                                assignmentCode = cell.AssignmentCode,
                                localId = cell.LocalId,
                                isTrainee = cell.IsTrainee,
                                isLineupActive = cell.IsLineupActive,
                                isHolidayWork = cell.IsHolidayWork,
                                pairKey = cell.PairKey,
                                hasTrainer = cell.HasTrainer,
                                countsTowardKousu = cell.CountsTowardKousu,
                                status = cell.Status, sourceSectorId = cell.SourceSectorId, isRelief = cell.IsRelief, revision = cell.Revision
                            })
                        })
                    })
                }
            });
        }

        private void SendBoard(DateTime date, int shiftId, int sectorId)
        {
            if (shiftId <= 0)
            {
                throw new InvalidOperationException(L("Selecione um turno valido.", "Valid shift required."));
            }

            if (sectorId <= 0)
            {
                throw new InvalidOperationException(L("Selecione um setor valido.", "Valid sector required."));
            }

            Demand(PermissionActions.View, sectorId);

            var board = _service.GetBoard(
                date,
                shiftId,
                sectorId,
                _authorization.GetModuleContext(_currentUser.Id, ModuleCodes.Haidai, null).AuthorizedSectorIds);

            PostJson(new
            {
                type = "board",
                data = new
                {
                    dateIso = board.DateIso, lineLeaders = board.LineLeaders,
                    shiftId = board.ShiftId,
                    sectorId = board.SectorId,
                    summary = new
                    {
                        operatorCount = board.Summary.OperatorCount,
                        assignedCount = board.Summary.AssignedCount,
                        yukyuCount = board.Summary.YukyuCount,
                        faltaCount = board.Summary.FaltaCount,
                        lateCount = board.Summary.LateCount,
                        earlyLeaveCount = board.Summary.EarlyLeaveCount,
                        traineeCount = board.Summary.TraineeCount,
                        pairCount = board.Summary.PairCount
                    },
                    areaTotals = board.AreaTotals.Select(item => new
                    {
                        area = item.Area,
                        operatorCount = item.OperatorCount
                    }),
                    groups = board.Groups.Select(group => new
                    {
                        groupId = group.GroupId,
                        groupName = group.GroupName,
                        operatorCount = group.OperatorCount,
                        rows = group.Rows.Select(row => new
                        {
                            codigoFJ = row.CodigoFJ,
                            name = row.Name,
                            nameJp = row.NameJp,
                            groupId = row.GroupId,
                            groupName = row.GroupName,
                            trainer = row.Trainer,
                            isLeader = row.IsLeader,
                            localId = row.LocalId,
                            localName = row.LocalName,
                            localShortCode = row.LocalShortCode,
                            assignmentCode = row.AssignmentCode,
                            storedAssignmentCode = row.StoredAssignmentCode,
                            pairKey = row.PairKey,
                            isTrainee = row.IsTrainee,
                            trainerCodigoFJ = row.TrainerCodigoFJ,
                            countsTowardKousu = row.CountsTowardKousu,
                            isLineupActive = row.IsLineupActive,
                            isHolidayWork = row.IsHolidayWork,
                            notes = row.Notes,
                            exceptionMotiveId = row.ExceptionMotiveId,
                            exceptionMotiveName = row.ExceptionMotiveName,
                            exceptionNotes = row.ExceptionNotes,
                            status = row.Status,
                            movementSummary = row.MovementSummary,
                            movementCount = row.MovementCount,
                            movements = row.Movements.Select(movement => new
                            {
                                id = movement.Id,
                                movementType = movement.MovementType,
                                eventTime = movement.EventTime,
                                eventDateTime = movement.EventDateTime,
                                assignmentCode = movement.AssignmentCode,
                                pairKey = movement.PairKey,
                                replacementOperatorCodigoFJ = movement.ReplacementOperatorCodigoFJ,
                                reason = movement.Reason,
                                createdAt = movement.CreatedAt
                            })
                        })
                    })
                }
            });
        }

        private void SaveMonthlyPlan(JsonElement root)
        {
            var year = ReadInt(root, "year", DateTime.Today.Year);
            var month = ReadInt(root, "month", DateTime.Today.Month);
            var shiftId = ReadInt(root, "shiftId");
            var sectorId = ReadInt(root, "sectorId");
            Demand(PermissionActions.Edit, sectorId);

            var cells = new List<HaidaiMonthlySaveCell>();
            if (root.TryGetProperty("cells", out var cellArray) && cellArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in cellArray.EnumerateArray())
                {
                    var operatorCodigoFJ = ReadString(item, "operatorCodigoFJ");
                    var day = ReadInt(item, "day");
                    if (string.IsNullOrWhiteSpace(operatorCodigoFJ) || day <= 0)
                    {
                        continue;
                    }

                    cells.Add(new HaidaiMonthlySaveCell(
                        operatorCodigoFJ,
                        day,
                        ReadString(item, "assignmentCode"),
                        ReadBool(item, "isHolidayWork"),
                        item.TryGetProperty("targetLocalId", out var target) ? target.GetInt32() : 0,
                        item.TryGetProperty("revision", out var revision) ? revision.GetString() : null));
                }
            }

            _service.SaveMonthlyPlan(
                new HaidaiMonthlySaveRequest(year, month, shiftId, sectorId, cells),
                _authorization.GetModuleContext(_currentUser.Id, ModuleCodes.Haidai, null, PermissionActions.Edit).AuthorizedSectorIds);
            SendMonthlyPlan(year, month, shiftId, sectorId);
            SendBoard(ReadDate(root, "selectedDate"), shiftId, sectorId);
            PostJson(new { type = "month_saved", sectorId });
            PostNotify(L("Plano mensal salvo.", "Monthly plan saved."));
        }

        private void SaveAssignment(JsonElement root)
        {
            var date = ReadDate(root, "date");
            var shiftId = ReadInt(root, "shiftId");
            var sectorId = ReadInt(root, "sectorId");
            Demand(PermissionActions.Edit, sectorId);

            _service.SaveAssignment(
                new HaidaiSaveAssignmentRequest(
                    date,
                    shiftId,
                    sectorId,
                    ReadString(root, "operatorCodigoFJ"),
                    ReadNullableInt(root, "localId"),
                    ReadString(root, "assignmentCode"),
                    ReadString(root, "pairKey"),
                    ReadBool(root, "isTrainee"),
                    ReadString(root, "trainerCodigoFJ"),
                    ReadBool(root, "countsTowardKousu", true),
                    ReadString(root, "notes"),
                    ReadBool(root, "isHolidayWork"),
                    ReadBool(root, "applyPairToMonth")),
                _authorization.GetModuleContext(_currentUser.Id, ModuleCodes.Haidai, null).AuthorizedSectorIds);

            SendBoard(date, shiftId, sectorId);
            SendMonthlyPlan(date.Year, date.Month, shiftId, sectorId);
            PostJson(new { type = "day_saved", sectorId });
            PostNotify(
                ReadBool(root, "applyPairToMonth")
                    ? L("Escala salva e dupla fixada no mes.", "Assignment saved and pair fixed for the month.")
                    : L("Escala do dia salva.", "Daily assignment saved."));
        }

        private void MarkException(JsonElement root)
        {
            var motiveId = ReadInt(root, "motiveId");
            var date = ReadDate(root, "date");
            var shiftId = ReadInt(root, "shiftId");
            var sectorId = ReadInt(root, "sectorId");
            Demand(PermissionActions.Edit, sectorId);
            DemandOperator(PermissionActions.Edit, ReadString(root, "operatorCodigoFJ"));
            if (motiveId != 1 && motiveId != 2)
            {
                throw new InvalidOperationException(L("Motivo invalido.", "Invalid motive."));
            }

            _service.UpsertException(
                date,
                ReadString(root, "operatorCodigoFJ"),
                motiveId,
                ReadString(root, "notes"),
                _currentOperator.CodigoFJ);

            SendBoard(date, shiftId, sectorId);
            SendMonthlyPlan(date.Year, date.Month, shiftId, sectorId);
            PostNotify(
                motiveId == 1
                    ? L("Yukyu enviado para o Todoke como pendente.", "Yukyu sent to Todoke as pending.")
                    : L("Falta enviada para o Todoke como pendente.", "Absence sent to Todoke as pending."));
        }

        private void RegisterMovement(JsonElement root)
        {
            var movementType = ReadString(root, "movementType");
            var date = ReadDate(root, "date");
            var shiftId = ReadInt(root, "shiftId");
            var sectorId = ReadInt(root, "sectorId");
            Demand(PermissionActions.Edit, sectorId);
            DemandOperator(PermissionActions.Edit, ReadString(root, "operatorCodigoFJ"));
            var replacementOperatorCodigoFJ = ReadString(root, "replacementOperatorCodigoFJ");
            if (!string.IsNullOrWhiteSpace(replacementOperatorCodigoFJ))
                DemandOperator(PermissionActions.Edit, replacementOperatorCodigoFJ);
            DemandLocal(PermissionActions.Edit, ReadNullableInt(root, "localId"));
            if (movementType != "late" && movementType != "early_leave")
            {
                throw new InvalidOperationException(L("Movimento invalido.", "Invalid movement."));
            }

            _service.RegisterMovement(
                new HaidaiMovementRequest(
                    date,
                    shiftId,
                    sectorId,
                    ReadString(root, "operatorCodigoFJ"),
                    ReadNullableInt(root, "movementId"),
                    movementType,
                    ReadString(root, "eventTime"),
                    replacementOperatorCodigoFJ,
                    ReadNullableInt(root, "localId"),
                    ReadString(root, "assignmentCode"),
                    ReadString(root, "pairKey"),
                    ReadString(root, "reason"),
                    _currentOperator.CodigoFJ));

            SendBoard(date, shiftId, sectorId);
            SendMonthlyPlan(date.Year, date.Month, shiftId, sectorId);
            PostNotify(
                movementType == "late"
                    ? L("Atraso registrado e enviado ao Todoke como pendente.", "Late arrival registered and sent to Todoke as pending.")
                    : L("Saida antecipada registrada e enviada ao Todoke como pendente.", "Early leave registered and sent to Todoke as pending."));
        }

        private void DeleteMovement(JsonElement root)
        {
            var date = ReadDate(root, "date");
            var shiftId = ReadInt(root, "shiftId");
            var sectorId = ReadInt(root, "sectorId");
            Demand(PermissionActions.Edit, sectorId);
            DemandOperator(PermissionActions.Edit, ReadString(root, "operatorCodigoFJ"));
            var movementId = ReadInt(root, "movementId");
            if (movementId <= 0)
            {
                throw new InvalidOperationException(L("Movimento invalido.", "Invalid movement."));
            }

            _service.DeleteMovement(
                date,
                shiftId,
                sectorId,
                ReadString(root, "operatorCodigoFJ"),
                movementId);

            SendBoard(date, shiftId, sectorId);
            SendMonthlyPlan(date.Year, date.Month, shiftId, sectorId);
            PostNotify(L("Movimento removido com sucesso.", "Movement removed."));
        }

        private async Task ExportHtmlAsync(JsonElement root)
        {
            var sectorId = ReadInt(root, "sectorId");
            Demand(PermissionActions.Export, sectorId);
            var displaySettings = ReadDisplaySettings(root, sectorId);
            PersistDisplaySettingsWhenAllowed(displaySettings, sectorId);
            var date = ReadDate(root, "date");
            var shift = ReadNullableInt(root, "shiftId");
            var locale = Program.CurrentLocale;
            var result = await Task.Run(() => new HaidaiModuleService(_factory).ExportSector(
                date, sectorId,
                _authorization.GetModuleContext(_currentUser.Id, ModuleCodes.Haidai, null, PermissionActions.Export).AuthorizedSectorIds,
                displaySettings, shiftId: shift, locale: locale));
            if (IsDisposed) return;

            PostJson(new
            {
                type = "export_result",
                data = new
                {
                    message = L("Arquivos exportados com sucesso.", "ファイルを出力しました。"),
                    directory = result.Directory,
                    files = result.Files
                }
            });
        }

        private void PreviewHtml(JsonElement root)
        {
            var sectorId = ReadInt(root, "sectorId");
            Demand(PermissionActions.View, sectorId);
            var displaySettings = ReadDisplaySettings(root, sectorId);
            PersistDisplaySettingsWhenAllowed(displaySettings, sectorId);
            var result = _service.CreatePreview(
                ReadDate(root, "date"),
                ReadInt(root, "shiftId"),
                sectorId,
                _authorization.GetModuleContext(_currentUser.Id, ModuleCodes.Haidai, null).AuthorizedSectorIds,
                displaySettings,
                Program.CurrentLocale);

            using var preview = new HTMLFormHaidaiPreview(
                result.FilePath,
                result.ReferenceWidth,
                result.ReferenceHeight);
            preview.ShowDialog(this);
            PostJson(new { type = "preview_closed" });
        }

        private void SendDisplaySettings(int sectorId)
        {
            Demand(PermissionActions.View, sectorId);
            PostJson(new
            {
                type = "display_settings",
                data = ToDisplaySettingsPayload(_service.GetDisplaySettings(sectorId))
            });
        }

        private HaidaiDisplaySettings ReadDisplaySettings(JsonElement root, int sectorId)
        {
            return new HaidaiDisplaySettings(
                sectorId,
                ReadInt(root, "referenceWidth", 3840),
                ReadInt(root, "referenceHeight", 2160),
                _service.GetDisplaySettings(sectorId).RotationSeconds);
        }

        private void PersistDisplaySettingsWhenAllowed(HaidaiDisplaySettings settings, int sectorId)
        {
            if (_authorization.IsAllowed(_currentUser.Id, ModuleCodes.Haidai, PermissionActions.Edit, sectorId))
            {
                _service.SaveDisplaySettings(settings);
            }
        }

        private static object ToDisplaySettingsPayload(HaidaiDisplaySettings settings) => new
        {
            sectorId = settings.SectorId,
            referenceWidth = settings.ReferenceWidth,
            referenceHeight = settings.ReferenceHeight
        };

        private void PostNotify(string message)
        {
            PostJson(new
            {
                type = "notify",
                data = new
                {
                    message
                }
            });
        }

        private void Demand(string action, int sectorId)
        {
            var sectors = _authorization.GetModuleContext(_currentUser.Id, ModuleCodes.Haidai,
                null, action).AuthorizedSectorIds;
            if (!sectors.Contains(sectorId))
                throw new UnauthorizedAccessException(L("Setor fora do escopo autorizado.", "許可された範囲外のセクターです。"));
        }

        private void DemandOperator(string action, string codigoFJ)
        {
            using var conn = _factory.CreateOpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT SectorId
                FROM Operators
                WHERE CodigoFJ = @codigoFJ
                  AND Status = 1
                LIMIT 1;";
            cmd.Parameters.AddWithValue("@codigoFJ", codigoFJ?.Trim() ?? string.Empty);
            var value = cmd.ExecuteScalar()
                ?? throw new InvalidOperationException(L("Operador nao encontrado.", "Operator not found."));
            _authorization.Demand(_currentUser.Id, ModuleCodes.Haidai, action, Convert.ToInt32(value));
        }

        private void DemandLocal(string action, int? localId)
        {
            if (!localId.HasValue || localId.Value <= 0)
                return;

            using var conn = _factory.CreateOpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT SectorId FROM Locals WHERE Id = @localId LIMIT 1;";
            cmd.Parameters.AddWithValue("@localId", localId.Value);
            var value = cmd.ExecuteScalar()
                ?? throw new InvalidOperationException(L("Local nao encontrado.", "Location not found."));
            Demand(action, Convert.ToInt32(value));
        }

        private void PostJson(object payload)
        {
            var json = JsonSerializer.Serialize(payload);

            if (InvokeRequired)
            {
                BeginInvoke(new Action(() =>
                {
                    if (_webView.CoreWebView2 != null)
                    {
                        _webView.CoreWebView2.PostWebMessageAsJson(json);
                    }
                }));
                return;
            }

            if (_webView.CoreWebView2 != null)
            {
                _webView.CoreWebView2.PostWebMessageAsJson(json);
            }
        }

        private static string ReadString(JsonElement root, string propertyName)
        {
            return root.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
                ? prop.GetString() ?? string.Empty
                : string.Empty;
        }

        private static int ReadInt(JsonElement root, string propertyName, int defaultValue = 0)
        {
            if (!root.TryGetProperty(propertyName, out var prop))
            {
                return defaultValue;
            }

            return prop.ValueKind switch
            {
                JsonValueKind.Number => prop.GetInt32(),
                JsonValueKind.String when int.TryParse(prop.GetString(), out var parsed) => parsed,
                _ => defaultValue
            };
        }

        private static int? ReadNullableInt(JsonElement root, string propertyName)
        {
            if (!root.TryGetProperty(propertyName, out var prop))
            {
                return null;
            }

            return prop.ValueKind switch
            {
                JsonValueKind.Number => prop.GetInt32(),
                JsonValueKind.String when int.TryParse(prop.GetString(), out var parsed) => parsed,
                _ => null
            };
        }

        private static bool ReadBool(JsonElement root, string propertyName, bool defaultValue = false)
        {
            if (!root.TryGetProperty(propertyName, out var prop))
            {
                return defaultValue;
            }

            return prop.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String when bool.TryParse(prop.GetString(), out var parsed) => parsed,
                JsonValueKind.Number => prop.GetInt32() != 0,
                _ => defaultValue
            };
        }

        private static DateTime ReadDate(JsonElement root, string propertyName)
        {
            var raw = ReadString(root, propertyName);
            if (DateTime.TryParseExact(raw, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var parsed))
            {
                return parsed;
            }

            return DateTime.Today;
        }

        private static string L(string pt, string jp)
        {
            return string.Equals(Program.CurrentLocale, "ja-JP", StringComparison.OrdinalIgnoreCase)
                ? jp
                : pt;
        }
    }
}
