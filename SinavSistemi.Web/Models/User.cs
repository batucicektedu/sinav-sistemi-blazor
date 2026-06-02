namespace SinavSistemi.Web.Models;

public class User
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string Role { get; set; } = "admin";
    public string? Dept { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
