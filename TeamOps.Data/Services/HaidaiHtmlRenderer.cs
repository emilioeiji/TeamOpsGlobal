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
    internal static HaidaiBoardRow[] Leaders(HaidaiBoardPayload board) =>
        board.Groups.SelectMany(group => group.Rows)
            .Where(row => row.IsLeader && row.IsLineupActive && row.LocalId.HasValue && row.ExceptionMotiveId is not (1 or 2))
            .OrderBy(row => LeaderRank(row.ProfileCode))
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
        var rotationMilliseconds = settings.RotationSeconds * 1000;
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
html,body{height:100%}
body{padding:var(--gap);overflow:hidden}
.tv{height:100%;display:grid;grid-template-rows:auto minmax(0,1fr) auto;gap:var(--gap)}
.top{display:flex;align-items:center;justify-content:space-between;gap:1em;padding:.5em .8em;border-radius:.6em;background:var(--header);color:white;font-size:var(--unit)}
.eyebrow{font-size:.68em;font-weight:800;color:#e7efff;letter-spacing:.1em}
.top h1{margin:0;font-size:2em;line-height:1.08;overflow-wrap:anywhere}
.meta,.meta nav{display:flex;flex-wrap:wrap;align-items:center;gap:.5em}
.meta-item{display:grid;margin-inline-end:.45em}.meta-item span{font-size:.62em;color:#e7efff}.meta-item time{font-size:1.04em;font-weight:800;white-space:nowrap}
.switch{display:inline-block;padding:.52em .75em;border-radius:.45em;border:1px solid #ffffff60;background:#ffffff20;font-size:.83em;font-weight:750;color:white;text-decoration:none;white-space:nowrap}
.switch[href]:hover,.switch[href]:focus-visible{background:#e7efff;color:var(--navy)}
.switch[aria-disabled]{opacity:.52}
.content{min-height:0;display:grid;grid-template-columns:minmax(0,1fr) minmax(12em,16vw);gap:var(--gap);font-size:calc(var(--unit)*.8)}
.area-panel,.side-card,.training{border:1px solid var(--line);border-radius:calc(var(--unit)*.55);background:white;min-width:0}
.area-panel{min-height:0;display:grid;grid-template-rows:minmax(0,1fr) auto;gap:var(--gap);padding:var(--gap)}
.pages{min-height:0;position:relative}
.area-page{position:absolute;inset:0;display:grid;grid-template-columns:repeat(var(--columns,1),minmax(0,1fr));align-content:start;gap:var(--gap);overflow:auto;scrollbar-gutter:stable}
.area-card{min-width:0;border:1px solid var(--line);border-radius:.6em;background:#f7f9fc;overflow-wrap:anywhere}
.area-head{display:flex;align-items:center;justify-content:space-between;gap:.5em;padding:.38em .6em;background:var(--soft);border-radius:.6em .6em 0 0}
.area-title,.location-head{display:flex;flex-wrap:wrap;align-items:baseline;gap:.15em .55em;min-width:0}
.area-title strong{font-size:1.48em;color:var(--navy)}.area-title small,.location-head small{font-size:.78em;color:var(--muted);font-weight:650}
.count{min-width:1.8em;padding:.15em .35em;border-radius:2em;text-align:center;background:var(--blue);color:white;font-weight:850}
.locations{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,calc(var(--card) + 1.5em)),1fr));gap:.4em;padding:.4em}
@media(max-width:1550px){:root{--gap:4px}.locations{grid-template-columns:minmax(0,1fr)}}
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
.inactive-areas{display:flex;flex-wrap:wrap;gap:.15em .75em;padding:.32em .55em;background:var(--soft);color:var(--muted);border-radius:.35em;max-height:5em;overflow:auto;overflow-wrap:anywhere;font-size:.88em}
.empty-state{grid-column:1/-1;margin:.5em;color:var(--muted);font-size:1.25em}
.side{display:grid;grid-template-rows:auto minmax(0,1fr);gap:var(--gap);min-height:0;align-items:start}
.metrics{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:.3em;padding:.4em}
.metric{display:flex;flex-wrap:wrap;align-items:baseline;gap:.1em .3em;padding:.22em .35em;border-radius:.35em;background:var(--soft);overflow-wrap:anywhere}
.metric strong{color:var(--blue);font-size:1.48em;line-height:1}.metric span{color:var(--muted);font-size:.8em;font-weight:700}
.leaders{display:grid;grid-template-rows:auto minmax(0,1fr);min-height:0;max-height:100%;padding:.5em;overflow:hidden}
.panel-title{margin:0;font-size:1em;color:var(--navy);overflow-wrap:anywhere}
.leader-list{min-height:0;display:grid;align-content:start;gap:.3em;overflow:auto;margin-top:.3em}
.leader-list>.leader{display:grid;justify-items:center;gap:.35em;text-align:center;padding:.3em .4em;border:1px solid var(--line);border-radius:.35em;background:#f7f9fc;overflow-wrap:anywhere}
.leader strong{display:block;font-size:.99em}.leader strong + span{color:var(--muted);font-size:.78em}
.role{display:inline-block;margin-right:.35em;padding:.1em .3em;border-radius:.3em;background:#e7f7ee;color:#075f53;font-size:.75em}
.training{display:flex;align-items:center;justify-content:space-between;gap:.6em;padding:.35em .6em;font-size:calc(var(--unit)*.79)}
.training-list{display:flex;flex-wrap:wrap;align-items:center;gap:.3em .55em;min-width:0;max-height:7vh;overflow:auto}
.training-item{padding:.2em .45em;border-radius:.4em;background:#fff3d1;border:1px solid #e4c46e;font-size:.86em;overflow-wrap:anywhere}
.empty-compact{color:var(--muted);font-size:.84em}
.page-control{display:flex;align-items:center;gap:.45em;font-weight:750;white-space:nowrap}
.page-control button{padding:.15em .52em;border:0;border-radius:.35em;background:var(--navy);color:#fff;font:inherit;cursor:pointer}
@media(max-width:800px),(max-height:500px){
 body{overflow:auto}.tv{height:auto;grid-template-rows:auto auto auto}.top{flex-wrap:wrap}
 .content{grid-template-columns:minmax(0,1fr)}.side{grid-template-rows:auto auto}.pages{min-height:60vh}
 .training{flex-wrap:wrap}.training-list{max-height:12vh}
}
</style>
</head>
<body>
<main class="tv{{{(board.Summary.AssignedCount <= 8 ? " light-turn" : "")}}}">
 <header class="top"><div><span class="eyebrow">Haidai</span><h1>{{{E(sectorName)}}} — {{{E(shiftName)}}}</h1></div><div class="meta"><div class="meta-item"><span>{{{L("Data operacional", "稼働日")}}}</span><time datetime="{{{E(board.DateIso)}}}">{{{E(date)}}}</time></div><nav>{{{navigation}}}</nav></div></header>
 <section class="content"><section class="area-panel"><div id="pages" class="pages"><div id="areaSource" class="area-page active">{{{areasMarkup}}}</div></div>{{{inactiveMarkup}}}</section><aside class="side"><section class="side-card metrics">{{{Metric(L("Escalados", "配置済"), board.Summary.AssignedCount)}}}{{{Metric(L("Áreas", "エリア"), board.Areas.Count)}}}{{{Metric(L("Treino", "研修"), trainees.Count)}}}{{{Metric(L("Faltas", "欠勤"), board.Summary.FaltaCount)}}}{{{Metric(L("Yukyu", "有休"), board.Summary.YukyuCount)}}}{{{Metric(L("Duplas", "ペア"), board.Summary.PairCount)}}}</section><section class="side-card leaders"><h2 class="panel-title">{{{L("Liderança escalada", "配置リーダー")}}}</h2><div class="leader-list">{{{leadersMarkup}}}</div></section></aside></section>
 <footer class="training"><div class="training-list"><strong class="panel-title">{{{L("Treinamentos", "研修")}}}</strong>{{{trainingMarkup}}}</div><div id="pageControl" class="page-control" hidden><button id="previous" type="button" aria-label="{{{L("Página anterior", "前のページ")}}}">‹</button><span id="pageLabel">1/1</span><button id="next" type="button" aria-label="{{{L("Próxima página", "次のページ")}}}">›</button><button id="rotation" type="button" aria-pressed="false">{{{L("Pausar", "一時停止")}}}</button></div></footer>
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

  const host = document.getElementById('pages');
  const cards = [...document.getElementById('areaSource').children];
  const control = document.getElementById('pageControl');
  const label = document.getElementById('pageLabel');
  const rotation = document.getElementById('rotation');
  let pages = [];
  let index = 0;
  let timer;
  let paused = matchMedia('(prefers-reduced-motion: reduce)').matches;

  const show = nextIndex => {
    index = (nextIndex + pages.length) % pages.length;
    pages.forEach((page, pageIndex) => {
      page.hidden = pageIndex !== index;
      page.classList.toggle('active', !page.hidden);
    });
    label.textContent = (index + 1) + '/' + pages.length;
  };

  const rotate = () => {
    clearInterval(timer);
    rotation.textContent = paused ? '{{{L("Retomar", "再開")}}}' : '{{{L("Pausar", "一時停止")}}}';
    rotation.setAttribute('aria-pressed', String(paused));
    if (pages.length > 1 && !paused)
      timer = setInterval(() => show(index + 1), {{{rotationMilliseconds}}});
  };

  const rebuild = () => {
    const width = host.clientWidth;
    const cardWidth = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--card'));
    const columns = Math.max(1, Math.min(4, cards.length, Math.floor(width / (cardWidth * 2.15))));
    control.hidden = false;
    host.replaceChildren();
    pages = [];
    const addPage = () => {
      const page = document.createElement('div');
      page.className = 'area-page';
      page.tabIndex = 0;
      page.style.setProperty('--columns', columns);
      host.appendChild(page);
      pages.push(page);
      return page;
    };

    let page = addPage();
    for (const source of cards) {
      const card = source.cloneNode(true);
      const operators = Number(card.dataset.operators || 0);
      const span = Math.min(columns, cards.length === 1 ? columns : Math.max(1, Math.ceil(operators / 12)));
      card.style.gridColumn = 'span ' + span;
      page.appendChild(card);
      if (page.childElementCount > 1 && page.scrollHeight > page.clientHeight + 1) {
        card.remove();
        page.hidden = true;
        page = addPage();
        page.appendChild(card);
      }
      if (page.scrollHeight <= page.clientHeight + 1) continue;

      // Repeat the area and station headers wherever their operators continue.
      const stations = [...card.querySelectorAll('.location')];
      const locationsHost = card.querySelector('.locations');
      if (!locationsHost) continue;
      locationsHost.replaceChildren();
      let fragment = card;
      for (const station of stations) {
        const entries = [...station.querySelector('.operator-grid').children];
        const makeStation = () => {
          const copy = station.cloneNode(true);
          copy.querySelector('.operator-grid').replaceChildren();
          fragment.querySelector('.locations').append(copy);
          return copy;
        };
        let copy = makeStation();
        for (const entry of entries) {
          copy.querySelector('.operator-grid').append(entry);
          if (page.scrollHeight <= page.clientHeight + 1) continue;
          entry.remove();
          if (!copy.querySelector('.operator-grid').childElementCount) copy.remove();
          page.hidden = true;
          page = addPage();
          fragment = card.cloneNode(true);
          fragment.querySelector('.locations').replaceChildren();
          page.append(fragment);
          copy = makeStation();
          copy.querySelector('.operator-grid').append(entry);
        }
      }
    }
    control.hidden = pages.length <= 1;
    show(Math.min(index, pages.length - 1));
    rotate();
  };

  document.getElementById('previous').onclick = () => { show(index - 1); rotate(); };
  document.getElementById('next').onclick = () => { show(index + 1); rotate(); };
  rotation.onclick = () => { paused = !paused; rotate(); };
  let resizeToken;
  addEventListener('resize', () => {
    clearTimeout(resizeToken);
    resizeToken = setTimeout(rebuild, 120);
  });
  rebuild();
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
<article class="leader"><img class="photo" src="{PhotoDataUri(assetRoot, row.CodigoFJ)}" alt="">
<strong><span class="role">{E(Role(row.ProfileCode))}</span>{E(DisplayName(row.Name, row.NameJp, japanese))}</strong><span>{E(row.GroupName)} • {E(row.Status)}</span></article>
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
