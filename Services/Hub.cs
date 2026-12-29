namespace Turn_One_Link.Services;

/// <summary>
/// The Turn One Hub this build talks to. Release builds use the public one; Debug builds use the dev server,
/// so work on Link never writes into real accounts. API_URL and SITE_URL override both.
/// </summary>
public static class Hub
{
#if DEBUG
    public const string DefaultApiUrl = "https://backend.t1f1.com/api";
    private const string DefaultSiteUrl = "https://dev.turnonehub.com";
#else
    public const string DefaultApiUrl = "https://backend.turnonehub.com/api";
    private const string DefaultSiteUrl = "https://turnonehub.com";
#endif

    public static string SiteUrl =>
        (Environment.GetEnvironmentVariable("SITE_URL") is { Length: > 0 } url ? url : DefaultSiteUrl).TrimEnd('/');

    public static Uri SessionPage(string sessionId) => new($"{SiteUrl}/simracing/sessions/{sessionId}");

    public static Uri SessionsPage => new($"{SiteUrl}/simracing/sessions");

    public static Uri DownloadPage => new($"{SiteUrl}/download");

    public static Uri Discord => new("https://discord.gg/rFWq3F6C8t");

    public static Uri SignUpPage => new($"{SiteUrl}/auth/signup");
}
