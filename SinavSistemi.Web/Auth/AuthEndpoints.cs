using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace SinavSistemi.Web.Auth;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/auth");

        group.MapPost("/login", async (
            HttpContext ctx,
            AuthService auth,
            string? ReturnUrl) =>
        {
            var form = await ctx.Request.ReadFormAsync();
            var username = form["Username"].ToString().Trim();
            var password = form["Password"].ToString();
            var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "";

            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                return Results.Redirect(BuildLoginRedirect(ReturnUrl, "Kullanıcı adı ve şifre zorunlu."));
            }

            var result = await auth.LoginAsync(username, password, ip, ctx.RequestAborted);

            if (!result.Success || result.User is null)
            {
                return Results.Redirect(BuildLoginRedirect(ReturnUrl, result.Error ?? "Giriş başarısız."));
            }

            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, result.User.Id.ToString()),
                new(ClaimTypes.Name, result.User.Username),
                new(ClaimTypes.Role, result.User.Role),
            };
            if (!string.IsNullOrEmpty(result.User.Dept))
            {
                claims.Add(new Claim("dept", result.User.Dept));
            }

            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            var principal = new ClaimsPrincipal(identity);
            await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);

            var redirect = !string.IsNullOrEmpty(ReturnUrl) && Uri.IsWellFormedUriString(ReturnUrl, UriKind.Relative)
                ? ReturnUrl!
                : "/";
            return Results.Redirect(redirect);
        }).DisableAntiforgery(); // antiforgery'yi formda manuel embed ettik

        group.MapPost("/logout", async (HttpContext ctx) =>
        {
            await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Redirect("/login");
        });

        return routes;
    }

    private static string BuildLoginRedirect(string? returnUrl, string error)
    {
        var sb = new System.Text.StringBuilder("/login?error=");
        sb.Append(Uri.EscapeDataString(error));
        if (!string.IsNullOrEmpty(returnUrl))
        {
            sb.Append("&returnUrl=").Append(Uri.EscapeDataString(returnUrl));
        }
        return sb.ToString();
    }
}
