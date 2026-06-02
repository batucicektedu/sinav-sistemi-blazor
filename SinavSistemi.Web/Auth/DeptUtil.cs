using System.Security.Claims;
using System.Text.RegularExpressions;

namespace SinavSistemi.Web.Auth;

public static class DeptUtil
{
    private static readonly Regex PrefixRegex = new(@"^[A-Za-z]+", RegexOptions.Compiled);

    public static string GetDeptPrefix(string? code)
    {
        if (string.IsNullOrEmpty(code)) return string.Empty;
        var match = PrefixRegex.Match(code);
        return match.Success ? match.Value.ToUpperInvariant() : code.ToUpperInvariant();
    }

    public static bool CanEditCourseByDept(ClaimsPrincipal? user, string courseCode)
    {
        if (user?.Identity?.IsAuthenticated != true) return false;
        var role = user.FindFirstValue(ClaimTypes.Role);
        if (role == "admin") return true;
        if (role == "dept_editor")
        {
            var dept = user.FindFirstValue("dept");
            return !string.IsNullOrEmpty(dept) && GetDeptPrefix(courseCode) == dept;
        }
        return false;
    }
}
