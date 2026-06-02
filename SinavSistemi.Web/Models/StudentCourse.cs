namespace SinavSistemi.Web.Models;

public class StudentCourse
{
    public string StudentId { get; set; } = string.Empty;
    public string CourseId { get; set; } = string.Empty;

    public Student Student { get; set; } = null!;
    public Course Course { get; set; } = null!;
}
