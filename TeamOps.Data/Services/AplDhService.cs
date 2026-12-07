using Dapper;
using System.Configuration;
using System.Security.Cryptography;
using TeamOps.Core.Security;
using TeamOps.Data.Db;
using TeamOps.Data.Security;
using TeamOps.UI.Services;

namespace TeamOps.Data.Services;

public sealed record DhOptions(string Directory, string FileName, string SectorCode, string Event,
    int OperatorIndex, TimeOnly DayStart, TimeOnly NightStart)
{
    public static string EffectiveSectorCode =>
        ConfigurationManager.AppSettings["AplDhSectorCode"]?.Trim() is { Length: > 0 } code ? code : "APL";

    public static DhOptions Load()
    {
        string Get(string key, string fallback = "") => ConfigurationManager.AppSettings["AplDh" + key]?.Trim() ?? fallback;
        return new(Get("Directory"), Get("FileName", "dh.dat"), EffectiveSectorCode, Get("BatuakeEvent"),
            int.TryParse(Get("BatuakeOperatorIndex"), out var index) ? index : -1,
            TimeOnly.ParseExact(Get("DayStart", "08:35"), "HH:mm"), TimeOnly.ParseExact(Get("NightStart", "20:35"), "HH:mm"));
    }

    public int? EventColumn => Event switch
    {
        "" => null, "Rack" => 16, "OvenIn" => 20, "OvenOut" => 23,
        _ => throw new ConfigurationErrorsException("AplDhBatuakeEvent")
    };

    public (DateOnly Day, string Shift) Operational(DateTime stamp)
    {
        var time = TimeOnly.FromDateTime(stamp);
        var date = DateOnly.FromDateTime(stamp);
        if (DayStart >= NightStart) throw new ConfigurationErrorsException("AplDhDayStart / AplDhNightStart");
        return (time < DayStart ? date.AddDays(-1) : date, time >= NightStart || time < DayStart ? "Yakin" : "Hirukin");
    }
}

public sealed class AplDhService(SqliteConnectionFactory factory, int userId, int? selectedSector)
{
    public int Sector(string action)
    {
        var scope = new AuthorizationService(factory).GetModuleContext(userId, ModuleCodes.Production, selectedSector, action);
        using var conn = factory.CreateOpenConnection();
        var code = DhOptions.EffectiveSectorCode;
        return conn.QuerySingleOrDefault<int>("SELECT Id FROM Sectors WHERE Code=@code COLLATE NOCASE AND IsActive=1 AND Id IN @ids",
            new { code, ids = scope.AuthorizedSectorIds });
    }

    public object Run(string action, DateOnly from, DateOnly to, string shift)
    {
        var sector = Sector(PermissionActions.View);
        if (sector == 0) throw new UnauthorizedAccessException();
        var options = DhOptions.Load();
        if (action is "import" or "reimport")
        {
            new AuthorizationService(factory).DemandProductionImport(userId, sector, selectedSector);
            if (string.IsNullOrWhiteSpace(options.Directory) || Path.GetFileName(options.FileName) != options.FileName)
                throw new ConfigurationErrorsException("AplDhDirectory / AplDhFileName");
            Import(factory, sector, Path.GetFullPath(Path.Combine(options.Directory, options.FileName), AppContext.BaseDirectory), action == "reimport");
        }
        using var conn = factory.CreateOpenConnection();
        var lots = conn.Query<string>("SELECT RawLine FROM AplDhLots WHERE SectorId=@sector ORDER BY Batch, Lot, Pass", new { sector })
            .Select(DhLot.Parse).ToArray();
        var operators = conn.Query<(string Fj, string Pt, string Jp)>("""
            SELECT o.CodigoFJ, COALESCE(o.NameRomanji,''), COALESCE(o.NameNihongo,'')
            FROM Operators o WHERE o.Status=1 AND (o.SectorId=@sector OR EXISTS
            (SELECT 1 FROM OperatorSectorAssignments a WHERE a.OperatorCodigoFJ=o.CodigoFJ AND a.SectorId=@sector))
            """, new { sector }).ToArray();
        var byCode = operators.ToLookup(o => DhLot.Key(o.Fj));
        var byName = operators.SelectMany(o => new[] { (Key: DhLot.Key(o.Pt), Person:o), (Key: DhLot.Key(o.Jp), Person:o) })
            .Where(x => x.Key.Length > 0).ToLookup(x => x.Key, x => x.Person);
        var placements = conn.Query<(string Fj, string Day, string Shift, string Station, string Movement, string EventTime)>("""
            SELECT a.OperatorCodigoFJ, date(a.ScheduleDate), COALESCE(NULLIF(s.NamePt,''),s.NameJp,''),
                COALESCE(l.ShortCode,'') || ' ' || COALESCE(l.NamePt,''),
                COALESCE(m.MovementType,''), COALESCE(m.EventTime,'')
            FROM HaidaiAssignments a JOIN Shifts s ON s.Id=a.ShiftId
            LEFT JOIN Locals l ON l.Id=a.LocalId
            LEFT JOIN HaidaiMovements m ON m.OperatorCodigoFJ=a.OperatorCodigoFJ AND m.ScheduleDate=a.ScheduleDate
                AND m.ShiftId=a.ShiftId AND m.SectorId=a.SectorId
            WHERE a.SectorId=@sector AND a.ScheduleDate BETWEEN @start AND @end AND a.LocalId IS NOT NULL
            """, new { sector, start=from.ToString("yyyy-MM-dd"), end=to.ToString("yyyy-MM-dd") })
            .ToLookup(p => (p.Fj,p.Day));
        var stages = Events(lots, options).Where(e => e.Day >= from && e.Day <= to && (shift == "all" || shift == e.Shift))
            .Select(e => {
                var key = DhLot.Key(e.Operator);
                var matches = (byCode.Contains(key) ? byCode[key] : byName[key]).Distinct().Take(2).ToArray();
                var fj = matches.Length == 1 ? matches[0].Fj : null;
                var moment = e.End ?? e.Start!.Value;
                var assigned = fj == null ? [] : placements[(fj,e.Day.ToString("yyyy-MM-dd"))]
                    .Where(p => TeamOps.Core.Common.OvertimeRuleCalculator.TryResolveShiftWindow(p.Shift,
                        e.Day.ToDateTime(TimeOnly.MinValue), out var window) && window.ShiftKind.ToString() == e.Shift)
                    .ToArray();
                var conflict = assigned.Any(p => {
                    if (!TimeOnly.TryParse(p.EventTime, out var time)) return false;
                    var actual = e.Day.ToDateTime(time);
                    if (e.Shift == "Yakin" && time < options.DayStart) actual = actual.AddDays(1);
                    return (p.Movement == "late" && moment < actual) || (p.Movement == "early_leave" && moment >= actual);
                });
                return new { e.Batch, e.Stage, e.Operator, e.Start, e.End, e.Shift, e.Day,
                    fj, e.Equipment, conflict, station = string.Join(", ", assigned.Select(p => p.Station).Distinct()) };
            }).ToArray();
        var included = stages.Select(e => e.Batch).ToHashSet();
        var assets = Path.Combine(AppContext.BaseDirectory, "ui", "presence", "assets");
        var photos = stages.Select(e => e.fj).OfType<string>().Distinct()
            .ToDictionary(fj => fj, fj => HaidaiHtmlRenderer.PhotoDataUri(assets, fj));
        return new { stages, photos, batuake = options.EventColumn.HasValue,
            lots = lots.Where(l => included.Contains(l.Batch)).Select(l => new { l.Batch, l.Lot, l.Pads, l.Fields }),
            imported = conn.ExecuteScalar<string>("SELECT ImportedUtc FROM AplDhImports WHERE SectorId=@sector", new { sector }) };
    }

