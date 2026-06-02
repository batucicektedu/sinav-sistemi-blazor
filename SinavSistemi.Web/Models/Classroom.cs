namespace SinavSistemi.Web.Models;

public class Classroom
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Capacity { get; set; }

    public ICollection<ExamClassroom> Exams { get; set; } = new List<ExamClassroom>();
}
