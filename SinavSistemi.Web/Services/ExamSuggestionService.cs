using Microsoft.EntityFrameworkCore;
using SinavSistemi.Web.Data;

namespace SinavSistemi.Web.Services;

public record ExamSuggestion(string Date, string StartTime, string EndTime, int DayOfWeek);

public enum DayType { Both, Weekday, Weekend }

public record SuggestionParams
{
    public required string CourseId { get; init; }
    public int DurationMin { get; init; } = 120;
    public DateTime? BaseDate { get; init; }
    public DayType DayType { get; init; } = DayType.Both;
    public string WeekdayStart { get; init; } = "09:00";
    public string WeekdayEnd { get; init; } = "18:00";
    public string WeekendStart { get; init; } = "10:00";
    public string WeekendEnd { get; init; } = "17:00";
    public int HorizonDays { get; init; } = 90;
    public int MaxResults { get; init; } = 50;
    public int StepMin { get; init; } = 30;
}

// Node src/utils/suggestExamTime.js portu.
// Cakisma kurali: (a) ayni ders ayni gun ustuste, (b) bu dersin ogrencileriyle baska
// bir dersin sinavinda ogrenci kesisimi.
public class ExamSuggestionService
{
    private readonly IDbContextFactory<AppDbContext> _factory;

    public ExamSuggestionService(IDbContextFactory<AppDbContext> factory) => _factory = factory;

    private static int? TimeToMinutes(string hhmm)
    {
        var parts = hhmm.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var h) || !int.TryParse(parts[1], out var m))
            return null;
        return h * 60 + m;
    }

    private static string MinToTime(int m) => $"{m / 60:D2}:{m % 60:D2}";

    private static bool Overlaps(string s1, string e1, string s2, string e2)
    {
        var a1 = TimeToMinutes(s1); var b1 = TimeToMinutes(e1);
        var a2 = TimeToMinutes(s2); var b2 = TimeToMinutes(e2);
        if (a1 is null || b1 is null || a2 is null || b2 is null) return false;
        return a1 < b2 && a2 < b1;
    }

    public async Task<List<ExamSuggestion>> GenerateAsync(SuggestionParams p, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(p.CourseId) || p.DurationMin <= 0) return new();

        var wdStart = TimeToMinutes(p.WeekdayStart);
        var wdEnd = TimeToMinutes(p.WeekdayEnd);
        var weStart = TimeToMinutes(p.WeekendStart);
        var weEnd = TimeToMinutes(p.WeekendEnd);

        await using var db = await _factory.CreateDbContextAsync(ct);

        var exams = await db.Exams
            .Select(e => new { e.Date, e.CourseId, e.StartTime, e.EndTime })
            .ToListAsync(ct);
        var enrollments = await db.StudentCourses
            .Select(sc => new { sc.StudentId, sc.CourseId })
            .ToListAsync(ct);

        var enrolledStudentIds = enrollments
            .Where(sc => sc.CourseId == p.CourseId)
            .Select(sc => sc.StudentId)
            .ToHashSet();

        var examsByDate = exams.GroupBy(e => e.Date)
            .ToDictionary(g => g.Key, g => g.ToList());

        var studentsByCourseId = enrollments
            .GroupBy(sc => sc.CourseId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.StudentId).ToHashSet());

        var baseDate = (p.BaseDate ?? DateTime.Today).Date;
        var results = new List<ExamSuggestion>();

        for (int d = 0; d < p.HorizonDays && results.Count < p.MaxResults; d++)
        {
            var date = baseDate.AddDays(d);
            var iso = date.ToString("yyyy-MM-dd");
            var dow = (int)date.DayOfWeek; // 0=Pazar..6=Cumartesi
            var isWeekend = dow == 0 || dow == 6;

            if (p.DayType == DayType.Weekday && isWeekend) continue;
            if (p.DayType == DayType.Weekend && !isWeekend) continue;

            var rangeStart = isWeekend ? weStart : wdStart;
            var rangeEnd = isWeekend ? weEnd : wdEnd;
            if (rangeStart is null || rangeEnd is null || rangeEnd <= rangeStart) continue;

            var dayExams = examsByDate.GetValueOrDefault(iso) ?? new();

            for (int slot = rangeStart.Value; slot + p.DurationMin <= rangeEnd.Value; slot += p.StepMin)
            {
                var sStart = MinToTime(slot);
                var sEnd = MinToTime(slot + p.DurationMin);

                var conflict = false;
                foreach (var e in dayExams)
                {
                    if (!Overlaps(sStart, sEnd, e.StartTime, e.EndTime)) continue;
                    if (e.CourseId == p.CourseId) { conflict = true; break; }
                    if (!studentsByCourseId.TryGetValue(e.CourseId, out var others)) continue;
                    if (enrolledStudentIds.Overlaps(others)) { conflict = true; break; }
                }
                if (conflict) continue;

                results.Add(new ExamSuggestion(iso, sStart, sEnd, dow));
                if (results.Count >= p.MaxResults) break;
            }
        }

        return results;
    }
}
