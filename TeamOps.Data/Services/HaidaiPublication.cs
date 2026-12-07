using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TeamOps.UI.Services;

internal sealed class HaidaiPublicationLabel
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public string NameJp { get; init; } = "";
    public bool IsActive { get; init; } = true;

    public string Localized(bool japanese) => japanese && !string.IsNullOrWhiteSpace(NameJp) ? NameJp : Name;
}

internal sealed record HaidaiPublishedLeader(string Code, string Name, string NameJp, string Role);

internal sealed record HaidaiPublishedBoard(string File, int Sector, int Shift, string Date, int? AssignedCount,
    DateTime LastWriteUtc = default, HaidaiPublishedLeader[]? Leaders = null)
{
    internal static HaidaiPublishedBoard FromBoard(string file, HaidaiBoardPayload board) =>
        new(file, board.SectorId, board.ShiftId, board.DateIso, board.Summary.AssignedCount,
            Leaders: HaidaiHtmlRenderer.Leaders(board).Select(row => new HaidaiPublishedLeader(
                row.CodigoFJ, row.Name, row.NameJp, string.IsNullOrWhiteSpace(row.ProfileCode) ? "GL" : row.ProfileCode)).ToArray());
}

internal static partial class HaidaiPublication
{
    internal const string IndexFile = "main.html";
    internal const string NavigationFile = "haidai-navigation.js";
    private const string CatalogFile = ".haidai-publications.json";

