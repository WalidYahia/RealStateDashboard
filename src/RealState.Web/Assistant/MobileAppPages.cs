using RealState.Web.Navigation;

namespace RealState.Web.Assistant;

/// <summary>
/// A page of the mobile app's menu, as the app sends it with a question. <see cref="Web"/>: the website pages it replaces
/// (e.g. <c>/Inventory/Products</c>), empty for a page only the app has. <see cref="WebNote"/>: what still has to be done on
/// the website for this page (null = the app does it all).
/// </summary>
public sealed record MobileAppPageDto(string? Id, string? Title, string? Section, string? Hint, List<string>? Web, string? WebNote);

/// <summary>
/// The pages the user has in the mobile app they are asking from. The app itself says which pages it has (this version, this
/// user), so a page added to the app is known here without a server change. A page in this list is linked inside the app
/// (<c>app:{id}</c>); every other page gets its website link.
/// </summary>
public sealed class MobileAppPages
{
    public const string Scheme = "app:";

    public sealed record Page(string Id, string Title, string Section, string Hint, IReadOnlyList<string> Web, string? WebNote)
    {
        public string Url => Scheme + Id;
        public AssistantLink Link => new(Title, Url, Section);
    }

    public IReadOnlyList<Page> Pages { get; }

    private MobileAppPages(IReadOnlyList<Page> pages) => Pages = pages;

    /// <summary>Null when the request isn't from an app that sends its pages (the website, or an older app).</summary>
    public static MobileAppPages? From(IEnumerable<MobileAppPageDto?>? sent)
    {
        var pages = (sent ?? Enumerable.Empty<MobileAppPageDto?>())
            .Where(p => p is not null && IsId(p.Id) && !string.IsNullOrWhiteSpace(p.Title))
            .Take(200)
            .Select(p => new Page(p!.Id!, Text(p.Title), Text(p.Section), Text(p.Hint),
                (p.Web ?? new()).Where(w => !string.IsNullOrWhiteSpace(w)).Take(10).Select(Normalize).ToList(),
                string.IsNullOrWhiteSpace(p.WebNote) ? null : Text(p.WebNote)))
            .DistinctBy(p => p.Id).ToList();
        return pages.Count == 0 ? null : new MobileAppPages(pages);
    }

    /// <summary>The app page that replaces this website page, if the app has it.</summary>
    public Page? For(NavPage p)
    {
        var query = p.Query is null ? "" : "?" + string.Join("&", p.Query.Select(q => $"{q.Key}={q.Value}"));
        return Find(Path(p.Area, p.Controller, p.Action) + query);
    }

    /// <summary>The app page where this quick action («＋ إذن استلام») is done: the page itself or its controller's list.</summary>
    public Page? For(NavAction a) => Find(Path(a.Area, a.Controller, a.Action)) ?? Find(Path(a.Area, a.Controller, "Index"));

    private Page? Find(string path) { var n = Normalize(path); return Pages.FirstOrDefault(p => p.Web.Contains(n)); }

    private static string Path(string? area, string controller, string action) =>
        (string.IsNullOrEmpty(area) ? "" : "/" + area) + "/" + controller + "/" + action;

    private static string Normalize(string url)
    {
        var parts = url.Trim().ToLowerInvariant().Split('?', 2);
        var path = parts[0].TrimEnd('/');
        if (path.EndsWith("/index")) path = path[..^"/index".Length];
        return parts.Length == 2 && parts[1].Length > 0 ? path + "?" + parts[1] : path;
    }

    // Ids go inside Markdown links, texts inside tool results: keep both to one short plain line.
    private static bool IsId(string? id) =>
        id is { Length: > 0 and <= 120 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '/' or '.');

    private static string Text(string? s)
    {
        s = string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length > 120 ? s[..120] : s;
    }
}
