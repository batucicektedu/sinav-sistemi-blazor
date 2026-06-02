using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SinavSistemi.Web.Data;
using SinavSistemi.Web.Models;

namespace SinavSistemi.Web.Services;

public record ImportResult(bool Success, string Message, int Count = 0, List<string>? Warnings = null);

public class ExcelImportService
{
    private const int MaxRows = 50_000;
    private readonly IDbContextFactory<AppDbContext> _factory;

    public ExcelImportService(IDbContextFactory<AppDbContext> factory) => _factory = factory;

    // ─── Helpers ──────────────────────────────────────────────────────────────

    private static List<string[]> ReadSheetRows(Stream stream, int sheetIndex = 0)
    {
        using var wb = new XLWorkbook(stream);
        if (wb.Worksheets.Count <= sheetIndex) return new();
        var ws = wb.Worksheet(sheetIndex + 1); // ClosedXML 1-based
        return ExtractRows(ws);
    }

    private static List<(string Name, List<string[]> Rows)> ReadAllSheets(Stream stream)
    {
        using var wb = new XLWorkbook(stream);
        var list = new List<(string, List<string[]>)>();
        foreach (var ws in wb.Worksheets)
        {
            list.Add((ws.Name, ExtractRows(ws)));
        }
        return list;
    }

    private static List<string[]> ExtractRows(IXLWorksheet ws)
    {
        var rows = new List<string[]>();
        var lastCol = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
        if (lastCol == 0) return rows;

        foreach (var row in ws.RowsUsed())
        {
            var values = new string[lastCol];
            for (int c = 1; c <= lastCol; c++)
            {
                var cell = row.Cell(c);
                if (cell.IsEmpty()) { values[c - 1] = ""; continue; }
                values[c - 1] = cell.DataType == XLDataType.DateTime
                    ? FormatDate(cell.GetDateTime())
                    : cell.GetFormattedString();
            }
            rows.Add(values);
        }
        return rows;
    }

    private static string FormatDate(DateTime d) => $"{d.Day}/{d.Month}/{d.Year}";

    // ─── Students ─────────────────────────────────────────────────────────────