    internal static void WriteIndex(string directory,
        IReadOnlyList<HaidaiPublicationLabel> sectors, IReadOnlyList<HaidaiPublicationLabel> shifts,
        Func<string, string, string> fileName, IReadOnlyList<HaidaiPublishedBoard> exported, bool japanese, string assetRoot)
    {
        var knownFiles = (from sector in sectors from shift in shifts select new
        {
            Key = fileName(sector.Name, shift.Name), Sector = sector.Id, Shift = shift.Id
        }).ToLookup(item => item.Key, StringComparer.OrdinalIgnoreCase);
        var catalogPath = Path.Combine(directory, CatalogFile);
        var catalog = File.Exists(catalogPath)
            ? JsonSerializer.Deserialize<List<HaidaiPublishedBoard>>(File.ReadAllText(catalogPath)) ?? []
            : [];
        var previous = catalog.ToDictionary(board => board.File, StringComparer.OrdinalIgnoreCase);
        var current = exported.ToDictionary(board => board.File, StringComparer.OrdinalIgnoreCase);
        var available = new List<HaidaiPublishedBoard>();
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.html"))
        {
            if (current.TryGetValue(file.Name, out var board))
            {
                available.Add(board with { LastWriteUtc = file.LastWriteTimeUtc });
                continue;
            }
            if (previous.TryGetValue(file.Name, out var cached) && cached.LastWriteUtc == file.LastWriteTimeUtc)
            {
                available.Add(cached);
                continue;
            }
            var candidates = knownFiles[file.Name].ToArray();
            if (candidates.Length == 0 && cached == null) continue;

            // Import boards from older versions, or recover metadata from a file replaced outside this exporter.
            // The header and navigation precede the board's embedded operator photos.
            using var reader = file.OpenText();
            var buffer = new char[32768];
            var header = new string(buffer, 0, reader.ReadBlock(buffer, 0, buffer.Length));
            var metadata = Metadata().Match(header);
            (int Sector, int Shift) key;
            if (metadata.Success && int.TryParse(metadata.Groups[1].Value, out var sectorId)
                && int.TryParse(metadata.Groups[2].Value, out var shiftId))
                key = (sectorId, shiftId);
            else
            {
                if (candidates.Length != 1) continue;
                key = (candidates[0].Sector, candidates[0].Shift);
            }
            var dateMatch = metadata.Success ? metadata.Groups[3] : LegacyDate().Match(header).Groups[1];
            if (!dateMatch.Success && !LegacyBoard().IsMatch(header)) continue;
            var count = metadata.Success && int.TryParse(metadata.Groups[4].Value, out var assigned) ? (int?)assigned : null;
            available.Add(new HaidaiPublishedBoard(file.Name, key.Sector, key.Shift, dateMatch.Value, count, file.LastWriteTimeUtc));
        }

        var published = available.ToLookup(board => (board.Sector, board.Shift));
        var navigation = new Dictionary<string, string>();
        var markup = new StringBuilder();
        foreach (var sector in sectors)
        {
            var links = new StringBuilder();
            var latestDate = "";
            string? preferredHref = null;
            foreach (var shift in shifts)
            {
                var canonical = fileName(sector.Name, shift.Name);
                var board = published[(sector.Id, shift.Id)].OrderByDescending(item => item.Date, StringComparer.Ordinal)
                    .ThenByDescending(item => string.Equals(item.File, canonical, StringComparison.OrdinalIgnoreCase))
                    .ThenBy(item => item.File, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                if (board == null) continue;
                var href = Uri.EscapeDataString(board.File);
                navigation[$"{sector.Id}:{shift.Id}"] = href;
                if (preferredHref == null || string.CompareOrdinal(board.Date, latestDate) > 0)
                {
                    preferredHref = href;
                    latestDate = board.Date;
                }
                var date = FormatDate(board.Date, japanese);
                links.Append($"""<a href="{href}"><strong class="shift">{E(shift.Localized(japanese))}</strong>""");
                if (date.Length > 0)
                    links.Append($""" <time datetime="{E(board.Date)}">{E(date)}</time>""");
                var count = board.AssignedCount;
                if (count.HasValue)
                    links.Append($"""<span class="summary"><b>{count.Value}</b> {E(japanese ? "名配置" : count.Value == 1 ? "operador escalado" : "operadores escalados")}</span>""");
                else
                    links.Append($"""<span class="summary unavailable">{(japanese ? "集計なし" : "Resumo indisponível")}</span>""");
                if (board.Leaders is { Length: > 0 })
                {
                    links.Append("<span class=leaders>");
                    foreach (var leader in board.Leaders)
                    {
                        var name = E(japanese && !string.IsNullOrWhiteSpace(leader.NameJp) ? leader.NameJp : leader.Name);
                        var photo = HaidaiHtmlRenderer.PhotoDataUri(assetRoot, leader.Code);
                        links.Append($"""<span class="person"><img class="photo" src="{photo}" alt=""><span><b>{E(leader.Role)}</b><span class="name" title="{name}">{name}</span></span></span>""");
                    }
                    links.Append("</span>");
                }
                links.Append("</a>");
            }
            var sectorName = E(sector.Localized(japanese));
            if (preferredHref != null)
                markup.Append($"""<section><h2><a href="{preferredHref}">{sectorName}</a></h2><nav>{links}</nav></section>""");
            else if (sector.IsActive)
                markup.Append($"""<section class="unpublished"><h2>{sectorName}</h2><p>{(japanese ? "未公開" : "Sem quadro publicado")}</p></section>""");
        }

        var heading = japanese ? "セクターとシフトを選択" : "Escolher setor e turno";
        var empty = japanese ? "公開された配置表はありません。" : "Nenhum quadro publicado.";
        var page = $$"""
            <!doctype html>
            <html lang="{{(japanese ? "ja" : "pt-BR")}}">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width,initial-scale=1">
            <title>Haidai | {{heading}}</title>
            <style>
            {{HaidaiHtmlRenderer.Theme}}
            body{font-size:clamp(16px,1vw,36px);line-height:1.35}
            header,main{padding:1.25em 2vw}header{background:var(--header);color:white}
            h1,h2,p{margin:0}header span{font-size:.85em;font-weight:700;letter-spacing:.12em;color:var(--soft)}
            h1{font-size:1.8em}main{display:grid;grid-template-columns:repeat(auto-fill,minmax(min(100%,clamp(300px,22vw,840px)),1fr));gap:1em;grid-auto-rows:1fr}
            section{background:white;border:1px solid var(--line);border-radius:.85em;min-width:0;overflow-wrap:anywhere;box-shadow:0 12px 32px #0f172a0d}
            h2{padding:.55em .75em;font-size:1.35em;background:var(--soft);border-radius:.62em .62em 0 0}
            a{color:var(--navy);text-decoration:none}h2 a:hover,h2 a:focus-visible{text-decoration:underline}
            nav{display:grid;gap:.65em;padding:.8em;grid-auto-rows:1fr}
            nav a{display:grid;grid-template-columns:1fr auto;align-content:start;align-items:center;gap:.2em .5em;padding:.7em;border:1px solid var(--line);border-radius:.65em}
            nav a:hover,nav a:focus-visible{background:#f2f6ff;border-color:var(--blue)}
            time,.summary,.unpublished p{font-size:.88em;color:var(--muted);font-variant-numeric:tabular-nums}
            .summary,.leaders{grid-column:1/-1}.summary b{font-size:1.32em;color:var(--blue)}
            .person{display:flex;align-items:center;gap:.8em;margin-top:.45em;border-top:1px solid var(--line);padding-top:.65em}
            .person b{font-size:.78em;color:var(--blue)}.name{display:-webkit-box;-webkit-box-orient:vertical;-webkit-line-clamp:2;overflow:hidden;font-weight:650}
            .unpublished{background:#f7f9fc;color:var(--muted)}.unpublished h2{background:#eef2f7}.unpublished p{padding:1em}
            @media(max-width:1550px){nav{padding:.5em}nav a{padding:.5em}.person{gap:.5em}header,main{padding:1em 1.5vw} }
            </style>
            </head>
            <body><header><span>TEAMOPS · HAIDAI</span><h1>{{heading}}</h1></header><main>{{(markup.Length == 0 ? $"<p>{empty}</p>" : markup.ToString())}}</main></body>
            </html>
            """;
        WriteFile(catalogPath, JsonSerializer.Serialize(available));
        WriteFile(Path.Combine(directory, NavigationFile), "window.haidaiPublished = " + JsonSerializer.Serialize(navigation) + ";");
        WriteFile(Path.Combine(directory, IndexFile), page);
    }

    internal static string FormatDate(string date, bool japanese) =>
        DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)
            ? value.ToString(japanese ? "yyyy/MM/dd" : "dd/MM/yyyy", CultureInfo.InvariantCulture)
            : date;

    internal static void WriteFile(string path, string content)
    {
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    internal static string E(string? value) => WebUtility.HtmlEncode(value ?? "");

    internal static FileStream LockDirectory(string directory)
    {
        var path = Path.Combine(directory, ".haidai-publish.lock");
        for (var attempt = 0; ; attempt++)
        {
            try { return File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 20) { Thread.Sleep(100); }
        }
    }

    [GeneratedRegex("""<meta name="teamops-haidai" content="(\d+):(\d+):(\d{4}-\d{2}-\d{2})(?::(\d+))?">""")]
    private static partial Regex Metadata();

    [GeneratedRegex("""(?:class="title-date"|<span>Data</span><strong)\s*>(\d{4}-\d{2}-\d{2})<""", RegexOptions.IgnoreCase)]
    private static partial Regex LegacyDate();

    [GeneratedRegex("""<title>Haidai |<title>\{\{E\(title\)\}\}</title>""", RegexOptions.IgnoreCase)]
    private static partial Regex LegacyBoard();
}
