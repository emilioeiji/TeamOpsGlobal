using System.Globalization;
using System.Text;

namespace TeamOps.UI.Services;

public sealed class HaidaiDisplaySettings
{
    public HaidaiDisplaySettings()
    {
    }

    public HaidaiDisplaySettings(int sectorId, int referenceWidth, int referenceHeight, int rotationSeconds)
    {
        SectorId = sectorId;
        ReferenceWidth = referenceWidth;
        ReferenceHeight = referenceHeight;
        RotationSeconds = rotationSeconds;
    }

    public int SectorId { get; set; }
    public int ReferenceWidth { get; set; }
    public int ReferenceHeight { get; set; }
    public int RotationSeconds { get; set; }

    public static HaidaiDisplaySettings Default(int sectorId) => new(sectorId, 3840, 2160, 12);
}

public static class HaidaiHtmlRenderer
{
    internal static string Duty(HaidaiBoardRow row) =>
        HaidaiModuleService.IsLeadership(row.AssignmentCode) ? Role(row.AssignmentCode) : Role(row.ProfileCode);

    internal static HaidaiBoardRow[] Leaders(HaidaiBoardPayload board) =>
        board.Groups.SelectMany(group => group.Rows)
            .Where(row => row.IsLineupActive && row.ExceptionMotiveId is not (1 or 2)
                && (HaidaiModuleService.IsLeadership(row.AssignmentCode) || row.IsLeader && row.LocalId.HasValue))
            .DistinctBy(row => row.CodigoFJ, StringComparer.OrdinalIgnoreCase)
            .OrderBy(row => LeaderRank(Duty(row)))
            .ThenBy(row => row.GroupName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    internal const string Theme = """
:root{color-scheme:light;--navy:#12376e;--blue:#2563eb;--ink:#162538;--muted:#5f7188;--line:#d9e3ef;--soft:#e7efff;
 --header:linear-gradient(135deg,#12376e 0%,#1d5eb9 100%);--photo:115px;--card:314px}
@media(min-width:1600px){:root{--photo:125px;--card:335px}}
@media(min-width:2200px){:root{--photo:140px;--card:440px}}
@media(min-width:3200px){:root{--photo:150px;--card:496px}}
*{box-sizing:border-box}
[hidden]{display:none!important}
body{margin:0;min-height:100vh;background:linear-gradient(180deg,#edf3fb,#f7f9fc);color:var(--ink);font-family:"Segoe UI","Yu Gothic UI",Arial,sans-serif}
.photo{display:block;width:var(--photo);height:var(--photo);object-fit:contain;border-radius:10%;background:#edf3fb}
a:focus-visible,button:focus-visible{outline:3px solid #e29a12;outline-offset:2px}
""";

    public static string Render(
        string sectorName,
        string shiftName,
        HaidaiBoardPayload board,
        HaidaiDisplaySettings settings,
        string assetRoot,
        string locale = "pt-BR",
        HaidaiShiftLink? otherShift = null,
        bool published = false)
    {
        var japanese = locale == "ja-JP";
        string L(string pt, string jp) => japanese ? jp : pt;
        var leaders = Leaders(board);
        var trainees = board.Areas
            .SelectMany(area => area.Locations)
            .SelectMany(location => location.Operators)
            .Where(row => row.IsTrainee || !string.IsNullOrWhiteSpace(row.TrainerCodigoFJ))
            .DistinctBy(row => row.CodigoFJ, StringComparer.OrdinalIgnoreCase)
            .OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var activeAreas = board.Areas.Where(area => area.Locations.Count > 0).ToArray();
        var areasMarkup = activeAreas.Length == 0
            ? $"<p class=\"empty-state\">{L("Nenhum local ativo neste quadro", "有効な作業場所がありません")}</p>"
            : string.Join(Environment.NewLine, activeAreas.Select(area => BuildArea(area, assetRoot, japanese)));
        var inactiveAreas = board.Areas.Where(area => area.Locations.Count == 0)
            .Select(area => E(AreaName(area, japanese))).ToArray();
        var inactiveMarkup = inactiveAreas.Length == 0 ? "" :
            $"<aside class=\"inactive-areas\"><strong>{L("Sem locais ativos", "有効な作業場所なし")}</strong><span>{string.Join(" · ", inactiveAreas)}</span></aside>";
        var leadersMarkup = leaders.Length == 0
            ? $"<div class=\"empty-compact\">{L("Nenhum líder escalado", "配置リーダーなし")}</div>"
            : string.Join(Environment.NewLine, leaders.Select(row => BuildLeader(row, japanese, assetRoot)));
        if (board.LineLeaders.Count > 0)
            leadersMarkup += $"<strong>{L("GLs da linha", "ラインGL")}</strong><div>{E(string.Join(" · ", board.LineLeaders))}</div>";
        var trainingMarkup = trainees.Count == 0
            ? $"<div class=\"empty-compact\">{L("Sem treinamento neste turno", "このシフトの研修なし")}</div>"
            : string.Join(Environment.NewLine, trainees.Select(row => BuildTraining(row, japanese)));

        var ratio = settings.ReferenceWidth / (double)settings.ReferenceHeight;

        var date = HaidaiPublication.FormatDate(board.DateIso, japanese);
        var title = $"Haidai | {sectorName} — {shiftName} | {date}";
        var metadata = published
            ? $"""<meta name="teamops-haidai" content="{board.SectorId}:{board.ShiftId}:{E(board.DateIso)}:{board.Summary.AssignedCount}">"""
            : "";
        var navigationScript = published ? $"""<script src="{HaidaiPublication.NavigationFile}"></script>""" : "";
        var navigation = published
            ? $"""<a class="switch" href="{HaidaiPublication.IndexFile}">{L("Todos os Haidai", "配置表一覧")}</a>"""
            : "";
        if (otherShift != null)
        {
            var destination = otherShift.FileName == null
                ? $"aria-disabled=\"true\" title=\"{L("Quadro ainda não publicado", "配置表は未公開です")}\""
                : $"href=\"{Uri.EscapeDataString(otherShift.FileName)}\"";
            navigation += $"""<a class="switch" data-shift="{board.SectorId}:{otherShift.Id}" {destination}>{E(otherShift.Name)}</a>""";
        }

        return $$$"""
<!doctype html>
<html lang="{{{L("pt-BR", "ja")}}}">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover">
{{{metadata}}}
<title>{{{E(title)}}}</title>
<style>
{{{Theme}}}
:root{--unit:clamp(12px,min(1vw,calc(1vh * {{{ratio.ToString("0.####", CultureInfo.InvariantCulture)}}})),44px);--gap:calc(var(--unit)*.48)}
body{padding:var(--gap)}
.tv{display:grid;grid-template-columns:minmax(0,1fr);gap:var(--gap)}
.top{display:flex;align-items:center;justify-content:space-between;gap:1em;padding:.5em .8em;border-radius:.6em;background:var(--header);color:white;font-size:var(--unit)}
.eyebrow{font-size:.68em;font-weight:800;color:#e7efff;letter-spacing:.1em}
.top h1{margin:0;font-size:2em;line-height:1.08;overflow-wrap:anywhere}
.meta,.meta nav{display:flex;flex-wrap:wrap;align-items:center;gap:.5em}
.meta-item{display:grid;margin-inline-end:.45em}.meta-item span{font-size:.62em;color:#e7efff}.meta-item time{font-size:1.04em;font-weight:800;white-space:nowrap}
.switch{display:inline-block;padding:.52em .75em;border-radius:.45em;border:1px solid #ffffff60;background:#ffffff20;font-size:.83em;font-weight:750;color:white;text-decoration:none;white-space:nowrap}
.switch[href]:hover,.switch[href]:focus-visible{background:#e7efff;color:var(--navy)}
.switch[aria-disabled]{opacity:.52}
.content{align-items:start;display:grid;grid-template-columns:minmax(0,1fr) minmax(190px,16vw);gap:var(--gap);font-size:clamp(14px,calc(var(--unit)*.8),30px)}
.area-panel,.side-card,.training{border:1px solid var(--line);border-radius:calc(var(--unit)*.55);background:white;min-width:0}
.area-panel{display:grid;grid-template-columns:minmax(0,1fr);gap:var(--gap);padding:var(--gap)}
.areas{display:grid;grid-template-columns:repeat(var(--columns,1),minmax(0,1fr));gap:var(--gap)}
.area-card{min-width:0;border:1px solid var(--line);border-radius:.6em;background:#f7f9fc;overflow-wrap:anywhere}
.area-head{display:flex;align-items:center;justify-content:space-between;gap:.5em;padding:.38em .6em;background:var(--soft);border-radius:.6em .6em 0 0}
.area-title,.location-head{display:flex;flex-wrap:wrap;align-items:baseline;gap:.15em .55em;min-width:0}
.area-title strong{font-size:1.48em;color:var(--navy)}.area-title small,.location-head small{font-size:.78em;color:var(--muted);font-weight:650}
.count{min-width:1.8em;padding:.15em .35em;border-radius:2em;text-align:center;background:var(--blue);color:white;font-weight:850}
.locations{display:grid;grid-template-columns:repeat(var(--stations,1),minmax(0,1fr));gap:.4em;padding:.4em}
@media(max-width:1550px){:root{--gap:4px}}
.location{min-width:0;padding:.48em;border:1px solid var(--line);border-radius:.45em;background:white}
.location-head{margin-bottom:.35em;color:var(--blue)}.location-head strong{font-size:clamp(18px,1.28vw,54px);line-height:1.12}
.operator-grid{display:grid;grid-template-columns:repeat(auto-fill,min(100%,var(--card)));gap:min(var(--gap),12px);justify-content:start}
.operator{display:grid;grid-template-columns:var(--photo) minmax(0,1fr);align-items:center;gap:var(--gap);padding:min(var(--gap),10px);border:1px solid var(--line);border-radius:.65em;background:#f7f9fc;min-width:0}
.operator.leader{background:var(--soft);border-color:#a6c3fc}
.operator.trainee{background:#fff4d9;border-color:#ecc26a}
.operator-copy{min-width:0;font-size:clamp(15px,.8vw,25px);line-height:1.2}
.operator-name,.operator-note,.secondary,.identity{display:-webkit-box;-webkit-box-orient:vertical;overflow:hidden;overflow-wrap:anywhere;-webkit-line-clamp:2;height:2.4em}
.operator-name{font-size:1.12em;font-weight:750}
.secondary,.identity{height:1.2em;-webkit-line-clamp:1;font-size:.86em;color:var(--muted)}
.identity{color:var(--navy);font-weight:700;font-variant-numeric:tabular-nums;margin:.15em 0}
.operator-note{font-size:.83em;font-weight:600;color:#455b78}
.operator:focus-visible{outline:3px solid var(--blue)}
.location-head{min-height:clamp(24px,1.75vw,68px)}
.location-empty{padding:.42em .55em;border-radius:.3em;background:#fff0cd;color:#784900;font-size:1em;font-weight:750}
.inactive-areas{display:flex;flex-wrap:wrap;gap:.15em .75em;padding:.32em .55em;background:var(--soft);color:var(--muted);border-radius:.35em;overflow-wrap:anywhere;font-size:.88em}
.empty-state{grid-column:1/-1;margin:.5em;color:var(--muted);font-size:1.25em}
.side{display:grid;gap:var(--gap);min-height:0;align-items:start}
.metrics{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:.3em;padding:.4em}
.metric{display:flex;flex-wrap:wrap;align-items:baseline;gap:.1em .3em;padding:.22em .35em;border-radius:.35em;background:var(--soft);overflow-wrap:anywhere}
.metric strong{color:var(--blue);font-size:1.48em;line-height:1}.metric span{color:var(--muted);font-size:.8em;font-weight:700}
.leaders{display:grid;min-height:0;padding:.5em}
.panel-title{margin:0;font-size:1em;color:var(--navy);overflow-wrap:anywhere}
.leader-list{min-height:0;display:grid;align-content:start;gap:.3em;margin-top:.3em}
.leader-list>.leader{display:grid;justify-items:center;gap:.35em;text-align:center;padding:.3em .4em;border:1px solid var(--line);border-radius:.35em;background:#f7f9fc;overflow-wrap:anywhere}
.leader strong{display:block;font-size:.99em}.leader strong + span{color:var(--muted);font-size:.78em}
.role{display:inline-block;margin-right:.35em;padding:.1em .3em;border-radius:.3em;background:#e7f7ee;color:#075f53;font-size:.75em}
.training{display:flex;align-items:center;justify-content:space-between;gap:.6em;padding:.35em .6em;font-size:calc(var(--unit)*.79)}
.training-list{display:flex;flex-wrap:wrap;align-items:center;gap:.3em .55em;min-width:0;}
.training-item{padding:.2em .45em;border-radius:.4em;background:#fff3d1;border:1px solid #e4c46e;font-size:.86em;overflow-wrap:anywhere}
.empty-compact{color:var(--muted);font-size:.84em}
.leader-list>.leader .photo{max-width:100%}
.operator-grid{justify-content:space-evenly}
.compact{--gap:4px}
.compact .top{padding:.32em .75em}
.compact .top h1{font-size:1.5em}
.compact .operator-grid{gap:3px}
.compact .operator-name{font-size:1.04em}
.compact .operator-note{height:auto}
.compact .training{font-size:clamp(13px,var(--copy),22px);padding:.22em .5em}
.compact :is(.area-panel,.location,.locations,.operator,.area-head){padding:4px}
.compact .location-head{min-height:0;margin-bottom:3px}
.compact .location-head strong,.compact .area-title strong{font-size:1.08em}
.compact .operator-copy{font-size:var(--copy)}
.compact .operator-note:empty,.compact .secondary:empty{height:0}
.compact .leader-list>.leader{gap:2px;padding:3px}
.compact .content{font-size:clamp(14px,var(--copy),24px)}
@media(max-width:800px){
 .top,.training{flex-wrap:wrap}.content{grid-template-columns:minmax(0,1fr)}
 .side{grid-row:1}.meta{min-width:0}.switch{white-space:normal}
}
</style>
</head>
<body>
<main class="tv{{{(board.Summary.AssignedCount <= 8 ? " light-turn" : "")}}}">
 <header class="top"><div><span class="eyebrow">Haidai</span><h1>{{{E(sectorName)}}} — {{{E(shiftName)}}}</h1></div><div class="meta"><div class="meta-item"><span>{{{L("Data operacional", "稼働日")}}}</span><time datetime="{{{E(board.DateIso)}}}">{{{E(date)}}}</time></div><nav>{{{navigation}}}</nav></div></header>
 <section class="content"><section class="area-panel"><div class="areas">{{{areasMarkup}}}</div>{{{inactiveMarkup}}}</section><aside class="side"><section class="side-card metrics">{{{Metric(L("Escalados", "配置済"), board.Summary.AssignedCount)}}}{{{Metric(L("Áreas", "エリア"), board.Areas.Count)}}}{{{Metric(L("Treino", "研修"), trainees.Count)}}}{{{Metric(L("Faltas", "欠勤"), board.Summary.FaltaCount)}}}{{{Metric(L("Yukyu", "有休"), board.Summary.YukyuCount)}}}{{{Metric(L("Duplas", "ペア"), board.Summary.PairCount)}}}</section><section class="side-card leaders"><h2 class="panel-title">{{{L("Liderança escalada", "配置リーダー")}}}</h2><div class="leader-list">{{{leadersMarkup}}}</div></section></aside></section>
 <footer class="training"><div class="training-list"><strong class="panel-title">{{{L("Treinamentos", "研修")}}}</strong>{{{trainingMarkup}}}</div></footer>
</main>
{{{navigationScript}}}
<script>
(() => {
  const shift = document.querySelector('[data-shift]');
  if (shift && window.haidaiPublished) {
    const destination = window.haidaiPublished[shift.dataset.shift];
    if (destination) {
      shift.href = destination;
      shift.removeAttribute('aria-disabled');
      shift.removeAttribute('title');
    } else {
      shift.removeAttribute('href');
      shift.setAttribute('aria-disabled', 'true');
      shift.title = '{{{L("Quadro ainda não publicado", "配置表は未公開です")}}}';
    }
  }

  // Measure the complete board in normal flow. Never split, clone or hide a station.
  const root = document.documentElement;
  const areas = [...document.querySelectorAll('.area-card')];
  const stations = [...document.querySelectorAll('.locations')];
  const tv = document.querySelector('.tv');
  function fit() {
    root.classList.remove('compact');
    for (const key of ['--photo','--card','--copy']) root.style.removeProperty(key);
    const css = getComputedStyle(root);
    const preferred = parseFloat(css.getPropertyValue('--photo'));
    const fullCard = parseFloat(css.getPropertyValue('--card'));
    let bestHeight = Infinity, best;
    const set = ([columns,across,photo,width,font,compact]) => {
      root.classList.toggle('compact',compact);
      root.style.setProperty('--photo',photo+'px');
      root.style.setProperty('--card',width+'px');
      root.style.setProperty('--copy',font+'px');
      root.style.setProperty('--columns',columns);
      stations.forEach(el=>el.style.setProperty('--stations',Math.min(across,el.childElementCount)));
    };
    const limit = Math.max(1,Math.min(4,areas.length));
    const places = Math.max(1,...stations.map(el=>Math.min(4,el.childElementCount)));
    const minFont = innerWidth>=3000 ? 18 : innerWidth>=1800 ? 14 : 13;
    const sizes = [[preferred,fullCard,0,false]];
    for (const factor of [1,.9,.8,.7,.6,.5]) {
      const photo=Math.max(64,Math.round(preferred*factor));
      const font=Math.max(minFont,Math.round(Math.min(25,innerWidth*.0085)*factor));
      sizes.push([photo,photo+Math.round(font*9.5)+14,font,true]);
      sizes.push([photo,photo+Math.round(font*7.2)+12,font,true]);
    }
    for (const size of sizes) {
      let choice, shortest=Infinity;
      for(let columns=limit;columns>=1;columns--){
        for(let across=places;across>=1;across--){
          const candidate=[columns,across,...size];
          set(candidate);
          if(stations.some(el=>el.firstElementChild && el.firstElementChild.clientWidth < size[1]+10) && columns*across>1)continue;
          const h=tv.getBoundingClientRect().bottom+parseFloat(getComputedStyle(document.body).paddingBottom);
          if(h<bestHeight){best=candidate;bestHeight=h}
          if(h<shortest){shortest=h;choice=candidate}
        }
      }
      if(shortest<=innerHeight+0.5){set(choice);return}
    }
    // At the readability floor the document scrolls vertically, with every operator still present.
    if(best)set(best);
  }
  fit();
  let frame;
  addEventListener('resize',()=>{cancelAnimationFrame(frame);frame=requestAnimationFrame(fit)});
})();
</script>
</body>
</html>
""";
    }

    private static string BuildArea(HaidaiDisplayArea area, string assetRoot, bool japanese)
    {
        var locations = string.Join(Environment.NewLine, area.Locations.Select(location => BuildLocation(location, assetRoot, japanese)));
        var name = AreaName(area, japanese);
        return $"""
<article class="area-card" data-operators="{area.OperatorCount}" data-locations="{area.Locations.Count}">
 <header class="area-head"><div class="area-title"><strong>{E(name)}</strong>{SecondaryName(area.Code, name)}</div><span class="count">{area.OperatorCount}</span></header>
 <div class="locations">{locations}</div>
</article>
""";
    }

    private static string BuildLocation(HaidaiDisplayLocation location, string assetRoot, bool japanese)
    {
        var name = DisplayName(location.Name, location.NameJp, japanese);
        var operators = location.Operators.Count == 0
            ? $"<div class=\"location-empty\">{(japanese ? "配置者なし" : "Sem operador escalado")}</div>"
            : string.Join(Environment.NewLine, location.Operators.Select(row => BuildOperator(row, assetRoot, japanese)));
        return $"""
<section class="location{(location.Operators.Count <= 2 ? " sparse" : "")}"><header class="location-head"><strong>{E(name)}</strong>{SecondaryName(location.ShortCode, name)}</header><div class="operator-grid">{operators}</div></section>
""";
    }

    private static string BuildOperator(HaidaiBoardRow row, string assetRoot, bool japanese)
    {
        var classes = "operator" + (row.IsTrainee ? " trainee" : "") + (row.IsLeader ? " leader" : "");
        var notes = new List<string>();
        if (row.IsTrainee) notes.Add(japanese ? "研修" : "Treino");
        if (!row.CountsTowardKousu) notes.Add(japanese ? "工数に含めない" : "Não conta kousu");
        if (!string.IsNullOrWhiteSpace(row.MovementSummary)) notes.Add(row.MovementSummary);
        if (row.ExceptionMotiveId > 0 && !string.IsNullOrWhiteSpace(row.ExceptionMotiveName)
            && !notes.Any(text => text.Contains(row.ExceptionMotiveName, StringComparison.OrdinalIgnoreCase)))
            notes.Add(row.ExceptionMotiveName);
        var name = DisplayName(row.Name, row.NameJp, japanese);
        var secondary = name == row.Name ? row.NameJp : row.Name;
        if (secondary == name) secondary = "";
        var note = string.Join(" • ", notes.Distinct());
        var identity = string.IsNullOrWhiteSpace(row.ProfileCode) && !row.IsLeader
            ? row.CodigoFJ : $"{row.CodigoFJ} · {Role(row.ProfileCode)}";
        var full = E(string.Join(" | ", new[] { name, secondary, identity, note }.Where(v => !string.IsNullOrWhiteSpace(v))));
        return $"""
<article class="{classes}" data-fj="{E(row.CodigoFJ)}" tabindex="0" title="{full}" aria-label="{full}">
 <img class="photo" src="{PhotoDataUri(assetRoot, row.CodigoFJ)}" alt="">
 <div class="operator-copy"><div class="operator-name">{E(name)}</div><div class="secondary">{E(secondary)}</div>
 <div class="identity">{E(identity)}</div><div class="operator-note">{E(note)}</div></div>
</article>
""";
    }

    private static string BuildLeader(HaidaiBoardRow row, bool japanese, string assetRoot) =>
        $"""
<article class="leader" data-leader="{E(row.CodigoFJ)}"><img class="photo" src="{PhotoDataUri(assetRoot, row.CodigoFJ)}" alt="">
<strong><span class="role">{E(Duty(row))}</span>{E(DisplayName(row.Name, row.NameJp, japanese))}</strong><span>{E(row.CodigoFJ)} · {E(row.GroupName)} • {E(row.Status)}</span></article>
""";

    private static string BuildTraining(HaidaiBoardRow row, bool japanese) =>
        $"<span class=\"training-item\"><strong>{E(DisplayName(row.Name, row.NameJp, japanese))}</strong> • {E(string.IsNullOrWhiteSpace(row.TrainerName) ? (japanese ? "指導者未設定" : "Treinador não informado") : row.TrainerName)}</span>";

    private static string AreaName(HaidaiDisplayArea area, bool japanese) =>
        DisplayName(string.IsNullOrWhiteSpace(area.NamePt) ? area.Code : area.NamePt, area.NameJp, japanese);

    private static string DisplayName(string name, string? japaneseName, bool japanese) =>
        japanese && !string.IsNullOrWhiteSpace(japaneseName) ? japaneseName : name;

    private static string SecondaryName(string code, string name) =>
        string.IsNullOrWhiteSpace(code) || string.Equals(code.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)
            ? "" : $"<small>{E(code)}</small>";

    private static string Metric(string label, int value) => $"<article class=\"metric\"><strong>{value}</strong><span>{E(label)}</span></article>";

    private static string Role(string value) => string.IsNullOrWhiteSpace(value) ? "GL" : value.Trim().ToUpperInvariant();

    private static int LeaderRank(string profile) => Role(profile) switch
    {
        "KL" => 0,
        "GL" => 1,
        "SV" => 2,
        "MANAGER" => 3,
        "DIRECTOR" => 4,
        _ => 5
    };

    public static string PhotoDataUri(string assetRoot, string codigoFJ)
    {
        if (Path.GetFileName(codigoFJ) != codigoFJ) throw new ArgumentException(nameof(codigoFJ));
        var operatorsRoot = Path.Combine(assetRoot, "operators");
        foreach (var extension in new[] { ".png", ".jpg", ".jpeg", ".webp" })
        {
            var candidate = Path.Combine(operatorsRoot, (codigoFJ ?? string.Empty).Trim() + extension);
            if (File.Exists(candidate)) return ToDataUri(candidate, extension);
        }

        var fallback = Path.Combine(assetRoot, "default-operator.png");
        if (File.Exists(fallback)) return ToDataUri(fallback, ".png");
        return "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg' width='80' height='80'><rect width='80' height='80' rx='40' fill='#dce6eb'/><circle cx='40' cy='30' r='15' fill='#78909d'/><path d='M14 76c2-20 14-30 26-30s24 10 26 30' fill='#78909d'/></svg>"));
    }

    private static string ToDataUri(string path, string extension)
    {
        var mime = extension.ToLowerInvariant() switch { ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp", _ => "image/png" };
        return $"data:{mime};base64,{Convert.ToBase64String(File.ReadAllBytes(path))}";
    }

    private static string E(string? value) => (value ?? string.Empty)
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal);
}

public sealed record HaidaiShiftLink(int Id, string Name, string? FileName = null);
