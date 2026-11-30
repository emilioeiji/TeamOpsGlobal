using Dapper;
using TeamOps.Data.Repositories;
using TeamOps.Services;
using TeamOps.UI.Forms.Models;
using Xunit;

namespace TeamOps.Tests;

public sealed class ProductionEventFileTests
{
    [Fact]
    public void RenamedAndDatedFilesAreReadOnceAndChangedContentIsImported()
    {
        using var db = new DatabaseTestContext();
        var dir = Path.GetDirectoryName(db.DatabasePath)!;
        var settings = Settings(dir);
        var importer = Importer(db);
        var date = DateTime.Today;
        var dad = Path.Combine(dir, settings.DadEventPath);
        var gBareru = Path.Combine(dir, $"line-{date:yyyyMMdd}.log");
        File.WriteAllText(dad, Row("211D", date, "08:30:00"));
        File.WriteAllText(gBareru, Row("2400", date, "08:35:00"));

        var first = importer.ImportLatest(settings, null);
        Assert.Equal(2, first.Imported);
        Assert.Equal(1, first.DadLinesRead);
        var repeated = Importer(db).ImportLatest(settings, null);
        Assert.Equal(2, repeated.UnchangedEventFiles);
        Assert.Equal(0, repeated.LinesRead);
        File.AppendAllText(dad, Environment.NewLine + Row("211D", date, "08:40:00"));
        Assert.Equal(1, importer.ImportLatest(settings, null).Imported);

        using var conn = db.Factory.CreateOpenConnection();
        conn.Execute("DELETE FROM MachineEvents WHERE LineCode='211D';");
        Assert.Equal(2, importer.ImportLatest(settings, null).Imported);
    }

