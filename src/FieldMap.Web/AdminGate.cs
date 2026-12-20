using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace FieldMap.Web;

/// <summary>
/// The Manage page's password (WebOptions.AdminCode), separate from the access code phones use. Signing in sets a
/// SameSite=Strict HttpOnly cookie derived from the password, so changing the password signs everyone out and other
/// sites can't send the cookie. Repeated wrong passwords from one address are slowed down.
/// </summary>
public sealed class AdminGate
{
    public const string CookieName = "fm_admin";
    private const int MaxFailures = 6;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private readonly string? _code;
    private readonly string? _token;
    private readonly ConcurrentDictionary<string, (int Count, DateTime Since)> _failures = new();

    public AdminGate(WebOptions options)
    {
        _code = string.IsNullOrWhiteSpace(options.AdminCode) ? null : options.AdminCode.Trim();
        if (_code != null)
            _token = Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(_code), Encoding.UTF8.GetBytes("fieldmap-web-admin-v1")))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public bool Enabled => _code != null;

    public bool IsAdmin(HttpContext http) =>
        Enabled && http.Request.Cookies.TryGetValue(CookieName, out var c) && FixedEquals(c, _token!);

    public static bool IsProtectedPath(PathString path) =>
        path.StartsWithSegments("/api/admin") && !path.StartsWithSegments("/api/admin/login") && !path.StartsWithSegments("/api/admin/status");

    public string? TryLogin(HttpContext http, string? code)
    {
        if (!Enabled)
            return "The Manage page is turned off on this server: set AdminCode in /etc/fieldmap-web/appsettings.json and restart it.";
        var ip = http.Connection.RemoteIpAddress?.ToString() ?? "?";
        var now = DateTime.UtcNow;
        if (_failures.TryGetValue(ip, out var f) && now - f.Since < Window && f.Count >= MaxFailures)
            return "Too many wrong passwords. Wait 15 minutes and try again.";
        if (code != null && FixedEquals(code.Trim(), _code!))
        {
            _failures.TryRemove(ip, out _);
            http.Response.Cookies.Append(CookieName, _token!, new CookieOptions
            {
                HttpOnly = true,
                Secure = http.Request.IsHttps,
                SameSite = SameSiteMode.Strict,
                MaxAge = TimeSpan.FromHours(12),
                Path = "/",
                IsEssential = true
            });
            return null;
        }
        _failures.AddOrUpdate(ip, _ => (1, now), (_, old) => now - old.Since > Window ? (1, now) : (old.Count + 1, old.Since));
        return "That password isn't right.";
    }

    public static void Logout(HttpContext http) => http.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/" });

    private static bool FixedEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(a)), SHA256.HashData(Encoding.UTF8.GetBytes(b)));
}
