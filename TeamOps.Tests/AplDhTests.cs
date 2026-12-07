using System.Text;
using Dapper;
using TeamOps.Core.Common;
using TeamOps.Data.Services;
using Xunit;

namespace TeamOps.Tests;

public class AplDhTests
{
    private static readonly DhOptions Options = new("", "dh.dat", "", "Rack", 18, new(8,35), new(20,35));

    private static string Line(string lot, string batch, int pads, bool done=true)
    {
        var fields = new string[29];
        fields[1]=lot;
        fields[7]=batch;
        fields[9]="2026/12/31";
        fields[10]="19:45:00";
        if (done)
        {
            fields[11]="2026/12/31";
            fields[12]="20:34:59";
            fields[16]="2027/1/1";
            fields[17]="01:10:00";
        }
        fields[13]="ヤマダ　タロウ";
        fields[18]="佐藤";
        fields[26]=pads.ToString();
        fields[27]="A,B";
        return string.Join(';',fields);
    }

    [Theory]
    [InlineData(932)]
    [InlineData(65001)]
    public void BatchAndShiftAreIndependentOfLotOrder(int encoding)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var input = new[] {Line("A","SH1",6),Line("B","SH1",9),Line("C","SH1",11),Line("D","SH2",8),Line("E","SH2",6)};
        var bytes = Encoding.GetEncoding(encoding).GetBytes(";;;;;;;バッチNO\n"+string.Join('\n',input.Reverse()));
        var lots = AplDhParser.Read(bytes);
        Assert.Equal(5,lots.Count);
        Assert.Equal(40,lots.Sum(l => l.Pads));
        Assert.Equal("ヤマダタロウ",DhLot.Key(lots[0].Fields[13]));
        var events = AplDhService.Events(lots,Options).ToList();
        Assert.Equal(2,events.Select(e=>e.Batch).Distinct().Count());
        Assert.Equal(4,events.Count);
        Assert.All(events,e=>Assert.Equal(new DateOnly(2026,12,31),e.Day));
        Assert.All(events,e=>Assert.Equal(e.Stage=="SHINSEKI" ? "Hirukin" : "Yakin",e.Shift));
        var night = new DateTime(2026,12,31,20,35,0);
        Assert.Equal("Yakin",Options.Operational(night).Shift);
        Assert.Equal("Yakin",Options.Operational(night.AddHours(12).AddSeconds(-1)).Shift);
        Assert.Equal("Hirukin",Options.Operational(night.AddHours(12)).Shift);
    }

    [Fact]
    public void ImportPreservesExistingRowsOnFailure()
    {
        using var db = new DatabaseTestContext();
        using var conn = db.Factory.CreateOpenConnection();
        var sector = conn.ExecuteScalar<int>("SELECT MIN(Id) FROM Sectors");
        var path = Path.GetTempFileName();
        try
        {
            void Import() => AplDhService.Import(db.Factory,sector,path,false);
            File.WriteAllText(path,Line("A","SH1",6,false),Encoding.UTF8);
            Import();
            File.WriteAllLines(path,Enumerable.Range(0,3000).Select(i=>Line(i.ToString(),"S"+i,6)).Append(Line("A","SH1",6)));
            Import();
            Import();
            AplDhService.Import(db.Factory,sector,path,true);
            File.WriteAllText(path,"broken");
            Assert.Throws<InvalidDataException>(Import);
            File.Delete(path);
            Assert.Throws<FileNotFoundException>(Import);
            Assert.Equal(3001,conn.ExecuteScalar<int>("SELECT COUNT(*) FROM AplDhLots"));
            Assert.NotNull(DhLot.Parse(conn.QuerySingle<string>("SELECT RawLine FROM AplDhLots WHERE Lot='A'")).Stamp(11));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void NightBreaksAndPartialDaysAreWeighted()
    {
        var start = new DateTime(2026,12,31,20,35,0);
        var end = start.AddHours(12);
        var pauses = new[] {(start.AddHours(4),start.AddHours(5))};
        var full = AttendanceMinutes.Calculate(start,end,null,null,pauses);
        var partial = AttendanceMinutes.Calculate(start,end,null,end.AddHours(-2),pauses);
        Assert.Equal(90.91,AttendanceMinutes.Percent(full.Worked+partial.Worked,full.Expected+partial.Expected));
        Assert.Equal(660,full.Worked);
        Assert.Equal(420,AttendanceMinutes.Calculate(start,end,start.AddHours(4.5),end,pauses).Worked);
        Assert.Equal(480,AttendanceMinutes.Calculate(start,end,start.AddHours(1),end.AddHours(-2),pauses).Worked);
        Assert.Equal(0,AttendanceMinutes.Calculate(start,end,end,start,pauses).Worked);
        Assert.Equal(50,AttendanceMinutes.Percent(full.Worked,2*full.Expected));
    }
}
