using Dapper;
using TeamOps.Data.Repositories;
using TeamOps.UI.Services;
using Xunit;

namespace TeamOps.Tests;

public sealed class HaidaiDynamicDisplayTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(12)]
    public void Board_ContainsEveryActiveArea_InConfiguredOrder(int areaCount)
    {
        using var context = new DatabaseTestContext();
        var sectorId = AddSector(context, $"DISPLAY-{areaCount}");
        using (var conn = context.Factory.CreateOpenConnection())
        {
            for (var index = 0; index < areaCount; index++)
            {
                var sortOrder = areaCount - index;
                conn.Execute(@"
                    INSERT INTO HaidaiAreas (SectorId, Code, NamePt, NameJp, SortOrder, IsActive)
                    VALUES (@sectorId, @code, @name, @name, @sortOrder, 1);",
                    new { sectorId, code = $"A{index + 1}", name = $"Area {index + 1}", sortOrder });
            }
        }

        var board = new HaidaiModuleService(context.Factory)
            .GetBoard(new DateTime(2026, 2, 1), 1, sectorId, new[] { sectorId });

        Assert.Equal(areaCount, board.Areas.Count);
        Assert.Equal(board.Areas.OrderBy(area => area.SortOrder).Select(area => area.Id), board.Areas.Select(area => area.Id));
    }

    [Fact]
    public void Board_GroupsActiveLocations_AndDropsDisabledAreaAndLocation()
    {
        using var context = new DatabaseTestContext();
        var sectorId = AddSector(context, "DISPLAY-GROUP");
        using (var conn = context.Factory.CreateOpenConnection())
        {
            var visibleArea = conn.ExecuteScalar<int>(@"
                INSERT INTO HaidaiAreas (SectorId, Code, NamePt, NameJp, SortOrder, IsActive)
                VALUES (@sectorId, 'VISIBLE', 'Area visivel', 'Visible', 2, 1);
                SELECT last_insert_rowid();", new { sectorId });
            var disabledArea = conn.ExecuteScalar<int>(@"
                INSERT INTO HaidaiAreas (SectorId, Code, NamePt, NameJp, SortOrder, IsActive)
                VALUES (@sectorId, 'OFF', 'Area desativada', 'Off', 1, 0);
                SELECT last_insert_rowid();", new { sectorId });
            conn.Execute(@"
                INSERT INTO Locals (NamePt, NameJp, ShortCode, SectorId, HaidaiAreaId, SortOrder, IsActive)
                VALUES
                    ('Local 2', 'L2', 'L2', @sectorId, @visibleArea, 2, 1),
                    ('Local 1', 'L1', 'L1', @sectorId, @visibleArea, 1, 1),
                    ('Local inativo', 'Off', 'OFF', @sectorId, @visibleArea, 0, 0),
                    ('Local area off', 'Off', 'AOFF', @sectorId, @disabledArea, 0, 1);",
                new { sectorId, visibleArea, disabledArea });
        }

        var board = new HaidaiModuleService(context.Factory)
            .GetBoard(new DateTime(2026, 2, 1), 1, sectorId, new[] { sectorId });

        var area = Assert.Single(board.Areas);
        Assert.Equal("VISIBLE", area.Code);
        Assert.Equal(new[] { "L1", "L2" }, area.Locations.Select(location => location.ShortCode));
    }

    [Theory]
    [InlineData(2025, 2, 28)]
    [InlineData(2024, 2, 29)]
    [InlineData(2026, 4, 30)]
    [InlineData(2026, 7, 31)]
    public void MonthlyPlan_UsesActualNumberOfDays(int year, int month, int expectedDays)
    {
        using var context = new DatabaseTestContext();
        var sectorId = AddSector(context, $"MONTH-{year}-{month}");

        var plan = new HaidaiModuleService(context.Factory)
            .GetMonthlyPlan(year, month, 1, sectorId, new[] { sectorId });

        Assert.Equal(expectedDays, plan.Days.Count);
        Assert.Equal(expectedDays, plan.Days[^1]);
    }

    [Fact]
    public void DisplaySettings_ArePersistentAndValidated()
    {
        using var context = new DatabaseTestContext();
        var sectorId = AddSector(context, "DISPLAY-SETTINGS");
        var service = new HaidaiModuleService(context.Factory);

        service.SaveDisplaySettings(new HaidaiDisplaySettings(sectorId, 1920, 1080, 25));
        var saved = service.GetDisplaySettings(sectorId);

        Assert.Equal(1920, saved.ReferenceWidth);
        Assert.Equal(1080, saved.ReferenceHeight);
        Assert.Equal(25, saved.RotationSeconds);
        Assert.Throws<InvalidOperationException>(() =>
            service.SaveDisplaySettings(new HaidaiDisplaySettings(sectorId, 800, 600, 2)));
    }

    [Theory]
    [InlineData(3840, 2160)]
    [InlineData(1920, 1080)]
    public void Renderer_IsOfflineResponsiveAndContainsEveryArea(int width, int height)
    {
        var longName = "Área com nome muito longo & caracteres <dinâmicos> para validar escape e legibilidade";
        var areas = Enumerable.Range(1, 10)
            .Select(index => new HaidaiDisplayArea(
                index,
                $"A{index:00}",
                index == 1 ? longName : $"Area {index}",
                string.Empty,
                index,
                new[]
                {
                    new HaidaiDisplayLocation(index, $"Local {index}", $"L{index}", 0, Array.Empty<HaidaiBoardRow>())
                }))
            .ToList();
        var board = EmptyBoard(areas);

        var html = HaidaiHtmlRenderer.Render(
            "Setor de teste",
            "Turno 1",
            board,
            new HaidaiDisplaySettings(1, width, height, 7),
            Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));

        Assert.StartsWith("<!doctype html>", html.TrimStart(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cdn", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("setInterval", html);
        Assert.DoesNotContain("pageControl", html);
        Assert.DoesNotContain("area-page", html);
        Assert.Contains("function fit()", html);
        Assert.Equal(areas.Count, html.Split("class=\"area-card\"").Length - 1);
        Assert.Contains("<title>Haidai | Setor de teste — Turno 1 | 07/11/2026</title>", html);
        Assert.Contains("Área com nome muito longo &amp; caracteres &lt;dinâmicos&gt;", html);
        foreach (var area in areas) Assert.Contains(area.Code, html);
    }

    [Fact]
    public void ExportKeepsPublishedBoardsAndTheirDatesAcrossPartialExports()
    {
        using var context = new DatabaseTestContext();
        var organizations = new OrganizationRepository(context.Factory);
        var first = organizations.AddSector("HD-1", "G-Bareru & 東", "東部", organizations.GetByCode("5552")!.Id).Id;
        var second = AddSector(context, "Haidai-Teste");
        using (var connection = context.Factory.CreateOpenConnection())
            connection.Execute("""
                INSERT OR IGNORE INTO Shifts (Id, NamePt, NameJp) VALUES (1, 'Dia', '昼勤'), (2, 'Noite', '夜勤');
                UPDATE Shifts SET NamePt='Dia', NameJp='昼勤' WHERE Id=1;
                UPDATE Shifts SET NamePt='Noite', NameJp='夜勤' WHERE Id=2;
                INSERT OR IGNORE INTO Groups (Id, NamePt, NameJp) VALUES (1, 'Grupo', '組');
                INSERT INTO Locals (NamePt, NameJp, ShortCode, SectorId) VALUES ('Posto', '作業場所', 'P1', @first);
                INSERT INTO Operators (CodigoFJ, NameRomanji, NameNihongo, ShiftId, GroupId, SectorId, StartDate)
                VALUES ('FJ-H1', 'Operador', '作業者', 2, 1, @first, '2025-01-01');
                INSERT INTO HaidaiAssignments (ScheduleDate, ShiftId, SectorId, OperatorCodigoFJ, LocalId, AssignmentCode)
                VALUES ('2026-11-29', 2, @first, 'FJ-H1',
                    (SELECT Id FROM Locals WHERE SectorId=@first AND ShortCode='P1'), 'P1');
                """, new { first });

        var directory = Path.Combine(Path.GetDirectoryName(context.DatabasePath)!, "export");
        var service = new HaidaiModuleService(context.Factory);
        var firstDate = new DateTime(2026, 11, 29);
        var nextDate = new DateTime(2026, 11, 30);
        Assert.Throws<UnauthorizedAccessException>(() => service.ExportToDirectory(directory, nextDate, second, [first]));
        service.ExportToDirectory(directory, firstDate, first, [first], shiftId: 2);

        var main = Path.Combine(directory, "main.html");
        var firstNight = Path.Combine(directory, "g-bareru-東-noite.html");
        var firstDay = Path.Combine(directory, "g-bareru-東-dia.html");
        Assert.Contains("<title>Haidai | G-Bareru &amp; 東 — Noite | 29/11/2026</title>", File.ReadAllText(firstNight));
        Assert.Contains("aria-disabled=\"true\"", File.ReadAllText(firstNight));
        Assert.DoesNotContain("g-bareru-%E6%9D%B1-dia.html", File.ReadAllText(main));
        Assert.Contains("<b>1</b> operador escalado", File.ReadAllText(main));
        Assert.Contains("Sem quadro publicado", File.ReadAllText(main));
        service.ExportToDirectory(directory, nextDate, first, [first], shiftId: 1);
        Assert.Contains("href=\"g-bareru-%E6%9D%B1-noite.html\">Noite</a>", File.ReadAllText(firstDay));
        Assert.Contains("g-bareru-%E6%9D%B1-dia.html", File.ReadAllText(Path.Combine(directory, "haidai-navigation.js")));

        // Adopt a previously published HTML whose title used the old interpolation marker.
        File.WriteAllText(Path.Combine(directory, "haidai-teste-dia.html"),
            """<title>{{E(title)}}</title><span>Data</span><strong>2026-11-28</strong>""");
        var result = service.ExportToDirectory(directory, firstDate, first, [first], shiftId: 2);
        Assert.Equal(new[] { firstNight, main }, result.Files);
        var index = File.ReadAllText(main);
        Assert.Contains("<title>Haidai | Escolher setor e turno</title>", index);
        Assert.Contains("href=\"g-bareru-%E6%9D%B1-noite.html\"", index);
        Assert.Contains("href=\"g-bareru-%E6%9D%B1-dia.html\"", index);
        Assert.Contains("href=\"haidai-teste-dia.html\"", index);
        Assert.DoesNotContain("haidai-teste-noite.html", index);
        Assert.Contains("28/11/2026", index);
        Assert.Contains("29/11/2026", index);
        Assert.Contains("30/11/2026", index);
        Assert.Contains("<b>1</b> operador escalado", index);
        Assert.Contains("<b>0</b> operadores escalados", index);
        Assert.Contains("Resumo indisponível", index);
        Assert.Contains("href=\"main.html\">Todos os Haidai</a>", File.ReadAllText(firstNight));

        service.ExportToDirectory(directory, nextDate, second, [second], shiftId: 1, locale: "ja-JP");
        Assert.Contains("<title>Haidai | Haidai-Teste — 昼勤 | 2026/11/30</title>",
            File.ReadAllText(Path.Combine(directory, "haidai-teste-dia.html")));
        Assert.Contains("セクターとシフトを選択", File.ReadAllText(main));
        Assert.Contains("g-bareru-%E6%9D%B1-noite.html", File.ReadAllText(main));
        Assert.Contains("<b>1</b>", File.ReadAllText(main));
    }

    private static int AddSector(DatabaseTestContext context, string code)
    {
        var organizations = new OrganizationRepository(context.Factory);
        var unit = organizations.GetByCode("5552")!;
        return organizations.AddSector(code, code, code, unit.Id).Id;
    }

    private static HaidaiBoardPayload EmptyBoard(IReadOnlyList<HaidaiDisplayArea> areas) => new(
        "2026-11-07",
        1,
        1,
        new HaidaiSummary(0, 0, 0, 0, 0, 0, 0, 0),
        Array.Empty<HaidaiGroupBlock>(),
        Array.Empty<HaidaiAreaTotal>(),
        areas);
}
