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

    private static ProductionFileImporter Importer(DatabaseTestContext db) =>
        new(db.Factory, new ProductionMachineRepository(db.Factory), new ProductionEventRepository(db.Factory));

    private static ProductionFileImporter.ProductionImportSettings Settings(string dir) =>
        new(dir, "current-dad.log", Path.Combine(dir, "line-{yyyyMMdd}.log"), "", "", "", "", 1);

    private static string Row(string line, DateTime date, string time) =>
        $"E|||{line}|E49|00|0|{date:yyyy/MM/dd}|{time}|Running|recipe|0|lot";
}
