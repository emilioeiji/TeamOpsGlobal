using System.Reflection;
using Dapper;
using TeamOps.Core.Entities;
using TeamOps.Data.Repositories;
using TeamOps.Services;
using Xunit;

namespace TeamOps.Tests;

public sealed class Ec2AdministratorImporterTests
{
    [Theory]
    [InlineData("N_エリア1", "N_エリア2", "N_エリア3")]
    [InlineData("  n_  エリア1  ", " N_ エリア2 ", " n_エリア3 ")]
    [InlineData("エリア1", " エリア2 ", "エリア3")]
    public void ImportsStoppedMachinesAsSuspendedInSelectedSector(string area1, string area2, string area3)
    {
        using var database = new DatabaseTestContext();
        var filePath = Path.Combine(Path.GetDirectoryName(database.DatabasePath)!, "administrator.csv");
        File.WriteAllLines(filePath, new[]
        {
            "N_エリア1 211D",
            "N09,休止,N_PART09",
            area1,
            "N10,休止,N_PART10",
            "XN_エリア3 211D,ordinary text",
            "N13,休止,N_PART13",
            area2,
            "N11,休止,N_PART11",
            area3,
            "N12,休止,N_PART12"
        });

        var sectors = ProductionSectorIds.Load(database.Factory);
        using var connection = database.Factory.CreateOpenConnection();
        connection.Execute(
            """
            INSERT INTO Locals (Id, NamePt, NameJp, ShortCode, SectorId)
            VALUES (1, 'Area 1', 'エリア1', 'AREA1', @Sector),
                   (3, 'Area 2', 'エリア2', 'AREA2', @Sector),
                   (4, 'Area 3', 'エリア3', 'AREA3', @Sector);
            """, new { Sector = sectors.GBareru });
        var importer = new Ec2AdministratorImporter(database.Factory, new ProductionMachineRepository(database.Factory), sectors);
        var result = new ProductionImportResult();

        // Supply settings directly so the test uses only its temporary CSV and database.
        var settingsType = typeof(Ec2AdministratorImporter).GetNestedType("Ec2ImportSettings", BindingFlags.NonPublic)!;
        var settings = Activator.CreateInstance(settingsType, filePath, 0, new[] { "running" });
        typeof(Ec2AdministratorImporter).GetMethod("ImportFile", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(importer, new[] { settings, result, sectors.GBareru });

        Assert.Equal(4, result.Ec2RowsImported);
        Assert.Equal(4, result.Ec2IgnoredCount);
        var states = connection.Query<(string Code, string Area, int Sector, int Local, string Line, string Status, int Ignored)>(
            """
            SELECT ecs.MachineCode, ecs.AreaLabel, pm.SectorId, pm.LocalId, pm.LineCode, ecs.StatusText, ecs.IsIgnored
            FROM Ec2MachineCurrentState ecs
            JOIN Machines pm ON pm.Id = ecs.MachineId
            ORDER BY ecs.MachineCode;
            """).ToArray();

        Assert.Equal(new[]
        {
            ("N10", "エリア1", sectors.GBareru, 1, "2400", "休止", 1),
            ("N11", "エリア2", sectors.GBareru, 3, "2400", "休止", 1),
            ("N12", "エリア3", sectors.GBareru, 4, "2400", "休止", 1),
            ("N13", "エリア1", sectors.GBareru, 1, "2400", "休止", 1)
        }, states);
    }
}
