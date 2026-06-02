namespace SinavSistemi.Web.Models;

public class Curriculum
{
    public string CourseId { get; set; } = string.Empty;
    public int Semester { get; set; }

    public Course Course { get; set; } = null!;
}
