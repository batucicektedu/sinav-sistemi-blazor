using Microsoft.EntityFrameworkCore;
using SinavSistemi.Web.Models;

namespace SinavSistemi.Web.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<Classroom> Classrooms => Set<Classroom>();
    public DbSet<Student> Students => Set<Student>();
    public DbSet<StudentCourse> StudentCourses => Set<StudentCourse>();
    public DbSet<Curriculum> Curricula => Set<Curriculum>();
    public DbSet<Exam> Exams => Set<Exam>();
    public DbSet<ExamClassroom> ExamClassrooms => Set<ExamClassroom>();
    public DbSet<LoginAttempt> LoginAttempts => Set<LoginAttempt>();
    public DbSet<CourseSchedule> CourseSchedules => Set<CourseSchedule>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(b =>
        {
            b.HasIndex(u => u.Username).IsUnique();
            b.Property(u => u.Role).HasDefaultValue("admin");
            b.Property(u => u.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
        });

        modelBuilder.Entity<Course>(b =>
        {
            b.HasIndex(c => c.Code).IsUnique();
        });

        modelBuilder.Entity<StudentCourse>(b =>
        {
            b.HasKey(sc => new { sc.StudentId, sc.CourseId });
            b.HasOne(sc => sc.Student)
             .WithMany(s => s.Courses)
             .HasForeignKey(sc => sc.StudentId)
             .OnDelete(DeleteBehavior.Cascade);
            b.HasOne(sc => sc.Course)
             .WithMany(c => c.Students)
             .HasForeignKey(sc => sc.CourseId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Curriculum>(b =>
        {
            b.HasKey(c => c.CourseId);
            b.HasOne(c => c.Course)
             .WithOne(c => c.Curriculum)
             .HasForeignKey<Curriculum>(c => c.CourseId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Exam>(b =>
        {
            b.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
            b.HasOne(e => e.Course)
             .WithMany(c => c.Exams)
             .HasForeignKey(e => e.CourseId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ExamClassroom>(b =>
        {
            b.HasKey(ec => new { ec.ExamId, ec.ClassroomId });
            b.HasOne(ec => ec.Exam)
             .WithMany(e => e.Classrooms)
             .HasForeignKey(ec => ec.ExamId)
             .OnDelete(DeleteBehavior.Cascade);
            b.HasOne(ec => ec.Classroom)
             .WithMany(c => c.Exams)
             .HasForeignKey(ec => ec.ClassroomId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LoginAttempt>(b =>
        {
            b.Property(l => l.Success).HasDefaultValue(false);
            b.Property(l => l.AttemptedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
        });

        modelBuilder.Entity<CourseSchedule>(b =>
        {
            b.HasIndex(cs => cs.CourseCode);
            b.HasIndex(cs => new { cs.DayOfWeek, cs.StartTime });
            b.Property(cs => cs.Section).HasDefaultValue("");
            b.Property(cs => cs.Lecturer).HasDefaultValue("");
            b.Property(cs => cs.Room).HasDefaultValue("");
            b.Property(cs => cs.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
        });

        base.OnModelCreating(modelBuilder);
    }
}
