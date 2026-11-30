using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using RealState.Application.Entities;
using RealState.Application.Enums;

namespace RealState.Web.Areas.Hr.Controllers;

/// <summary>One parsed attendance-sheet row: the employee code and the day's check-in / check-out (either may be missing).</summary>
internal sealed record AttendanceSheetRow(int RowNumber, string Code, DateTime? Date, TimeSpan? In, TimeSpan? Out, string? Error);

/// <summary>
/// Reads the monthly attendance sheet (.xlsx or .csv) using the column letters from the salary settings
/// (code / check in / check out / optional date — e.g. A, B, C) and the configured 12- or 24-hour time format.
/// Header / title rows above the first data row are skipped automatically.
/// Cells may hold real Excel date/time values or text such as "17:30", "5:30 PM", "05:30 م" or "2026-11-01 09:05";
/// without a date column the date is taken from the check-in / check-out cells.
/// </summary>
internal static class AttendanceSheet
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly string[] DateFormats =
        { "yyyy-MM-dd", "yyyy/MM/dd", "yyyy-M-d", "yyyy/M/d", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "dd.MM.yyyy" };
    private static readonly string[] Time24 = { "H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss" };
    private static readonly string[] Time12 = { "h:mm tt", "hh:mm tt", "h:mm:ss tt", "hh:mm:ss tt", "h:mmtt", "hh:mmtt", "h tt" };

    public static (List<AttendanceSheetRow>? Rows, string? Error) Read(IFormFile? file, SalarySetting s)
    {
        if (file is null || file.Length == 0) return (null, "اختر ملف الحضور أولًا.");
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        List<List<object?>> table;
        try
        {
            if (ext is ".csv" or ".txt")
            {
                using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                table = ReadCsv(reader.ReadToEnd());
            }
            else if (ext == ".xlsx")
            {
                using var stream = file.OpenReadStream();
                using var wb = new XLWorkbook(stream);
                table = ReadXlsx(wb.Worksheets.First());
            }
            else return (null, "صيغة الملف غير مدعومة — استخدم Excel (.xlsx) أو CSV.");
        }
        catch
        {
            return (null, "تعذّر قراءة الملف. تأكد أنه Excel (.xlsx) أو CSV سليم.");
        }

        // Columns are Excel letters (A, B, … AA …) chosen in the salary settings; the table is 0-based from column A.
        int cCode = ColumnIndex(s.SheetCodeColumn), cIn = ColumnIndex(s.SheetCheckInColumn), cOut = ColumnIndex(s.SheetCheckOutColumn);
        int cDate = string.IsNullOrWhiteSpace(s.SheetDateColumn) ? -1 : ColumnIndex(s.SheetDateColumn);
        if (cCode < 0 || cIn < 0 || cOut < 0 || (!string.IsNullOrWhiteSpace(s.SheetDateColumn) && cDate < 0))
            return (null, "أعمدة الشيت غير محددة بشكل صحيح — راجع إعدادات الرواتب.");

        var rows = new List<AttendanceSheetRow>();
        var started = false;   // title / header rows above the first data row are skipped
        for (var i = 0; i < table.Count; i++)
        {
            var r = table[i];
            object? At(int c) => c >= 0 && c < r.Count ? r[c] : null;
            var code = Text(At(cCode));
            var inCell = At(cIn); var outCell = At(cOut);
            if (code.Length == 0 && Text(inCell).Length == 0 && Text(outCell).Length == 0) continue;   // blank row
            var rowNo = i + 1;
            var (inDate, inTime, inOk) = ParseMoment(inCell, s.SheetTimeFormat);
            var (outDate, outTime, outOk) = ParseMoment(outCell, s.SheetTimeFormat);
            DateTime? date = null;
            var dateOk = true;
            if (cDate >= 0) { date = ParseDate(At(cDate)); dateOk = date is not null; }
            date ??= inDate ?? outDate;

            // Before the first data row (a code + a readable time + a date), unreadable rows are headers / titles.
            var isData = code.Length > 0 && inOk && outOk && dateOk && (inTime ?? outTime) is not null && date is not null;
            if (!started) { if (!isData) continue; started = true; }

            if (code.Length == 0) { rows.Add(new(rowNo, code, null, null, null, "بدون كود")); continue; }
            if (!inOk || !outOk) { rows.Add(new(rowNo, code, null, null, null, "وقت غير مفهوم")); continue; }
            if (!dateOk) { rows.Add(new(rowNo, code, null, null, null, "تاريخ غير مفهوم")); continue; }
            if (date is null) { rows.Add(new(rowNo, code, null, null, null, "بدون تاريخ")); continue; }
            rows.Add(new(rowNo, code, date.Value.Date, inTime, outTime, null));
        }
        return (rows, null);
    }

    // ---------- column letters ----------

    /// <summary>The selectable sheet columns: A … Z, AA … AZ.</summary>
    public static IEnumerable<string> ColumnLetters()
    {
        for (var c = 'A'; c <= 'Z'; c++) yield return c.ToString();
        for (var c = 'A'; c <= 'Z'; c++) yield return "A" + c;
    }

    /// <summary>Excel column letters → 0-based index (A → 0, Z → 25, AA → 26); −1 when invalid.</summary>
    public static int ColumnIndex(string? letters)
    {
        var s = (letters ?? "").Trim().ToUpperInvariant();
        if (s.Length is 0 or > 3 || s.Any(ch => ch is < 'A' or > 'Z')) return -1;
        var n = 0;
        foreach (var ch in s) n = n * 26 + (ch - 'A' + 1);
        return n - 1;
    }

    // ---------- cell parsing ----------

    /// <summary>A check-in / check-out cell → (date if present, time if present, understood?). Empty = (null, null, true).</summary>
    private static (DateTime? Date, TimeSpan? Time, bool Ok) ParseMoment(object? v, AttendanceTimeFormat fmt)
    {
        switch (v)
        {
            case null: return (null, null, true);
            case DateTime dt:
                // Excel time-only cells come back on the 1899/1900 base date.
                return dt.Year < 1901 ? (null, dt.TimeOfDay, true) : (dt.Date, dt.TimeOfDay, true);
            case TimeSpan ts: return (null, Normalize(ts), true);
            case double d:
                if (d >= 0 && d < 1) return (null, TimeSpan.FromDays(d), true);
                try { var od = DateTime.FromOADate(d); return (od.Date, od.TimeOfDay, true); } catch { return (null, null, false); }
        }

        var s = Clean(v.ToString());
        if (s.Length == 0) return (null, null, true);
        var times = fmt == AttendanceTimeFormat.H12 ? Time12.Concat(Time24) : Time24.Concat(Time12);
        foreach (var t in times)
            if (DateTime.TryParseExact(s, t, Inv, DateTimeStyles.AllowWhiteSpaces, out var x)) return (null, x.TimeOfDay, true);
        foreach (var t in times)
            foreach (var df in DateFormats)
                if (DateTime.TryParseExact(s, df + " " + t, Inv, DateTimeStyles.AllowWhiteSpaces, out var x)) return (x.Date, x.TimeOfDay, true);
        return (null, null, false);
    }

    private static DateTime? ParseDate(object? v)
    {
        switch (v)
        {
            case DateTime dt: return dt.Date;
            case double d: try { return DateTime.FromOADate(d).Date; } catch { return null; }
        }
        var s = Clean(v?.ToString());
        if (s.Length == 0) return null;
        if (DateTime.TryParseExact(s, DateFormats, Inv, DateTimeStyles.AllowWhiteSpaces, out var x)) return x.Date;
        // A date-time text in the date column: keep the date part.
        var firstPart = s.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        return DateTime.TryParseExact(firstPart, DateFormats, Inv, DateTimeStyles.None, out x) ? x.Date : null;
    }

    private static TimeSpan Normalize(TimeSpan t) => t.Days > 0 ? t - TimeSpan.FromDays(t.Days) : t;

    /// <summary>Arabic-Indic digits → ASCII, ص / م → AM / PM, collapsed spaces.</summary>
    private static string Clean(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.Trim())
        {
            if (ch >= '٠' && ch <= '٩') sb.Append((char)('0' + (ch - '٠')));
            else if (ch >= '۰' && ch <= '۹') sb.Append((char)('0' + (ch - '۰')));
            else sb.Append(ch);
        }
        var r = sb.ToString().Replace("ص", "AM").Replace("م", "PM").Replace("am", "AM").Replace("pm", "PM");
        r = System.Text.RegularExpressions.Regex.Replace(r, @"\s+", " ");
        // "5:30PM" / "5:30 PM" both parse; make sure there's a space before AM/PM for the spaced formats.
        return System.Text.RegularExpressions.Regex.Replace(r, @"(\d)(AM|PM)", "$1 $2");
    }

    private static string Text(object? v) => v switch
    {
        null => string.Empty,
        double d => d.ToString(Inv),
        DateTime dt => dt.ToString("yyyy-MM-dd HH:mm", Inv),
        TimeSpan ts => ts.ToString(@"hh\:mm", Inv),
        _ => (v.ToString() ?? string.Empty).Trim()
    };


    // ---------- readers ----------

    private static List<List<object?>> ReadXlsx(IXLWorksheet ws)
    {
        var used = ws.RangeUsed();
        var table = new List<List<object?>>();
        if (used is null) return table;
        int lastCol = used.LastColumn().ColumnNumber(), lastRow = used.LastRow().RowNumber();
        for (var r = 1; r <= lastRow; r++)
        {
            var row = new List<object?>(lastCol);
            for (var c = 1; c <= lastCol; c++)
            {
                var v = ws.Cell(r, c).Value;
                row.Add(v.Type switch
                {
                    XLDataType.Blank => null,
                    XLDataType.Number => v.GetNumber(),
                    XLDataType.DateTime => v.GetDateTime(),
                    XLDataType.TimeSpan => v.GetTimeSpan(),
                    XLDataType.Boolean => v.GetBoolean().ToString(),
                    _ => v.ToString(Inv)
                });
            }
            table.Add(row);
        }
        return table;
    }

    /// <summary>CSV with quoted fields; the delimiter (comma / semicolon / tab) is detected from the first line.</summary>
    private static List<List<object?>> ReadCsv(string text)
    {
        var firstLine = text.Split('\n')[0];
        var delim = new[] { ',', ';', '\t' }.OrderByDescending(d => firstLine.Count(ch => ch == d)).First();
        var table = new List<List<object?>>();
        var row = new List<object?>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; } else quoted = false; }
                else field.Append(ch);
            }
            else if (ch == '"') quoted = true;
            else if (ch == delim) { row.Add(field.ToString()); field.Clear(); }
            else if (ch == '\r') { }
            else if (ch == '\n') { row.Add(field.ToString()); field.Clear(); table.Add(row); row = new(); }
            else field.Append(ch);
        }
        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); table.Add(row); }
        return table;
    }
}
