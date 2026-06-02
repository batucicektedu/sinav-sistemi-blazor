namespace SinavSistemi.Web.Models;

public class Course
{
    public string Id { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    public ICollection<Exam> Exams { get; set; } = new List<Exam>();
    public ICollection<StudentCourse> Students { get; set; } = new List<StudentCourse>();
    public Curriculum? Curriculum { get; set; }
}
