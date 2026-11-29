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

internal sealed record HaidaiPublishedBoard(string File, int Sector, int Shift, string Date, int? AssignedCount,
    DateTime LastWriteUtc = default);

internal static partial class HaidaiPublication
{
    internal const string IndexFile = "main.html";
    internal const string NavigationFile = "haidai-navigation.js";
    private const string CatalogFile = ".haidai-publications.json";

    internal static void WriteIndex(string directory,
        IReadOnlyList<HaidaiPublicationLabel> sectors, IReadOnlyList<HaidaiPublicationLabel> shifts,
        Func<string, string, string> fileName, IReadOnlyList<HaidaiPublishedBoard> exported, bool japanese)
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
            *{box-sizing:border-box}body{margin:0;background:#e7eff3;color:#102536;font:clamp(16px,1vw,36px)/1.4 "Segoe UI","Yu Gothic UI",sans-serif}
            header,main{padding:clamp(18px,2.5vw,78px)}header{background:#082c45;color:white}h1,h2,p{margin:0}h1{font-size:1.8em;overflow-wrap:anywhere}
            main{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,22em),1fr));gap:.8em;align-items:start}
            section{background:white;border:1px solid #b7ccd8;border-radius:.7em;padding:.75em;min-width:0;overflow-wrap:anywhere}h2{font-size:1.35em;margin:0 0 .4em}
            a{color:#084e70;text-decoration:none}h2 a:hover,h2 a:focus-visible{text-decoration:underline}
            nav{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,9em),1fr));gap:.45em}
            nav a{display:grid;gap:.1em;padding:.45em .65em;border-radius:.45em;background:#e3f0f6}
            nav a:hover,nav a:focus-visible{background:#084e70;color:white}
            time,.summary,.unpublished p{font-size:.83em}.summary b{font-size:1.24em}.unpublished{background:#f2f6f8;color:#425e71}
            </style>
            </head>
            <body><header><h1>Haidai — {{heading}}</h1></header><main>{{(markup.Length == 0 ? $"<p>{empty}</p>" : markup.ToString())}}</main></body>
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
