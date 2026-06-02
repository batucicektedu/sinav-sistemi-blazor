namespace SinavSistemi.Web.Models;

public class CourseSchedule
{
    public int Id { get; set; }
    public string CourseCode { get; set; } = string.Empty;
    public string CourseName { get; set; } = string.Empty;
    public string Section { get; set; } = string.Empty;
    public string Lecturer { get; set; } = string.Empty;
    public string Room { get; set; } = string.Empty;
    public int DayOfWeek { get; set; }
    public string DayLabel { get; set; } = string.Empty;
    public string StartTime { get; set; } = string.Empty;
    public string EndTime { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
