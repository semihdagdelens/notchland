using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Notchland;

/// CSV, TSV ve JSON arasında tablo dönüşümü. JSON tarafı nesne listesidir: ilk satır başlık, her satır bir nesne.
static class TableData
{
    public static void Convert(string source, FileFormat format, string destination)
    {
        var rows = Read(source);
        if (rows.Count == 0 || rows[0].Count == 0) throw new ConversionException("Tablo boş");
        string output = format switch
        {
            FileFormat.Csv => Delimited(rows, ','),
            FileFormat.Tsv => Delimited(rows, '\t'),
            FileFormat.Json => Json(rows),
            _ => throw new ConversionException($"{format.Title()} yazılamıyor"),
        };
        // CSV'de BOM: Excel onsuz UTF-8'i Latin-1 sanar ve Türkçe harfler bozulur.
        File.WriteAllText(destination, output, new UTF8Encoding(format == FileFormat.Csv));
    }

    // MARK: - Okuma

    static List<List<string>> Read(string source)
    {
        var text = FormatConverter.ReadText(source);
        switch (Path.GetExtension(source).ToLowerInvariant())
        {
            case ".json": return FromJson(text);
            case ".tsv": return Parse(text, '\t');
            default:
                // Türkçe Excel CSV'yi noktalı virgülle yazar; ilk satırda hangisi çoksa o ayraçtır.
                var first = text.Split('\n')[0];
                char sep = first.Count(c => c == ';') > first.Count(c => c == ',') ? ';' : ',';
                return Parse(text, sep);
        }
    }

    /// RFC 4180: tırnak içindeki ayraç ve satır sonu alanın parçasıdır, "" tek tırnaktır.
    static List<List<string>> Parse(string text, char separator)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else field.Append(c);
            }
            else if (c == '"' && field.Length == 0) inQuotes = true;
            else if (c == separator) { row.Add(field.ToString()); field.Clear(); }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(field.ToString()); field.Clear();
                rows.Add(row); row = new List<string>();
            }
            else field.Append(c);
        }
        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); rows.Add(row); }
        return rows.Where(r => !(r.Count == 1 && r[0].Length == 0)).ToList();
    }

    /// Nesne listesi: anahtarlar ilk görüldükleri sırayla sütun olur. Dizi listesi olduğu gibi satırdır.
    static List<List<string>> FromJson(string text)
    {
        JsonElement root;
        try { root = JsonDocument.Parse(text).RootElement; }
        catch { throw new ConversionException("JSON okunamadı"); }
        List<JsonElement> list;
        if (root.ValueKind == JsonValueKind.Array) list = root.EnumerateArray().ToList();
        else if (root.ValueKind == JsonValueKind.Object)
        {
            // Tek nesne veya {"veri": [...]} gibi tek listeli sarmalayıcı.
            var arrays = root.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Array).ToList();
            list = arrays.Count == 1 ? arrays[0].Value.EnumerateArray().ToList() : new() { root };
        }
        else throw new ConversionException("JSON bir tablo değil");

        if (list.All(e => e.ValueKind == JsonValueKind.Array))
            return list.Select(e => e.EnumerateArray().Select(Cell).ToList()).ToList();

        var keys = new List<string>();
        foreach (var item in list.Where(e => e.ValueKind == JsonValueKind.Object))
            foreach (var p in item.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal))
                if (!keys.Contains(p)) keys.Add(p);
        if (keys.Count == 0) throw new ConversionException("JSON bir tablo değil");
        var rows = new List<List<string>> { keys };
        foreach (var item in list)
            rows.Add(keys.Select(k => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(k, out var v) ? Cell(v) : "").ToList());
        return rows;
    }

    static string Cell(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString() ?? "",
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Number => v.GetRawText(),
        // İç içe nesne tek hücreye JSON metni olarak girer.
        _ => v.GetRawText(),
    };

    // MARK: - Yazma

    static string Delimited(List<List<string>> rows, char sep) =>
        string.Join("\n", rows.Select(r => string.Join(sep, r.Select(f =>
            f.Contains(sep) || f.Contains('"') || f.Contains('\n') || f.Contains('\r') ? "\"" + f.Replace("\"", "\"\"") + "\"" : f)))) + "\n";

    static readonly JsonSerializerOptions Literal = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// Elle yazılır ki sütun sırası korunsun. Sayıya benzeyen hücreler sayı olur; baştaki sıfır
    /// (posta kodu, telefon) metin kalır.
    static string Json(List<List<string>> rows)
    {
        var header = rows[0].Select((h, i) => h.Length == 0 ? $"sütun{i + 1}" : h).ToList();
        var objects = rows.Skip(1).Select(row =>
            "  {" + string.Join(",", header.Select((key, i) =>
                $"\n    {JsonSerializer.Serialize(key, Literal)}: {Typed(i < row.Count ? row[i] : "")}")) + "\n  }");
        return "[\n" + string.Join(",\n", objects) + "\n]\n";
    }

    static string Typed(string v)
    {
        if (v is "true" or "false") return v;
        bool leadingZero = v.Length > 1 && v.StartsWith('0') && !v.StartsWith("0.");
        if (!leadingZero && long.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)) return n.ToString(CultureInfo.InvariantCulture);
        if (!leadingZero && v.Contains('.') && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d.ToString("R", CultureInfo.InvariantCulture);
        return JsonSerializer.Serialize(v, Literal);
    }
}
