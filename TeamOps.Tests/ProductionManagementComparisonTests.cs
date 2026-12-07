using Dapper;
using TeamOps.Services;
using TeamOps.UI.Services;
using Xunit;

namespace TeamOps.Tests;

public class ProductionManagementComparisonTests
{
    [Theory]
    [InlineData("DAD")]
    [InlineData("G-BARERU")]
    public void MachineTotalsMatchOperationalMonitor(string code)
    {
        using var db = new DatabaseTestContext();
        using var conn = db.Factory.CreateOpenConnection();
        var sector = conn.ExecuteScalar<int>("SELECT Id FROM Sectors WHERE Code=@code", new { code });
        conn.Execute("""
            INSERT OR IGNORE INTO Shifts(Id,NamePt,NameJp) VALUES(1,'Dia','昼勤');
            INSERT INTO Locals(NamePt,NameJp,ShortCode,SectorId) VALUES('Posto','P','P',@sector);
            INSERT INTO Machines(NamePt,NameJp,MachineCode,MachineKey,LocalId,SectorId)
                VALUES('Teste','試験','M','M',last_insert_rowid(),@sector);
            INSERT INTO MachineEvents(MachineId,MachineCode,LineCode,LocalId,SectorId,StatusCode,StatusText,InternalState,EventDateTime,SourceFile)
                SELECT Id,'M','L',LocalId,@sector,0,'Run','Run','2026-11-02 08:30:00','demo' FROM Machines WHERE MachineKey='M'
                UNION ALL SELECT Id,'M','L',LocalId,@sector,1,'Stop','Stop','2026-11-02 10:30:00','demo' FROM Machines WHERE MachineKey='M';
            """, new { sector });
        var monitor = new ProductionAnalyticsService(db.Factory).BuildDashboard(new()
            {Date=new DateTime(2026,11,2), ShiftId=1, SectorId=sector});
        var report = new ProductionManagementReportService(db.Factory,[sector]).BuildReport(
            new("2026-11-02","2026-11-02",sector,0,1,0,0,0,"",0,"","",true,false),"test");
        Assert.NotEmpty(monitor.Machines);
        Assert.Equal(monitor.Machines.Sum(m => m.RunningMinutes),report.Summary.ProductionTotal,1);
        Assert.Equal(monitor.Machines.Sum(m => m.ProductionDenominatorMinutes),report.Summary.MetaTotal,1);
        Assert.Equal(report.Summary.ProductionTotal,Assert.Single(report.Sectors).Production);
    }
}