    public sealed record StageEvent(string Batch, string Stage, string Operator, string Equipment,
        DateTime? Start, DateTime? End, DateOnly Day, string Shift);

    public static IEnumerable<StageEvent> Events(IEnumerable<DhLot> lots, DhOptions options)
    {
        var stages = new List<(string Name, int End, int Op, int? Start)> { ("SHINSEKI",11,13,9) };
        if (options.EventColumn is int column)
        {
            if (options.OperatorIndex is not (18 or 22 or 25 or 28)) throw new ConfigurationErrorsException("AplDhBatuakeOperatorIndex");
            stages.Add(("BATUAKE",column,options.OperatorIndex,column == 16 ? 14 : column == 23 ? 20 : null));
        }
        foreach (var batch in lots.GroupBy(l => l.Batch))
        foreach (var stage in stages)
        {
            var start = stage.Start.HasValue ? batch.Min(l => l.Stamp(stage.Start.Value)) : null;
            var end = batch.All(l => l.Stamp(stage.End).HasValue) ? batch.Max(l => l.Stamp(stage.End)) : null;
            if ((end ?? start) is not DateTime stamp) continue;
            var operational = options.Operational(stamp);
            var owners = batch.Select(l => l.Fields[stage.Op].Trim())
                .Where(name => name.Length > 0).DistinctBy(DhLot.Key).Order().ToArray();
            var equipment = string.Join(", ", batch.Select(l => l.Fields[stage.End is 20 or 23 ? 19 : 8]).Distinct().Order());
            yield return new(batch.Key, stage.Name, string.Join(" / ", owners), equipment, start, end, operational.Day, operational.Shift);
        }
    }

    public static void Import(SqliteConnectionFactory factory, int sector, string path, bool force)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
        var bytes = new byte[checked((int)file.Length)];
        file.ReadExactly(bytes);
        var digest = Convert.ToHexString(SHA256.HashData(bytes));
        using var conn = factory.CreateOpenConnection();
        var previous = conn.ExecuteScalar<string>("SELECT Digest FROM AplDhImports WHERE SectorId=@sector", new { sector });
        if (!force && digest == previous) return;
        var lots = AplDhParser.Read(bytes);
        using var tx = conn.BeginTransaction();
        var old = conn.Query<string>("SELECT RawLine FROM AplDhLots WHERE SectorId=@sector", new { sector }, tx)
            .Select(DhLot.Parse).ToDictionary(l => (l.Batch,l.Lot,l.Pass));
        var now = DateTime.UtcNow.ToString("O");
        conn.Execute("""
            INSERT INTO AplDhLots(SectorId,Batch,Lot,Pass,RawLine,ImportedUtc)
            VALUES(@sector,@Batch,@Lot,@Pass,@RawLine,@now)
            ON CONFLICT(SectorId,Batch,Lot,Pass) DO UPDATE SET RawLine=excluded.RawLine,ImportedUtc=excluded.ImportedUtc
            WHERE RawLine<>excluded.RawLine
            """, lots.Select(l => old.TryGetValue((l.Batch,l.Lot,l.Pass),out var prior) ? AplDhParser.Merge(prior,l) : l)
                .Select(l => new { sector,l.Batch,l.Lot,l.Pass,l.RawLine,now }),tx);
        conn.Execute("""
            INSERT INTO AplDhImports(SectorId,Digest,ImportedUtc) VALUES(@sector,@digest,@now)
            ON CONFLICT(SectorId) DO UPDATE SET Digest=excluded.Digest,ImportedUtc=excluded.ImportedUtc
            """, new { sector,digest,now },tx);
        tx.Commit();
    }
}