    public async Task<ImportResult> ImportStudentsAsync(Stream stream, CancellationToken ct = default)
    {
        var data = ReadSheetRows(stream);
        if (data.Count > MaxRows) return new(false, $"Maksimum {MaxRows} satir yuklenebilir.");

        // Basliklari bul
        int headerIdx = -1;
        var col = new Dictionary<string, int>();
        for (int i = 0; i < Math.Min(data.Count, 10); i++)
        {
            var row = data[i].Select(c => c.ToLowerInvariant().Trim()).ToArray();
            if (!row.Any(c => c.Contains("öğrenci") || c.Contains("ogrenci"))) continue;

            headerIdx = i;
            for (int j = 0; j < row.Length; j++)
            {
                var cell = row[j];
                if (Regex.IsMatch(cell, @"öğrenci\s*no|ogrenci\s*no")) col["studentId"] = j;
                if (Regex.IsMatch(cell, @"öğrenci\s*ad|ogrenci\s*ad|ad\s*soyad|adı\s*soyadı")) col["studentName"] = j;
                if (cell.Contains("ders") && (cell.Contains("kod") || cell.Contains("kodu"))) col["courseCode"] = j;
                if (cell.Contains("ders") && (cell.Contains("ad") || cell.Contains("isim")) && !cell.Contains("kod")) col["courseName"] = j;
                if (Regex.IsMatch(cell, @"kayı?t\s*drm|kayı?t\s*durumu") || (cell == "durum" && !cell.Contains("akd"))) col["status"] = j;
                if (cell == "kalan") col["kalan"] = j;
            }
            break;
        }

        if (headerIdx == -1 || !col.ContainsKey("studentId") || !col.ContainsKey("courseCode"))
            return new(false, "Gerekli sutunlar bulunamadi (Ogrenci no. ve Ders Kodu).");

        var skipStatus = new HashSet<string> { "w", "çekildi", "withdrawn", "iptal" };
        var courseMap = new Dictionary<string, (string Id, string Code, string Name)>();
        var studentMap = new Dictionary<string, (string Id, string Name, List<string> Courses)>();
        var codeRegex = new Regex(@"[A-Za-z]{2,5}\s\d{3,4}[A-Za-z]?", RegexOptions.Compiled);
        var codeShape = new Regex(@"^[A-Z0-9 ]{3,20}$", RegexOptions.Compiled);

        for (int i = headerIdx + 1; i < data.Count; i++)
        {
            var row = data[i];
            string Get(string k) => col.TryGetValue(k, out var idx) && idx < row.Length ? row[idx] : "";

            var status = Get("status").ToLowerInvariant().Trim();
            var kalanS = Get("kalan").Trim();
            if (skipStatus.Contains(status)) continue;
            if (int.TryParse(kalanS, out var kalan) && kalan == -1) continue;

            var studentId = Get("studentId").Trim();
            var studentName = Get("studentName").Trim();
            var rawCode = Get("courseCode").Trim();
            var courseName = Get("courseName").Trim();
            if (string.IsNullOrEmpty(studentId) || string.IsNullOrEmpty(rawCode)) continue;

            var match = codeRegex.Match(rawCode);
            var courseCode = match.Success
                ? match.Value.ToUpperInvariant()
                : rawCode.Split('(')[0].Trim().ToUpperInvariant();
            if (!codeShape.IsMatch(courseCode)) continue;

            var courseId = courseCode.Replace(" ", "");
            if (!courseMap.ContainsKey(courseId))
                courseMap[courseId] = (courseId, courseCode, string.IsNullOrEmpty(courseName) ? courseCode : courseName);

            if (!studentMap.ContainsKey(studentId))
                studentMap[studentId] = (studentId, studentName, new List<string>());

            if (!studentMap[studentId].Courses.Contains(courseId))
                studentMap[studentId].Courses.Add(courseId);
        }

        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Course id collision cozumu: ayni code'lu mevcut course varsa onun id'sini kullan
        var courseIdMap = new Dictionary<string, string>();
        foreach (var c in courseMap.Values)
        {
            var existing = await db.Courses.FirstOrDefaultAsync(x => x.Id == c.Id, ct)
                        ?? await db.Courses.FirstOrDefaultAsync(x => x.Code == c.Code, ct);
            if (existing is not null)
            {
                existing.Name = c.Name;
                courseIdMap[c.Id] = existing.Id;
            }
            else
            {
                db.Courses.Add(new Course { Id = c.Id, Code = c.Code, Name = c.Name });
                courseIdMap[c.Id] = c.Id;
            }
        }
        await db.SaveChangesAsync(ct);

        foreach (var s in studentMap.Values)
        {
            var existing = await db.Students.FirstOrDefaultAsync(x => x.Id == s.Id, ct);
            if (existing is null) db.Students.Add(new Student { Id = s.Id, Name = s.Name });
            else existing.Name = s.Name;

            var oldLinks = db.StudentCourses.Where(sc => sc.StudentId == s.Id);
            db.StudentCourses.RemoveRange(oldLinks);

            var resolved = s.Courses
                .Select(cid => courseIdMap.TryGetValue(cid, out var id) ? id : null)
                .Where(x => x is not null)
                .Distinct()
                .ToList();
            foreach (var cid in resolved)
                db.StudentCourses.Add(new StudentCourse { StudentId = s.Id, CourseId = cid! });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new(true, $"{studentMap.Count} ogrenci ve {courseMap.Count} ders yuklendi.", studentMap.Count);
    }

    // ─── Classrooms ───────────────────────────────────────────────────────────

    public async Task<ImportResult> ImportClassroomsAsync(Stream stream, CancellationToken ct = default)
    {
        var data = ReadSheetRows(stream);
        if (data.Count > MaxRows) return new(false, $"Maksimum {MaxRows} satir yuklenebilir.");

        var headerKeywords = new HashSet<string> { "blok", "lab", "kapasite", "kapasıte", "derslik" };
        var map = new Dictionary<string, (string Id, string Name, int Capacity)>();
        var capRegex = new Regex(@"\d+", RegexOptions.Compiled);

        foreach (var row in data)
        {
            for (int i = 0; i + 1 < row.Length; i += 2)
            {
                var nameRaw = row[i].Trim();
                var capRaw = row[i + 1].Trim();
                if (string.IsNullOrEmpty(nameRaw) || string.IsNullOrEmpty(capRaw)) continue;
                if (headerKeywords.Contains(nameRaw.ToLowerInvariant())) continue;
                if (Regex.IsMatch(nameRaw, @"^\d+$")) continue;

                var m = capRegex.Match(capRaw);
                if (!m.Success) continue;
                if (!int.TryParse(m.Value, out var capacity) || capacity <= 0 || capacity > 2000) continue;

                var id = Regex.Replace(nameRaw, @"\s+", "").ToUpperInvariant();
                map[id] = (id, nameRaw, capacity);
            }
        }

        if (map.Count == 0) return new(false, "Derslik bulunamadi. Excel formatini kontrol edin.");

        await using var db = await _factory.CreateDbContextAsync(ct);
        foreach (var c in map.Values)
        {
            var existing = await db.Classrooms.FirstOrDefaultAsync(x => x.Id == c.Id, ct);
            if (existing is null) db.Classrooms.Add(new Classroom { Id = c.Id, Name = c.Name, Capacity = c.Capacity });
            else { existing.Name = c.Name; existing.Capacity = c.Capacity; }
        }
        await db.SaveChangesAsync(ct);

        return new(true, $"{map.Count} derslik yuklendi.", map.Count);
    }

    // ─── Curriculum ───────────────────────────────────────────────────────────

    public async Task<ImportResult> ImportCurriculumAsync(Stream stream, CancellationToken ct = default)
    {
        var sheets = ReadAllSheets(stream);
        var curriculum = new Dictionary<string, int>(); // courseId (no space) -> semester
        var courseRegex = new Regex(@"[A-Z]{2,5}\s\d{3,4}[A-Z]?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        var semHeaderRegex = new Regex(@"(\d+)\.?\s*yarıyıl", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        var semAltRegex = new Regex(@"(yarıyıl|semester)\s*(\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        List<string> ExtractCourses(string text)
        {
            if (string.IsNullOrEmpty(text)) return new();
            return courseRegex.Matches(text)
                .Select(m => Regex.Replace(m.Value.ToUpperInvariant().Trim(), @"\s+", " "))
                .ToList();
        }

        foreach (var (name, rows) in sheets)
        {
            var isService = name.ToLowerInvariant().Contains("servis");

            if (isService)
            {
                var semesterCols = new Dictionary<int, int>(); // col -> semester
                int headerRow = -1;
                for (int r = 0; r < rows.Count; r++)
                {
                    var found = false;
                    for (int c = 0; c < rows[r].Length; c++)
                    {
                        var m = semHeaderRegex.Match(rows[r][c]?.ToLowerInvariant().Trim() ?? "");
                        if (m.Success)
                        {
                            semesterCols[c] = int.Parse(m.Groups[1].Value);
                            found = true;
                        }
                    }
                    if (found) { headerRow = r; break; }
                }

                if (headerRow == -1) continue;

                for (int r = headerRow + 1; r < rows.Count; r++)
                {
                    foreach (var (colIdx, sem) in semesterCols)
                    {
                        if (colIdx >= rows[r].Length) continue;
                        foreach (var code in ExtractCourses(rows[r][colIdx]))
                        {
                            var cid = code.Replace(" ", "");
                            if (!curriculum.TryGetValue(cid, out var existing) || sem < existing)
                                curriculum[cid] = sem;
                        }
                    }
                }
            }
            else
            {
                var activeByCol = new Dictionary<int, int>();
                foreach (var row in rows)
                {
                    for (int c = 0; c < row.Length; c++)
                    {
                        var lower = (row[c] ?? "").ToLowerInvariant().Trim();
                        var m1 = semAltRegex.Match(lower);
                        var m2 = semHeaderRegex.Match(lower);
                        if (m2.Success) activeByCol[c] = int.Parse(m2.Groups[1].Value);
                        else if (m1.Success) activeByCol[c] = int.Parse(m1.Groups[2].Value);
                    }
                    for (int c = 0; c < row.Length; c++)
                    {
                        var courses = ExtractCourses(row[c]);
                        if (courses.Count == 0) continue;
                        int? sem = null;
                        for (int i = c; i >= 0; i--)
                        {
                            if (activeByCol.TryGetValue(i, out var s)) { sem = s; break; }
                        }
                        if (sem is null) continue;
                        foreach (var code in courses)
                        {
                            var cid = code.Replace(" ", "");
                            if (!curriculum.TryGetValue(cid, out var existing) || sem.Value < existing)
                                curriculum[cid] = sem.Value;
                        }
                    }
                }
            }
        }

        var entries = curriculum.Where(kv => kv.Value >= 1 && kv.Value <= 12).ToList();
        if (entries.Count == 0)
            return new(false, "Mufredat Excel'inde gecerli ders bulunamadi. \"yariyil\" basliklari ve \"XXXX 999\" formati gerekli.");

        await using var db = await _factory.CreateDbContextAsync(ct);
        int applied = 0, orphan = 0;
        foreach (var (normalizedId, semester) in entries)
        {
            var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == normalizedId, ct);
            if (course is null)
            {
                var codeWithSpace = Regex.Replace(normalizedId, @"([A-Z]+)(\d+)", "$1 $2");
                course = await db.Courses.FirstOrDefaultAsync(c => c.Code == normalizedId || c.Code == codeWithSpace, ct);
            }

            string courseId;
            if (course is not null)
            {
                courseId = course.Id;
            }
            else
            {
                var codeWithSpace = Regex.Replace(normalizedId, @"([A-Z]+)(\d+)", "$1 $2");
                db.Courses.Add(new Course { Id = normalizedId, Code = codeWithSpace, Name = codeWithSpace });
                courseId = normalizedId;
                orphan++;
            }

            var curr = await db.Curricula.FirstOrDefaultAsync(c => c.CourseId == courseId, ct);
            if (curr is null) db.Curricula.Add(new Curriculum { CourseId = courseId, Semester = semester });
            else curr.Semester = semester;
            applied++;
        }
        await db.SaveChangesAsync(ct);

        var msg = $"{applied} ders mufredati yuklendi.";
        if (orphan > 0) msg += $" ({orphan} yeni ders placeholder olarak olusturuldu.)";
        return new(true, msg, applied);
    }

    // ─── Exams ────────────────────────────────────────────────────────────────

    public async Task<ImportResult> ImportExamsAsync(Stream stream, CancellationToken ct = default)
    {
        var data = ReadSheetRows(stream);
        if (data.Count > MaxRows) return new(false, $"Maksimum {MaxRows} satir yuklenebilir.");

        int headerIdx = -1;
        var col = new Dictionary<string, int>();
        for (int i = 0; i < Math.Min(data.Count, 5); i++)
        {
            var row = data[i].Select(c => c.ToLowerInvariant().Trim()).ToArray();
            if (!row.Any(c => c.Contains("tarih") || c.Contains("saat"))) continue;
            headerIdx = i;
            for (int j = 0; j < row.Length; j++)
            {
                var cell = row[j];
                if (cell.Contains("tarih")) col["date"] = j;
                if (cell.Contains("saat")) col["time"] = j;
                if (cell.Contains("kod")) col["code"] = j;
                if (cell.Contains("ders") && cell.Contains("ad")) col["name"] = j;
                if ((cell.Contains("derslik") || cell.Contains("sinif") || cell.Contains("sınıf"))
                    && !cell.Contains("sayı") && !cell.Contains("sayi")) col["rooms"] = j;
            }
            break;
        }
        if (headerIdx == -1) return new(false, "Baslik satiri bulunamadi.");
        if (!col.ContainsKey("date") || !col.ContainsKey("time") || !col.ContainsKey("code"))
            return new(false, "Tarih/saat/kod sutunlari bulunamadi.");

        static string? ParseDate(string raw)
        {
            var m = Regex.Match(raw.Trim(), @"(\d{1,2})[.\-/](\d{1,2})[.\-/](\d{4})");
            if (!m.Success) return null;
            return $"{m.Groups[3].Value}-{m.Groups[2].Value.PadLeft(2, '0')}-{m.Groups[1].Value.PadLeft(2, '0')}";
        }
        static (string Start, string End)? ParseTime(string raw)
        {
            var m = Regex.Match(raw.Trim(), @"(\d{1,2}:\d{2})\s*-\s*(\d{1,2}:\d{2})");
            if (!m.Success) return null;
            return (m.Groups[1].Value.PadLeft(5, '0'), m.Groups[2].Value.PadLeft(5, '0'));
        }

        var examCodeRegex = new Regex(@"[A-Z]{2,5} \d{3,4}[A-Z]?", RegexOptions.Compiled);
        var roomSplitRegex = new Regex(@"\s*[,/]\s*|\s+-\s+", RegexOptions.Compiled);

        int imported = 0;
        var missingRooms = new HashSet<string>();

        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        for (int i = headerIdx + 1; i < data.Count; i++)
        {
            var row = data[i];
            string Get(string k) => col.TryGetValue(k, out var idx) && idx < row.Length ? row[idx] : "";

            var date = ParseDate(Get("date"));
            var time = ParseTime(Get("time"));
            var rawCode = Get("code").Trim();
            var courseName = col.ContainsKey("name") ? Get("name").Trim() : "";
            if (date is null || time is null || string.IsNullOrEmpty(rawCode)) continue;

            var cm = examCodeRegex.Match(rawCode.ToUpperInvariant());
            var courseCode = cm.Success ? cm.Value : rawCode.ToUpperInvariant();
            var courseId = courseCode.Replace(" ", "");

            var course = await db.Courses.FirstOrDefaultAsync(c => c.Code == courseCode, ct);
            if (course is null)
            {
                course = new Course { Id = courseId, Code = courseCode, Name = string.IsNullOrEmpty(courseName) ? courseCode : courseName };
                db.Courses.Add(course);
                await db.SaveChangesAsync(ct);
            }

            var examId = $"e{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}{i}";
            db.Exams.Add(new Exam
            {
                Id = examId,
                CourseId = course.Id,
                Date = date,
                StartTime = time.Value.Start,
                EndTime = time.Value.End,
            });

            var roomsRaw = col.ContainsKey("rooms") ? Get("rooms") : "";
            var roomIds = roomSplitRegex.Split(roomsRaw)
                .Select(r => Regex.Replace(r.Trim(), @"\s+", "").ToUpperInvariant())
                .Where(r => !string.IsNullOrEmpty(r))
                .Distinct()
                .ToList();

            foreach (var rid in roomIds)
            {
                var room = await db.Classrooms.FirstOrDefaultAsync(c => c.Id == rid, ct);
                if (room is null) { missingRooms.Add(rid); continue; }
                db.ExamClassrooms.Add(new ExamClassroom { ExamId = examId, ClassroomId = rid });
            }

            await db.SaveChangesAsync(ct);
            imported++;
        }
        await tx.CommitAsync(ct);

        var warnings = missingRooms.Count > 0
            ? new List<string> { $"{missingRooms.Count} derslik bulunamadi: {string.Join(", ", missingRooms.Take(10))}{(missingRooms.Count > 10 ? "..." : "")}" }
            : null;

        return new(true, $"{imported} sinav yuklendi.", imported, warnings);
    }

    // ─── Schedules ────────────────────────────────────────────────────────────

    public async Task<ImportResult> ImportSchedulesAsync(Stream stream, CancellationToken ct = default)
    {
        var data = ReadSheetRows(stream);
        if (data.Count > MaxRows) return new(false, $"Maksimum {MaxRows} satir yuklenebilir.");

        var dayMap = new Dictionary<string, int>
        {
            ["mo"] = 1, ["tu"] = 2, ["we"] = 3, ["th"] = 4, ["fr"] = 5, ["sa"] = 6, ["su"] = 0,
        };

        int headerIdx = -1;
        var col = new Dictionary<string, int>();
        for (int i = 0; i < Math.Min(data.Count, 10); i++)
        {
            var row = data[i].Select(c => Regex.Replace(c.ToLowerInvariant().Trim(), @"\s+", "")).ToArray();
            var hasSchedule = row.Any(c => c is "schedule" or "program" or "dersprogrami" or "dersprogramı");
            if (!hasSchedule) continue;
            headerIdx = i;
            for (int j = 0; j < row.Length; j++)
            {
                var cell = row[j];
                if (cell is "course_code" or "courscode" or "coursecode" or "derskodu") col["courseCode"] = j;
                if (cell is "course_name" or "coursename" or "dersadi" or "dersadı") col["courseName"] = j;
                if (cell is "section" or "seksion" or "bolum") col["section"] = j;
                if (cell is "lecturer" or "ogretimuyesi" or "öğretimüyesi") col["lecturer"] = j;
                if (cell is "room" or "derslik") col["room"] = j;
                if (cell is "schedule" or "program" or "dersprogrami" or "dersprogramı") col["schedule"] = j;
            }
            break;
        }

        if (headerIdx == -1 || !col.ContainsKey("schedule") || !col.ContainsKey("courseCode"))
            return new(false, "Baslik satiri bulunamadi. En az 'course_code' ve 'schedule' gerekli.");

        static (int H, int M)? ParseHM(string s)
        {
            var m = Regex.Match(s, @"^(\d{1,2})(?::(\d{2}))?$");
            if (!m.Success) return null;
            var h = int.Parse(m.Groups[1].Value);
            var mm = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
            if (h < 0 || h > 24 || mm < 0 || mm > 59) return null;
            return (h, mm);
        }

        var sessionRegex = new Regex(@"(Mo|Tu|We|Th|Fr|Sa|Su)\s*(\d{1,2}(?::\d{2})?)\s*-\s*(\d{1,2}(?::\d{2})?)",
                                     RegexOptions.Compiled | RegexOptions.IgnoreCase);
        var codeRegex = new Regex(@"[A-Za-z]{2,5}\s?\d{3,4}[A-Za-z]?", RegexOptions.Compiled);

        var schedules = new List<CourseSchedule>();
        for (int i = headerIdx + 1; i < data.Count; i++)
        {
            var row = data[i];
            string Get(string k) => col.TryGetValue(k, out var idx) && idx < row.Length ? row[idx] : "";

            var rawCode = Get("courseCode").Trim();
            var scheduleStr = Get("schedule").Trim();
            if (string.IsNullOrEmpty(rawCode) || string.IsNullOrEmpty(scheduleStr)) continue;

            var courseName = Get("courseName").Trim();
            var section = Get("section").Trim();
            var lecturer = Get("lecturer").Trim();
            var room = Get("room").Trim();

            var cm = codeRegex.Match(rawCode);
            var courseCode = cm.Success
                ? Regex.Replace(cm.Value.ToUpperInvariant(), @"([A-Z]+)(\d)", "$1 $2")
                : rawCode.ToUpperInvariant();

            foreach (Match m in sessionRegex.Matches(scheduleStr))
            {
                var dayAbbr = m.Groups[1].Value.ToLowerInvariant();
                if (!dayMap.TryGetValue(dayAbbr, out var dayOfWeek)) continue;
                var s = ParseHM(m.Groups[2].Value);
                var e = ParseHM(m.Groups[3].Value);
                if (s is null || e is null) continue;
                if (s.Value.H * 60 + s.Value.M >= e.Value.H * 60 + e.Value.M) continue;

                schedules.Add(new CourseSchedule
                {
                    CourseCode = courseCode,
                    CourseName = string.IsNullOrEmpty(courseName) ? courseCode : courseName,
                    Section = section,
                    Lecturer = lecturer,
                    Room = room,
                    DayOfWeek = dayOfWeek,
                    DayLabel = char.ToUpperInvariant(m.Groups[1].Value[0]) + char.ToLowerInvariant(m.Groups[1].Value[1]).ToString(),
                    StartTime = $"{s.Value.H:D2}:{s.Value.M:D2}",
                    EndTime = $"{e.Value.H:D2}:{e.Value.M:D2}",
                });
            }
        }

        if (schedules.Count == 0) return new(false, "Gecerli ders programi satiri bulunamadi.");

        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.CourseSchedules.RemoveRange(db.CourseSchedules);
        await db.SaveChangesAsync(ct);
        db.CourseSchedules.AddRange(schedules);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new(true, $"{schedules.Count} ders programi kaydi yuklendi.", schedules.Count);
    }
}
