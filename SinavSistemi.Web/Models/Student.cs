namespace SinavSistemi.Web.Models;

public class Student
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    public ICollection<StudentCourse> Courses { get; set; } = new List<StudentCourse>();
}
