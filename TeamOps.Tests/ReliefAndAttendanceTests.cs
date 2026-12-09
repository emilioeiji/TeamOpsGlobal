using TeamOps.Core.Common;
using Dapper;
using TeamOps.UI.Services;
using Xunit;

namespace TeamOps.Tests;

public sealed class ReliefAndAttendanceTests
{
    [Fact]
    public void MonthlyPlannerRoundTripsThirtyOperatorsAndRollsBackStaleBatch()
    {
        using var db = new DatabaseTestContext();
        using var conn = db.Factory.CreateOpenConnection();
        var sector = conn.QuerySingle<int>("SELECT Id FROM Sectors WHERE Code='DAD'");
        conn.Execute("""
            INSERT OR IGNORE INTO Shifts(Id,NamePt,NameJp) VALUES(2,'Noite','夜勤');
            INSERT OR IGNORE INTO Groups(Id,NamePt,NameJp) VALUES(1,'Equipe','組');
            INSERT INTO Locals(NamePt,NameJp,ShortCode,SectorId) VALUES('Posto','工程','P01',@sector);
            """, new { sector });
        conn.Execute("""
            INSERT INTO Operators(CodigoFJ,NameRomanji,NameNihongo,ShiftId,GroupId,SectorId,StartDate,OperatorType)
            VALUES(@fj,@fj,'作業者',2,1,@sector,'2020-01-01','Regular');
            """, Enumerable.Range(1,30).Select(i => new { fj = $"HAI-{i:00}", sector }));
        var service = new HaidaiModuleService(db.Factory);
        Assert.Contains(service.GetInitialPayload(2,sector).Locals, l => l.SectorId == sector && l.ShortCode == "P01");
        HaidaiMonthlyOperatorPlan[] ReadMonth() => service.GetMonthlyPlan(2026,12,2,sector,[sector]).Groups
            .SelectMany(g => g.Operators).Where(o => o.CodigoFJ.StartsWith("HAI-")).ToArray();
        conn.Execute("UPDATE Operators SET IsLeader=1 WHERE CodigoFJ='HAI-01'");
        void Assign(string fj,string value) =>
            service.SaveMonthlyPlan(new(2026,12,2,sector,[new(fj,1,value,false)]),[sector]);
        Assign("HAI-01","P01");
        Assign("HAI-01","kL");
        var leader=ReadMonth().Single(x=>x.CodigoFJ=="HAI-01").Cells[0];
        Assert.Null(leader.LocalId);
        Assert.Equal("KL",leader.AssignmentCode);
        Assert.Throws<InvalidOperationException>(()=>Assign("HAI-02","GL"));
        var local=conn.QuerySingle<int>("SELECT Id FROM Locals WHERE SectorId=@sector AND ShortCode='P01'",new{sector});
        service.SaveAssignment(new(new(2026,12,1),2,sector,"HAI-01",local,"gl","",false,"",false,"",false),[sector]);
        var board=service.GetBoard(new DateTime(2026,12,1),2,sector,[sector]);
        var gl=Assert.Single(HaidaiHtmlRenderer.Leaders(board));
        Assert.Null(gl.LocalId);
        Assert.False(gl.CountsTowardKousu);
        Assert.Equal("GL",gl.AssignmentCode);
        Assert.Equal(1,board.Summary.AssignedCount);
        Assert.Empty(board.Areas.SelectMany(a=>a.Locations).SelectMany(l=>l.Operators));
        Assign("HAI-01","KL");
        Assign("HAI-01","P01");
        Assert.Equal(local,ReadMonth().Single(x=>x.CodigoFJ=="HAI-01").Cells[0].LocalId);
        var edits = ReadMonth().SelectMany(o => o.Cells.Select(c =>
            new HaidaiMonthlySaveCell(o.CodigoFJ,c.Day,c.Day % 7 == 0 ? "休" : "P01",false,0,c.Revision))).ToArray();
        Assert.Equal(930,edits.Length);
        service.SaveMonthlyPlan(new(2026,12,2,sector,edits),[sector]);
        var saved = ReadMonth();
        Assert.Equal(810,saved.SelectMany(r => r.Cells).Count(c => c.AssignmentCode == "P01"));
        Assert.Equal(120,saved.SelectMany(r => r.Cells).Count(c => c.AssignmentCode == "休"));
        var first = saved[0];
        var changes = new HaidaiMonthlySaveCell[] {
            new(first.CodigoFJ,1,"休",false,0,first.Cells[0].Revision),
            new(first.CodigoFJ,2,"休",false,0,first.Cells[1].Revision)
        };
        service.SaveMonthlyPlan(new(2026,12,2,sector,[changes[1]]),[sector]);
        Assert.Throws<InvalidOperationException>(() => service.SaveMonthlyPlan(new(2026,12,2,sector,changes),[sector]));
        Assert.Equal("P01",ReadMonth().Single(o => o.CodigoFJ == first.CodigoFJ).Cells[0].AssignmentCode);
    }