    [Fact]
    public void ReimportValidatesSectorDateAndMachineCoverageBeforeReplacingEvents()
    {
        using var db = new DatabaseTestContext();
        var dir = Path.GetDirectoryName(db.DatabasePath)!;
        var settings = Settings(dir);
        var importer = Importer(db);
        var date = DateTime.Today;
        var path = Path.Combine(dir, settings.DadEventPath);
        var rows = new[] { Row("211D", date, "08:30:00"), Row("211D", date, "08:45:00") };
        File.WriteAllLines(path, rows);
        File.WriteAllText(Path.Combine(dir, $"line-{date:yyyyMMdd}.log"), Row("2400", date, "08:30:00"));
        importer.ImportLatest(settings, null);
        var options = new ProductionFileImporter.ProductionImportOptions
        {
            CleanExistingEvents = true,
            CleanupFilter = new ProductionDashboardFilter
            {
                Date = date,
                SectorId = new SectorCapabilityService(db.Factory).ResolveRequired(SectorFeatureCodes.ProductionDadImport)
            }
        };

        File.Delete(path);
        Assert.Throws<InvalidOperationException>(() => importer.ImportLatest(settings, options));
        foreach (var invalid in new[] { rows[0], Row("2400", date, "08:30:00"), Row("211D", date.AddDays(-1), "08:30:00") })
        {
            File.WriteAllText(path, invalid);
            Assert.Throws<InvalidOperationException>(() => importer.ImportLatest(settings, options));
        }
        using var conn = db.Factory.CreateOpenConnection();
        Assert.Equal(2, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM MachineEvents WHERE LineCode='211D';"));
        File.WriteAllLines(path, rows);
        Assert.Equal(2, importer.ImportLatest(settings, options).CleanupEventsDeleted);
    }

    [Fact]
    public void MixedFileCanBeImportedAndReplayedIndependentlyBySector()
    {
        using var db = new DatabaseTestContext();
        var directory = Path.GetDirectoryName(db.DatabasePath)!;
        var settings = Settings(directory) with { DadEventPath = "mixed.log", GBareruEventPath = "mixed.log" };
        var today = DateTime.Today;
        File.WriteAllLines(Path.Combine(directory, "mixed.log"), [Row("211D", today, "09:00:00"), Row("2400", today, "09:00:00")]);
        var importer = Importer(db);
        var sectors = ProductionSectorIds.Load(db.Factory);
        var g = new ProductionFileImporter.ProductionImportOptions { SectorId = sectors.GBareru };
        using var conn = db.Factory.CreateOpenConnection();
        Assert.Equal(1, importer.ImportLatest(settings, g).Imported);
        Assert.Equal(sectors.GBareru, conn.QuerySingle<int>("SELECT SectorId FROM MachineEvents"));
        Assert.Equal(0, importer.ImportLatest(settings, g).Imported);
        Assert.Equal(1, importer.ImportLatest(settings, new() { SectorId = sectors.Dad }).Imported);
        var dadId = conn.QuerySingle<int>("SELECT Id FROM MachineEvents WHERE SectorId=@Dad", sectors);
        Assert.Equal(1, importer.ImportLatest(settings, new()
        {
            SectorId = sectors.GBareru,
            CleanExistingEvents = true,
            CleanupFilter = new() { SectorId = sectors.GBareru, Date = today }
        }).Imported);
        Assert.Equal(dadId, conn.QuerySingle<int>("SELECT Id FROM MachineEvents WHERE SectorId=@Dad", sectors));
        Assert.Equal(2, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM MachineEvents"));
    }

    [Fact]
    public void NightReplayRollsBackDeletionAndReplacesOnlyTheSelectedStationAndMachine()
    {
        using var db = new DatabaseTestContext();
        using var conn = db.Factory.CreateOpenConnection();
        var today = DateTime.Today;
        var dir = Path.GetDirectoryName(db.DatabasePath)!;
        var settings = Settings(dir) with { DadEventPath = "mixed.log", GBareruEventPath = "mixed.log" };
        var lines = new[] { Row("2400",today,"19:00:00"), Row("2400",today,"21:00:00"),
            Row("2400",today.AddDays(1),"06:00:00"), Row("2400",today.AddDays(1),"09:00:00"),
            Row("211D",today,"22:00:00"),Row("2400",today,"22:00:00").Replace("|E49|","|E50|") };
        File.WriteAllLines(Path.Combine(dir, "mixed.log"), lines);
        var importer = Importer(db);
        importer.ImportLatest(settings, null);
        var sectorId = ProductionSectorIds.Load(db.Factory).GBareru;
        var machineId = conn.QuerySingle<int>("SELECT Id FROM Machines WHERE LineCode='2400' AND MachineCode='E49'");
        conn.Execute("""
            INSERT OR IGNORE INTO Shifts(Id,NamePt,NameJp) VALUES(2,'Noite','夜勤');
            UPDATE Shifts SET NamePt='Noite' WHERE Id=2;
            INSERT INTO Locals(SectorId,NamePt,ShortCode,NameJp) VALUES(@sectorId,'Teste','QA','QA');
            """, new { sectorId });
        var localId = conn.QuerySingle<int>("SELECT Id FROM Locals WHERE SectorId=@sectorId AND ShortCode='QA'", new { sectorId });
        conn.Execute("UPDATE Machines SET LocalId=@localId WHERE Id=@machineId; UPDATE MachineEvents SET LocalId=@localId WHERE MachineId=@machineId", new { localId, machineId });
        var options = new ProductionFileImporter.ProductionImportOptions
        {
            CleanExistingEvents = true,
            SectorId = sectorId,
            CleanupFilter = new() { Date = today, SectorId = sectorId, ShiftId = 2, LocalId = localId, MachineId = machineId }
        };
        int[] Ids() => conn.Query<int>("SELECT Id FROM MachineEvents ORDER BY Id").ToArray();
        var original = Ids();
        conn.Execute("CREATE TRIGGER FailReplay BEFORE INSERT ON MachineEvents BEGIN SELECT RAISE(ABORT,'simulated failure'); END;");
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => importer.ImportLatest(settings, options));
        Assert.Equal(original, Ids());
        conn.Execute("DROP TRIGGER FailReplay");
        var replay = importer.ImportLatest(settings, options);
        Assert.Equal(2, replay.CleanupEventsDeleted);
        Assert.Equal(2, replay.Imported);
        Assert.Equal(4, Ids().Intersect(original).Count());
        Assert.Equal(6, Ids().Length);
    }

    private static ProductionFileImporter Importer(DatabaseTestContext db) =>
        new(db.Factory, new ProductionMachineRepository(db.Factory), new ProductionEventRepository(db.Factory));

    private static ProductionFileImporter.ProductionImportSettings Settings(string dir) =>
        new(dir, "current-dad.log", Path.Combine(dir, "line-{yyyyMMdd}.log"), "", "", "", "", 1);

    private static string Row(string line, DateTime date, string time) =>
        $"E|||{line}|E49|00|0|{date:yyyy/MM/dd}|{time}|Running|recipe|0|lot";
}
