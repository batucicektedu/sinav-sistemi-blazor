namespace SinavSistemi.Web.Models;

public class LoginAttempt
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string Ip { get; set; } = string.Empty;
    public bool Success { get; set; } = false;
    public DateTime AttemptedAt { get; set; } = DateTime.UtcNow;
}