    [Fact]
    public void ReliefUsesDestinationOnlyOnAssignedDate()
    {
        using var db = new DatabaseTestContext();
        using var conn = db.Factory.CreateOpenConnection();
        var home = conn.QuerySingle<int>("SELECT Id FROM Sectors WHERE Code='G-BARERU'");
        var dad = conn.QuerySingle<int>("SELECT Id FROM Sectors WHERE Code='DAD'");
        conn.Execute("""
            INSERT OR IGNORE INTO Shifts(Id, NamePt, NameJp) VALUES(2,'Noite','夜勤');
            INSERT OR IGNORE INTO Groups(Id,NamePt,NameJp) VALUES(1,'Grupo','組');
            INSERT INTO Operators(CodigoFJ,NameRomanji,NameNihongo,ShiftId,GroupId,SectorId,StartDate,OperatorType)
              VALUES('R','MASSOLA MARCELO','R',2,1,@home,'2020-01-01','Relief'),
                    ('S','OGAWA SIDNEY','S',2,1,@dad,'2020-01-01','Regular');
            INSERT INTO OperatorSectorAssignments(OperatorCodigoFJ,SectorId) VALUES('R',@dad);
            INSERT INTO Locals(NamePt,NameJp,ShortCode,SectorId) VALUES('Posto D','D','PD',@dad),('Posto G','G','PG',@home);
            """, new { home, dad });
        var service = new HaidaiModuleService(db.Factory);
        void Save(string fj, int sector, int day, string code, int permission) =>
            service.SaveMonthlyPlan(new(2026, 11, 2, sector, [new(fj, day, code, false)]), [permission]);
        Save("R", dad, 29, "PD", dad);
        Save("R", home, 30, "PG", home);
        Save("S", dad, 29, "PD", dad);
        var regular = service.GetMonthlyPlan(2026, 11, 2, dad, [dad]).Groups.SelectMany(g => g.Operators)
            .Single(o => o.CodigoFJ == "S").Cells.Single(c => c.Day == 29);
        var edit = new HaidaiMonthlySaveRequest(2026, 11, 2, dad, [new("S", 29, "休", false, 0, regular.Revision)]);
        service.SaveMonthlyPlan(edit, [dad]);
        Assert.Throws<InvalidOperationException>(() => service.SaveMonthlyPlan(edit, [dad]));
        Save("S", dad, 29, "PD", dad);
        Assert.Throws<InvalidOperationException>(() => Save("R", home, 29, "PG", home));
        Assert.Throws<UnauthorizedAccessException>(() => Save("S", home, 30, "PG", home));
        Assert.Throws<UnauthorizedAccessException>(() => Save("R", dad, 30, "PD", home));
        var third = conn.QuerySingle<int>("SELECT Id FROM Sectors WHERE Id NOT IN (@dad,@home) LIMIT 1", new { dad, home });
        Assert.Throws<UnauthorizedAccessException>(() => Save("R", third, 28, "", third));
        foreach (var (sector, day, code) in new[] { (dad, 29, "PD"), (home, 30, "PG") })
        {
            var plan = service.GetMonthlyPlan(2026, 11, 2, sector, [sector]);
            var relief = Assert.Single(plan.Groups.SelectMany(group => group.Operators), op => op.CodigoFJ == "R");
            Assert.Equal(code, relief.Cells.Single(cell => cell.Day == day).AssignmentCode);
            Assert.Equal(home, conn.QuerySingle<int>("SELECT SectorId FROM Operators WHERE CodigoFJ='R'"));
            var board = service.GetBoard(new DateTime(2026, 11, day), 2, sector, [sector]);
            Assert.Single(board.Groups.SelectMany(group => group.Rows), row => row.CodigoFJ == "R");
        }
        var scope = new[] { home, dad };
        var external = service.GetMonthlyPlan(2026, 11, 2, home, scope).Groups.SelectMany(g => g.Operators)
            .Single(o => o.CodigoFJ == "R").Cells.Single(c => c.Day == 29);
        Assert.Equal(dad, external.SourceSectorId);
        var local = conn.QuerySingle<int>("SELECT Id FROM Locals WHERE ShortCode='PG' AND SectorId=@home", new { home });
        var transfer = new HaidaiMonthlySaveRequest(2026,11,2,home,[new("R",29,"PG",false,local,external.Revision)]);
        Assert.Throws<UnauthorizedAccessException>(() => service.SaveMonthlyPlan(transfer,[home]));
        service.SaveMonthlyPlan(transfer,scope);
        Assert.Throws<InvalidOperationException>(() => service.SaveMonthlyPlan(transfer,scope));
        Assert.Equal(home,conn.QuerySingle<int>("SELECT SectorId FROM HaidaiAssignments WHERE OperatorCodigoFJ='R' AND ScheduleDate='2026-11-29'"));
        var target = conn.QuerySingle<int>("SELECT Id FROM Locals WHERE ShortCode='PD' AND SectorId=@dad", new { dad });
        var revision = service.GetMonthlyPlan(2026,11,2,home,scope).Groups.SelectMany(g => g.Operators)
            .Single(o => o.CodigoFJ == "R").Cells.Single(c => c.Day == 29).Revision;
        service.SaveMonthlyPlan(new(2026,11,2,home,[new("R",29,"PD",false,target,revision)]),scope);
        conn.Execute("""
            INSERT INTO HaidaiAreas(SectorId,Code,NamePt,NameJp,SortOrder,IsActive)
            VALUES(@dad,'EC','G-ECII','EC',1,1),(@dad,'B','Area B','B',2,1),(@dad,'C','Area C','C',3,1);
            UPDATE Locals SET NamePt='G-Area1',HaidaiAreaId=(SELECT Id FROM HaidaiAreas WHERE SectorId=@dad AND Code='EC')
            WHERE ShortCode='PD' AND SectorId=@dad;
            INSERT INTO Locals(NamePt,NameJp,ShortCode,SectorId,HaidaiAreaId)
            SELECT 'G-Area2','G2','G2',@dad,Id FROM HaidaiAreas WHERE SectorId=@dad AND Code='EC';
            INSERT INTO Locals(NamePt,NameJp,ShortCode,SectorId,HaidaiAreaId)
            SELECT NamePt,NameJp,Code,@dad,Id FROM HaidaiAreas WHERE SectorId=@dad AND Code IN ('B','C');
            """, new { dad });
        for (var i = 0; i < 42; i++)
        {
            var code = i < 40 ? "G2" : i == 40 ? "B" : "C";
            conn.Execute("""
                INSERT INTO Operators(CodigoFJ,NameRomanji,NameNihongo,ShiftId,GroupId,SectorId,StartDate)
                  VALUES(@fj,@name,@fj,2,1,@dad,'2020-01-01');
                INSERT INTO HaidaiAssignments(ScheduleDate,ShiftId,SectorId,OperatorCodigoFJ,LocalId,AssignmentCode)
                  SELECT '2026-11-29',2,@dad,@fj,Id,@code FROM Locals WHERE SectorId=@dad AND ShortCode=@code;
                """, new { fj = $"TV{i}", name = $"Operador com sobrenome extenso {i}", dad, code });
        }
        var export = Path.Combine(Path.GetDirectoryName(db.DatabasePath)!, "export");
        service.ExportToDirectory(export, new DateTime(2026, 11, 29), dad, [dad], shiftId: 2);
        Assert.Contains("<b>44</b>", File.ReadAllText(Path.Combine(export, "main.html")));
        Assert.DoesNotContain(service.GetBoard(new DateTime(2026, 11, 29), 2, home, [home]).Groups.SelectMany(g => g.Rows), r => r.CodigoFJ == "R");
    }

