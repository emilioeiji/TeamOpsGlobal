using ClosedXML.Excel;
using Dapper;
using TeamOps.Data.Repositories;
using TeamOps.UI.Services;
using Xunit;

namespace TeamOps.Tests;

public sealed class PrClOperatorExportTests
{
    [Theory]
    [InlineData("ModeloPR.xlsx")]
    [InlineData("ModeloCL.xlsx")]
    public void ExportsBothSectorsAndIncludesEachActiveReliefOnce(string template)
    {
        using var db = new DatabaseTestContext();
        using var connection = db.Factory.CreateOpenConnection();
        var first = connection.ExecuteScalar<int>("SELECT Id FROM Sectors WHERE Code='DAD';");
        var second = connection.ExecuteScalar<int>("SELECT Id FROM Sectors WHERE Code='G-BARERU';");
        var other = connection.ExecuteScalar<int>("SELECT Id FROM Sectors WHERE Code='IAS';");
        connection.Execute("""
            INSERT OR IGNORE INTO Shifts (Id, NamePt, NameJp) VALUES (1, 'Dia', '昼'), (2, 'Noite', '夜');
            INSERT OR IGNORE INTO Groups (Id, NamePt, NameJp) VALUES (1, 'Grupo', '組');
            """);
        void Add(string code, string name, int sector, int shift, bool active = true, bool relief = false) =>
            connection.Execute("""
                INSERT INTO Operators (CodigoFJ, NameRomanji, NameNihongo, ShiftId, GroupId, SectorId, StartDate, Status, OperatorType)
                VALUES (@code, @name, @name, @shift, (SELECT MIN(Id) FROM Groups), @sector, '2025-01-01', @active, @type);
                """, new { code, name, sector, shift, active, type = relief ? "Relief" : "Regular" });

        Add("FJ-A", "Aki", first, 1);
        Add("FJ-B", "Ben", second, 2);
        Add("FJ-R", "Ren", other, 1, relief: true);
        Add("FJ-X", "Inactive", first, 1, active: false);
        Add("FJ-Y", "Outside", other, 2);
        connection.Execute("""
            INSERT INTO OperatorSectorAssignments (OperatorCodigoFJ, SectorId)
            VALUES ('FJ-R', @first), ('FJ-R', @second);
            """, new { first, second });

        var operators = new OperatorRepository(db.Factory).GetActiveForDocument([first, second]);
        Assert.Equal(new[] { "FJ-A", "FJ-B", "FJ-R" }, operators.Select(op => op.CodigoFJ));
        using var output = new MemoryStream();
        using (var workbook = new XLWorkbook(Path.Combine(AppContext.BaseDirectory, "Templates", template)))
        {
            PrClOperatorWorksheet.Fill(workbook, operators);
            workbook.SaveAs(output);
        }
        output.Position = 0;
        using var verified = new XLWorkbook(output);
        var worksheet = verified.Worksheet("Operadores");
        Assert.Equal("Aki", worksheet.Cell("B3").GetString());
        Assert.Equal("Ren", worksheet.Cell("B4").GetString());
        Assert.Equal("Ben", worksheet.Cell("C3").GetString());
        Assert.Single(worksheet.CellsUsed(), cell => cell.GetString() == "Ren");
        Assert.DoesNotContain(worksheet.CellsUsed(), cell => cell.GetString() is "Inactive" or "Outside");
    }
}
