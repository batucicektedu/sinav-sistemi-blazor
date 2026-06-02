using Microsoft.EntityFrameworkCore;
using SinavSistemi.Web.Data;
using SinavSistemi.Web.Models;

namespace SinavSistemi.Web.Auth;

public record LoginResult(bool Success, string? Error, User? User, bool Locked = false);

public class AuthService
{
    private const int MaxFailsPerWindow = 10;
    private static readonly TimeSpan LockWindow = TimeSpan.FromMinutes(15);
    // Dummy hash, timing saldirisina karsi (kullanici bulunamadiginda da bcrypt cycle harca).
    private const string DummyHash = "$2a$12$dummyhashfortimingattack000000000000000000000000000000";

    private readonly AppDbContext _db;

    public AuthService(AppDbContext db) => _db = db;

    public async Task<LoginResult> LoginAsync(string username, string password, string ip, CancellationToken ct = default)
    {
        var since = DateTime.UtcNow - LockWindow;
        var recentFails = await _db.LoginAttempts
            .CountAsync(a => a.Username == username && !a.Success && a.AttemptedAt >= since, ct);

        if (recentFails >= MaxFailsPerWindow)
        {
            return new LoginResult(false, "Hesap geçici olarak kilitlendi. 15 dakika sonra tekrar deneyin.", null, Locked: true);
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Username == username, ct);

        if (user is null)
        {
            // Timing saldirisini engellemek icin bcrypt cycle harca
            BCrypt.Net.BCrypt.Verify(password, DummyHash);
            _db.LoginAttempts.Add(new LoginAttempt { Username = username, Ip = ip, Success = false });
            await _db.SaveChangesAsync(ct);
            return new LoginResult(false, "Kullanıcı adı veya şifre hatalı.", null);
        }

        var valid = BCrypt.Net.BCrypt.Verify(password, user.Password);
        _db.LoginAttempts.Add(new LoginAttempt { Username = username, Ip = ip, Success = valid });
        await _db.SaveChangesAsync(ct);

        if (!valid) return new LoginResult(false, "Kullanıcı adı veya şifre hatalı.", null);

        return new LoginResult(true, null, user);
    }

    public async Task<(bool ok, string? error)> ChangePasswordAsync(int userId, string currentPassword, string newPassword, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(newPassword) || newPassword.Length < 8)
            return (false, "Yeni şifre en az 8 karakter olmalı.");

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return (false, "Kullanıcı bulunamadı.");

        if (!BCrypt.Net.BCrypt.Verify(currentPassword, user.Password))
            return (false, "Mevcut şifre hatalı.");

        user.Password = BCrypt.Net.BCrypt.HashPassword(newPassword, workFactor: 12);
        await _db.SaveChangesAsync(ct);
        return (true, null);
    }

    public static string HashPassword(string password) =>
        BCrypt.Net.BCrypt.HashPassword(password, workFactor: 12);
}
