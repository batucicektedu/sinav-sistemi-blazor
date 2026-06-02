using Microsoft.EntityFrameworkCore;
using SinavSistemi.Web.Data;
using SinavSistemi.Web.Models;

namespace SinavSistemi.Web.Auth;

public static class DbSeeder
{
    /// <summary>
    /// Kullanicilar tablosu bossa ilk admin'i olusturur.
    /// Sifre: appsettings'de "InitialAdmin:Password", yoksa "admin123" (sadece ilk acilista, sonra mutlaka degistirin).
    /// </summary>
    public static async Task SeedAdminAsync(AppDbContext db, IConfiguration config)
    {
        if (await db.Users.AnyAsync()) return;

        var username = config["InitialAdmin:Username"] ?? "admin";
        var password = config["InitialAdmin:Password"] ?? "admin123";

        db.Users.Add(new User
        {
            Username = username,
            Password = AuthService.HashPassword(password),
            Role = "admin",
        });
        await db.SaveChangesAsync();
    }
}
