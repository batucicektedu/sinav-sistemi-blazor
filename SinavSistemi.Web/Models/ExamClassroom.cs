namespace SinavSistemi.Web.Models;

public class ExamClassroom
{
    public string ExamId { get; set; } = string.Empty;
    public string ClassroomId { get; set; } = string.Empty;

    public Exam Exam { get; set; } = null!;
    public Classroom Classroom { get; set; } = null!;
}
