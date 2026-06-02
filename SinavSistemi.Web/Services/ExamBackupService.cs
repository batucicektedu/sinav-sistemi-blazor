using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SinavSistemi.Web.Auth;
using SinavSistemi.Web.Data;

namespace SinavSistemi.Web.Services;

public class ExamBackupService
{
    private static readonly string[] GunIsimleri =
        { "Pazar", "Pazartesi", "Sali", "Carsamba", "Persembe", "Cuma", "Cumartesi" };

    // Frontend excelExport.js ile hizali — bolum bazli renk paleti
    private static readonly string[] EngineeringPrefixes = { "CMPE", "IE", "EE", "CE", "SENG", "ME" };
    private static readonly (string Bg, string Text)[] DeptColors =
    {
        ("E0E7FF", "3730A3"), ("D1FAE5", "065F46"), ("FEF3C7", "92400E"), ("FFE4E6", "9F1239"),
        ("E0F2FE", "075985"), ("F3E8FF", "6B21A8"), ("CCFBF1", "134E4A"), ("FFEDD5", "9A3412"),
        ("FCE7F3", "9D174D"), ("CFFAFE", "155E75"), ("ECFCCB", "3F6212"), ("FAE8FF", "86198F"),
    };
    private static readonly (string Bg, string Text) NonEngColor = ("F1F5F9", "334155");

    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly ILogger<ExamBackupService> _logger;

    public string BackupDir { get; }

    public ExamBackupService(
        IDbContextFactory<AppDbContext> factory,
        IHostEnvironment env,
        ILogger<ExamBackupService> logger)
    {
        _factory = factory;
        _logger = logger;
        BackupDir = Path.Combine(env.ContentRootPath, "backups");
    }

    public string LatestPath => Path.Combine(BackupDir, "exams-latest.xlsx");

    private static string TodayLocal() => DateTime.Now.ToString("yyyy-MM-dd");

    public string DailyPath(string? date = null) =>
        Path.Combine(BackupDir, $"exams-{date ?? TodayLocal()}.xlsx");

    // ─── Workbook olustur (renkli, frontend export ile ayni sutun duzeni) ───────
    private async Task<(XLWorkbook Workbook, int ExamCount)> BuildWorkbookAsync(CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);

        var exams = await db.Exams
            .Include(e => e.Classrooms)
            .OrderBy(e => e.Date).ThenBy(e => e.StartTime)
            .ToListAsync(ct);
        var courseMap = await db.Courses.ToDictionaryAsync(c => c.Id, ct);
        var classroomMap = await db.Classrooms.ToDictionaryAsync(c => c.Id, ct);
        var studentCountByCourse = await db.StudentCourses
            .GroupBy(sc => sc.CourseId)
            .Select(g => new { CourseId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CourseId, x => x.Count, ct);

        // Muhendislik prefix'leri icin renk ata
        var engPrefixesInUse = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var exam in exams)
        {
            var code = courseMap.GetValueOrDefault(exam.CourseId)?.Code ?? exam.CourseId;
            var prefix = DeptUtil.GetDeptPrefix(code);
            if (EngineeringPrefixes.Contains(prefix)) engPrefixesInUse.Add(prefix);
        }
        var deptColorMap = new Dictionary<string, (string Bg, string Text)>();
        var idx = 0;
        foreach (var prefix in engPrefixesInUse)
        {
            deptColorMap[prefix] = DeptColors[idx % DeptColors.Length];
            idx++;
        }

        var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Sinav Programi");

        string[] headers = { "Tarih", "Gun", "Saat", "Ders Kodu", "Derslik", "Derslik Sayisi", "Ogrenci Sayisi" };
        double[] widths = { 14, 12, 14, 14, 25, 14, 16 };
        for (int c = 0; c < headers.Length; c++)
        {
            var cell = ws.Cell(1, c + 1);
            cell.Value = headers[c];
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1E293B");
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Font.FontSize = 11;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            ws.Column(c + 1).Width = widths[c];
        }
        ws.Row(1).Height = 24;

        int r = 2;
        foreach (var exam in exams)
        {
            var course = courseMap.GetValueOrDefault(exam.CourseId);
            var code = course?.Code ?? exam.CourseId;

            var parts = exam.Date.Split('-');
            var tarih = parts.Length == 3 ? $"{parts[2]}.{parts[1]}.{parts[0]}" : exam.Date;
            var gun = DateTime.TryParse(exam.Date, out var dt) ? GunIsimleri[(int)dt.DayOfWeek] : "";
            var saat = $"{exam.StartTime}-{exam.EndTime}";

            var roomIds = exam.Classrooms.Select(ec => ec.ClassroomId).ToList();
            var derslik = string.Join(", ", roomIds.Select(id => classroomMap.GetValueOrDefault(id)?.Name ?? id));

            ws.Cell(r, 1).Value = tarih;
            ws.Cell(r, 2).Value = gun;
            ws.Cell(r, 3).Value = saat;
            ws.Cell(r, 4).Value = code;
            ws.Cell(r, 5).Value = derslik;
            ws.Cell(r, 6).Value = roomIds.Count;
            ws.Cell(r, 7).Value = studentCountByCourse.GetValueOrDefault(exam.CourseId, 0);

            var color = deptColorMap.TryGetValue(DeptUtil.GetDeptPrefix(code), out var dc) ? dc : NonEngColor;
            var rowRange = ws.Range(r, 1, r, 7);
            rowRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#" + color.Bg);
            rowRange.Style.Font.FontColor = XLColor.FromHtml("#" + color.Text);
            rowRange.Style.Font.FontSize = 10;
            rowRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            r++;
        }

        if (exams.Count > 0)
        {
            ws.Range(1, 1, exams.Count + 1, 7).SetAutoFilter();
        }

        return (wb, exams.Count);
    }

    public async Task<int> GenerateBackupAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(BackupDir);
        var (wb, examCount) = await BuildWorkbookAsync(ct);
        using (wb)
        {
            wb.SaveAs(LatestPath);
            wb.SaveAs(DailyPath());
        }
        return examCount;
    }

    // Fire-and-forget — mutasyon sonrasi cagrilir, response'u etkilemez
    public void TriggerBackup(string reason = "unknown")
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var count = await GenerateBackupAsync();
                _logger.LogInformation("[backup] {Reason}: {Count} sinav yazildi", reason, count);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[backup] {Reason} hatasi", reason);
            }
        });
    }
}