    [Fact]
    public void AssignedRolesCountWithoutClockInAndEmptyCellsDoNotEnterAttendance()
    {
        using var db = new DatabaseTestContext();
        using var conn = db.Factory.CreateOpenConnection();
        var sector = conn.QuerySingle<int>("SELECT Id FROM Sectors WHERE Code='APL'");
        conn.Execute("""
            INSERT OR IGNORE INTO Shifts(Id,NamePt,NameJp) VALUES(2,'Noite','夜勤');
            UPDATE Shifts SET NamePt='Noite' WHERE Id=2;
            INSERT OR IGNORE INTO Groups(Id,NamePt,NameJp) VALUES(1,'Grupo','組');
            INSERT INTO Operators(CodigoFJ,NameRomanji,NameNihongo,ShiftId,GroupId,SectorId,StartDate)
              VALUES('D','D','D',2,1,@sector,'2020-01-01');
            INSERT INTO HaidaiAssignments(ScheduleDate,ShiftId,SectorId,OperatorCodigoFJ,AssignmentCode,AvailabilityStatus)
              VALUES('2025-11-03',2,@sector,'D','GL','Escalado'),
                    ('2025-11-04',2,@sector,'D','KL','Escalado'),
                    ('2025-11-05',2,@sector,'D','CM','Escalado'),
                    ('2025-11-06',2,@sector,'D','','Escalado'),
                    ('2025-11-07',2,@sector,'D','GL','Falta');
            """, new { sector });
        var report = new OperatorManagerReportService(db.Factory, [sector])
            .GetPresenceReport(new("2025-11-03", "2025-11-07", 2, sector, 0, "", ""));
        var row = Assert.Single(report.Rows);
        Assert.Equal((4, 3, 1, 75d), (row.ScheduledDaysWithoutSunday, row.PresentDays,
            row.AbsencesWithoutSunday, row.PresencePercentWithSunday));
    }

