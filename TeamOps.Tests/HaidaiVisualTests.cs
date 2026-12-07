using TeamOps.UI.Services;
using Xunit;

namespace TeamOps.Tests;

public class HaidaiVisualTests
{
    [Fact]
    public void ExportKeepsOperatorCardsAndLocalizedLeadersAcrossPartialPublications()
    {
        using var temp = new DatabaseTestContext();
        var root = Path.Combine(Path.GetDirectoryName(temp.DatabasePath)!, "visual");
        Directory.CreateDirectory(root);
        var sectors = new[] { "DAD", "G-Bareru", "APL", "IAS" }
            .Select((name, i) => new HaidaiPublicationLabel { Id=i+1, Name=name }).ToArray();
        HaidaiPublicationLabel[] shifts = [new() { Id=1, Name="Hirukin", NameJp="昼勤" }, new() { Id=2, Name="Yakin", NameJp="夜勤" }];
        var published = new List<HaidaiPublishedBoard>();
        string FileName(string sector, string shift) => $"{sector}-{shift}.html";
        foreach (var sector in sectors.Take(3))
        foreach (var shift in shifts)
        {
            var count = sector.Id switch { 1 => 13, 2 => 3, _ => 39 };
            var rows = Enumerable.Range(1, count).Select(i => new HaidaiBoardRow(
                $"FJ{i:000}", i == 3 ? "Maria Aparecida dos Santos Oliveira & Silva de Albuquerque" :
                new[] { "Lucas Aoki", "Ana Tanaka", "Paulo Mori", "Renata Kato", "José Lima", "Marina Ito", "Carlos Sato" }[(i-1)%7],
                i == 3 ? "アウブケルケ マリア アパレシーダ ドス サントス" : new[] { "青木 ルーカス", "田中 アナ", "森 パウロ", "加藤 レナタ", "リマ ジョゼ", "伊藤 マリナ", "佐藤 カルロス" }[(i-1)%7],
                1, "Equipe A", false, i==1, i==1?"GL":"OP", 1,"Linha","L",sector.Id,1,"Linha","L",sector.Id,"L","L","",
                i==4,"","",i!=4,true,false,"",i==5?3:0,i==5?"Atraso":"","","Ativo",i==2?"Relief · 10:30":i==5?"Atraso · 09:10":"",0,[])).ToArray();
            HaidaiDisplayLocation Station(int id, string name, IEnumerable<HaidaiBoardRow> ops) =>
                new(id, name, $"P{id:00}", id, ops.ToArray()) { NameJp=$"作業場所 {id}" };
            HaidaiDisplayArea[] areas = sector.Id == 1 ?
                [new(1,"A1","Montagem","組立",1,[Station(1,"Linha 1",rows.Take(5)), Station(2,"Linha 2",rows.Skip(5).Take(4))]),
                 new(2,"A2","Inspeção","検査",2,[Station(3,"Controle final",rows.Skip(9)),Station(4,"Revisão",[])])] :
                [new(1,"A1","Montagem","組立",1,[Station(1,"Linha 1",rows)])];
            var board = new HaidaiBoardPayload("2026-12-08",shift.Id,sector.Id,new(count,count,0,0,0,0,0,0),
                [new(1,"Equipe A",count,rows)],[],areas) { LineLeaders=["Lucas Aoki"] };
            var jp = shift.Id==2;
            var file = FileName(sector.Name,shift.Name);
            var other = shifts[2-shift.Id];
            var html = HaidaiHtmlRenderer.Render(sector.Name,shift.Localized(jp),board,HaidaiDisplaySettings.Default(sector.Id),
                root,jp?"ja-JP":"pt-BR",new(other.Id,other.Localized(jp),FileName(sector.Name,other.Name)),true);
            File.WriteAllText(Path.Combine(root,file),html);
            published.Add(HaidaiPublishedBoard.FromBoard(file,board));
            Assert.Contains(HaidaiHtmlRenderer.Theme,html);
            Assert.Contains("Oliveira &amp; Silva",html);
            Assert.Contains("data:image/",html);
            Assert.Equal(count,html.Split("data-fj=").Length-1);
        }
        HaidaiPublication.WriteIndex(root,sectors,shifts,FileName,published,false,root);
        var index = File.ReadAllText(Path.Combine(root, "main.html"));
        Assert.Contains("Lucas Aoki", index);
        Assert.Contains(HaidaiHtmlRenderer.Theme,index);
        HaidaiPublication.WriteIndex(root,sectors,shifts,FileName,[],true,root);
        Assert.Contains("青木", File.ReadAllText(Path.Combine(root,"main.html")));
        HaidaiPublication.WriteIndex(root,sectors,shifts,FileName,[],false,root);
    }
}
