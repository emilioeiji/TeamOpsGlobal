using System.Globalization;
using System.Text;

namespace TeamOps.Data.Services;

public sealed record DhLot(string Batch, string Lot, string Pass, int Pads, string[] Fields, string RawLine)
{
    public DateTime? Stamp(int column)
    {
        var date = Fields[column].Trim();
        var time = Fields[column + 1].Trim();
        if (date.Length == 0 || time.Length == 0) return null;
        if (DateTime.TryParseExact(date + " " + time, "yyyy/M/d HH:mm:ss",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp)) return stamp;
        throw new InvalidDataException($"Data inválida / 日時エラー · {Lot} · {column}");
    }

    public static DhLot Parse(string line)
    {
        var fields = line.Split(';');
        if (fields.Length < 29 || string.IsNullOrWhiteSpace(fields[1]) || string.IsNullOrWhiteSpace(fields[7])
            || !int.TryParse(fields[26], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pads) || pads < 0)
            throw new InvalidDataException("Registro DH inválido / DHデータ不正");
        var row = new DhLot(fields[7].Trim().ToUpperInvariant(), fields[1].Trim().ToUpperInvariant(),
            fields[6].Trim(), pads, fields, line);
        foreach (var index in DateColumns) _ = row.Stamp(index);
        return row;
    }

    public static readonly int[] DateColumns = [9, 11, 14, 16, 20, 23];
    public static string Key(string value) => string.Concat(value.Normalize(NormalizationForm.FormKC)
        .Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
}

public static class AplDhParser
{
    public static IReadOnlyList<DhLot> Read(byte[] bytes)
    {
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            text = Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(bytes);
        }
        var rows = new Dictionary<(string, string, string), DhLot>();
        using var reader = new StringReader(text.TrimStart((char)0xfeff));
        var number = 0;
        while (reader.ReadLine() is { } line)
        {
            number++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            var columns = line.Split(';');
            if (rows.Count == 0 && columns.Length > 7 && DhLot.Key(columns[7]) is "バッチNO" or "BATCH" or "BATCHNUMBER") continue;
            DhLot row;
            try { row = DhLot.Parse(line); }
            catch (InvalidDataException ex) { throw new InvalidDataException($"Linha / 行 {number} · {ex.Message}", ex); }
            var key = (row.Batch, row.Lot, row.Pass);
            rows[key] = rows.TryGetValue(key, out var old) ? Merge(old, row) : row;
        }
        if (rows.Count == 0) throw new InvalidDataException("Arquivo vazio / データなし");
        return rows.Values.ToArray();
    }

    internal static DhLot Merge(DhLot old, DhLot current)
    {
        if (old.RawLine == current.RawLine) return current;
        var values = current.Fields.ToArray();
        for (var i = 0; i < 29; i++)
            if (string.IsNullOrWhiteSpace(values[i])) values[i] = old.Fields[i];
        foreach (var index in DhLot.DateColumns)
        {
            if (current.Stamp(index) != null || old.Stamp(index) == null) continue;
            values[index] = old.Fields[index];
            values[index+1] = old.Fields[index+1];
        }
        return DhLot.Parse(string.Join(';', values));
    }
}