    [Fact]
    public void SundayAbsencesAndWorkedHoursUseOperationalDates()
    {
        using var db = new DatabaseTestContext();
        using var conn = db.Factory.CreateOpenConnection();
        var sector = conn.QuerySingle<int>("SELECT Id FROM Sectors WHERE Code='APL'");
        conn.Execute("""
            INSERT OR IGNORE INTO Shifts(Id,NamePt,NameJp) VALUES(2,'Noite','夜勤');
            UPDATE Shifts SET NamePt='Noite' WHERE Id=2;
            INSERT OR IGNORE INTO Groups(Id,NamePt,NameJp) VALUES(1,'Grupo','組');
            INSERT INTO Operators(CodigoFJ,NameRomanji,NameNihongo,ShiftId,GroupId,SectorId,StartDate)
              VALUES('F','Souza','F',2,1,@sector,'2020-01-01'),('S','Sakamoto','S',2,1,@sector,'2020-01-01');
            INSERT INTO Locals(NamePt,NameJp,ShortCode,SectorId) VALUES('Posto','P','P',@sector);
            INSERT INTO HaidaiAssignments(ScheduleDate,ShiftId,SectorId,OperatorCodigoFJ,AssignmentCode,AvailabilityStatus,IsHolidayWork)
              VALUES('2026-11-01',2,@sector,'F','P','Escalado',0),('2026-11-08',2,@sector,'F','欠','Falta',0),
                    ('2026-11-15',2,@sector,'F','休','Folga',0),('2026-11-16',2,@sector,'F','P','Atraso',0),
                    ('2026-11-17',2,@sector,'F','P','Saiu cedo',0),('2026-11-01',2,@sector,'S','P','Escalado',0);
            INSERT INTO AcompYukyu(OperatorCodigoFJ,RequestDate,TodokeMotivoId) VALUES('F','2026-11-01',2);
            """, new { sector });
        var service = new OperatorManagerReportService(db.Factory, [sector]);
        OperatorPresenceReportPayload Report() => service.GetPresenceReport(new("2026-11-01", "2026-11-30", 2, sector, 0, "", ""));
        var report = Report();
        var f = report.Rows.Single(r => r.CodigoFJ == "F");
        Assert.Equal((2, 0, 1, 1, 1), (f.AbsencesWithSunday, f.AbsencesWithoutSunday, f.PendingTodokeCount, f.LateDays, f.EarlyLeaveDays));
        Assert.Equal((4, 2, 0d), (f.ScheduledDaysWithSunday, f.ScheduledDaysWithoutSunday, f.PresencePercentWithSunday));
        Assert.Equal(2, report.Summary.AbsencesWithSunday);
        var detail = service.GetReport("F", Math.Max(30, (DateTime.Today - new DateTime(2026, 11, 1)).Days + 1));
        Assert.Equal(f.AbsencesWithSunday, detail.Presence.AbsencesWithSunday);
        Assert.Equal(f.AbsencesWithoutSunday, detail.Presence.AbsencesWithoutSunday);
        Assert.Equal(0, report.Rows.Single(r => r.CodigoFJ == "S").DomingoShukkinTotalHours);
        conn.Execute("""
            INSERT INTO OperatorPresence(CodigoFJ,SectorId,LocalId,ShiftId,Date)
              SELECT 'S',@sector,Id,2,'2026-11-01 06:30:00' FROM Locals WHERE ShortCode='P' AND SectorId=@sector;
            """, new { sector });
        Assert.Equal(0, Report().Rows.Single(r => r.CodigoFJ == "S").WorkedSundays);
        conn.Execute("""
            INSERT INTO OperatorPresence(CodigoFJ,SectorId,LocalId,ShiftId,Date)
              SELECT 'S',@sector,Id,2,'2026-11-02 06:30:00' FROM Locals WHERE ShortCode='P' AND SectorId=@sector;
            """, new { sector });
        var sunday = Report().Rows.Single(r => r.CodigoFJ == "S");
        Assert.Equal((1, 0, 11d), (sunday.WorkedSundays, sunday.HolidayWorkDays, sunday.DomingoShukkinTotalHours));
        conn.Execute("UPDATE HaidaiAssignments SET IsHolidayWork=1 WHERE OperatorCodigoFJ='S'");
        var shukkin = Report().Rows.Single(r => r.CodigoFJ == "S");
        Assert.Equal((1, 11d, 11d), (shukkin.HolidayWorkDays, shukkin.HolidayWorkHours, shukkin.DomingoShukkinTotalHours));
        conn.Execute("""
            INSERT INTO HaidaiMovements(ScheduleDate,ShiftId,SectorId,OperatorCodigoFJ,MovementType,EventTime,CreatedByCodigoFJ)
            VALUES ('2026-11-16',2,@sector,'F','late','21:30','S'),
                   ('2026-11-17',2,@sector,'F','early_leave','06:35','S');
            """, new { sector });
        var timed = Report().Rows.Single(r => r.CodigoFJ == "F");
        Assert.Equal(180, timed.PartialMinutes);
        Assert.Equal(0, timed.PresentDays);
        Assert.Equal(AttendanceMinutes.Percent(timed.ExpectedMinutes/2 - 180, timed.ExpectedMinutes), timed.PresencePercentWithSunday);
        conn.Execute("DELETE FROM HaidaiAssignments WHERE OperatorCodigoFJ='F'");
        var pendingOnly = Report().Rows.Single(row => row.CodigoFJ == "F");
        Assert.Equal((1, 1, 0, 1, 0d), (pendingOnly.PendingTodokeCount, pendingOnly.AbsencesWithSunday,
            pendingOnly.AbsencesWithoutSunday, pendingOnly.ScheduledDaysWithSunday, pendingOnly.PresencePercentWithSunday));
    }
}
