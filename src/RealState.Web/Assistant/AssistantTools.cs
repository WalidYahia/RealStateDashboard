using System.Security.Claims;
using System.Text.Json;
using RealState.Application.Assistant;
using RealState.Web.Navigation;

namespace RealState.Web.Assistant;

/// <summary>
/// What a tool may know about the caller: their principal (permissions, tenant), the navigation they can see, and — when they
/// ask from the mobile app — the pages they have in it.
/// </summary>
public sealed record AssistantContext(ClaimsPrincipal User, AuthorizedNavigation Navigation, MobileAppPages? App = null);

/// <summary>
/// A link the assistant offers the user (rendered as a button by the web / mobile client): a website address, or
/// <c>app:{id}</c> for a page inside the mobile app. <see cref="OnlyIfCited"/>: never offered unless the reply points to it.
/// </summary>
public sealed record AssistantLink(string Title, string Url, string? Module = null)
{
    [System.Text.Json.Serialization.JsonIgnore] public bool OnlyIfCited { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public bool InApp => Url.StartsWith(MobileAppPages.Scheme, StringComparison.Ordinal);
}

/// <summary>
/// A tool the model may call. Tools are read-only guides: they never create, change or post anything, and every result
/// is limited to what the calling user may see. To add one: implement this and register it in Program.cs.
/// </summary>
public interface IAssistantTool
{
    ChatToolDefinition Definition { get; }

    /// <summary>Runs the call. Links in <see cref="AssistantToolResult.Links"/> are shown to the user as buttons.</summary>
    Task<AssistantToolResult> RunAsync(JsonElement args, AssistantContext ctx, CancellationToken ct);
}

public sealed record AssistantToolResult(object Data, IReadOnlyList<AssistantLink>? Links = null);

internal static class ToolArgs
{
    public static string? Str(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static JsonElement Schema(string json) => JsonDocument.Parse(json).RootElement.Clone();
}

/// <summary>Finds pages and quick actions in the app that the user can open, with their links.</summary>
public sealed class FindPagesTool : IAssistantTool
{
    public ChatToolDefinition Definition { get; } = new("find_app_pages",
        "Search the Syncro ERP app for pages and quick actions the current user is allowed to open, and get their links. " +
        "Use it whenever you point the user to a screen. Query in Arabic or English (e.g. «فاتورة مبيعات», «سند صرف», «ميزان المراجعة»). " +
        "Results also say when a matching page exists but the user lacks permission for it.",
        ToolArgs.Schema("""{"type":"object","properties":{"query":{"type":"string","description":"What the user wants to do or the screen name."}},"required":["query"]}"""));

    public Task<AssistantToolResult> RunAsync(JsonElement args, AssistantContext ctx, CancellationToken ct)
    {
        var q = TextMatch.Normalize(ToolArgs.Str(args, "query") ?? "");
        var nav = ctx.Navigation;
        if (ctx.App is not null) return Task.FromResult(ForApp(q, nav, ctx.App));
        var moduleTitles = NavigationCatalog.Modules.ToDictionary(m => m.Key, m => m.Title);

        var pages = nav.Pages
            .Select(p => (p, score: TextMatch.Score(q, p.Title) * 2 + TextMatch.Score(q, p.Description) + TextMatch.Score(q, p.ModuleTitle) / 2))
            .Where(x => x.score > 0).OrderByDescending(x => x.score).Take(6)
            .Select(x => new
            {
                kind = "page", title = x.p.Title, description = x.p.Description, module = x.p.ModuleTitle,
                url = x.p.CanOpen ? x.p.Url : null, comingSoon = x.p.Soon
            }).ToList();
        var actions = nav.Actions
            .Select(a => (a, score: TextMatch.Score(q, a.Title) * 2))
            .Where(x => x.score > 0).OrderByDescending(x => x.score).Take(4)
            .Select(x => new { kind = "new", title = "＋ " + x.a.Title, description = "إنشاء جديد", module = moduleTitles.GetValueOrDefault(x.a.ModuleKey, ""), url = (string?)x.a.Url, comingSoon = false })
            .ToList();

        // Pages that match but the user can't see: name them (no link) so the assistant can say whom to ask.
        var visible = nav.Pages.Select(p => p.Key).ToHashSet();
        var locked = NavigationCatalog.Pages
            .Where(p => !visible.Contains(p.Key) && !p.Soon && TextMatch.Score(q, p.Title) * 2 + TextMatch.Score(q, p.Description) > 0)
            .Take(3).Select(p => p.Title).ToList();

        var results = actions.Concat(pages).ToList();
        var links = results.Where(r => r.url is not null).Take(4)
            .Select(r => new AssistantLink(r.title, r.url!, r.module)).ToList();
        return Task.FromResult(new AssistantToolResult(new
        {
            results,
            notPermitted = locked,
            hint = results.Count == 0 && locked.Count == 0 ? "No page matched; try other words or call list_my_modules." : null
        }, links));
    }

    private sealed record AppResult(int Score, string Where, string Title, string Description, string Section, string? Url, string? OnWebsiteOnly, string? WebsiteUrl);

    /// <summary>
    /// The search for a user of the mobile app: a page the app has is returned once, with its in-app link only; the website
    /// link is given only for what the app doesn't have (the whole page, or the part named in «onWebsiteOnly»).
    /// </summary>
    private static AssistantToolResult ForApp(string q, AuthorizedNavigation nav, MobileAppPages app)
    {
        var found = new List<AppResult>();
        void Add(MobileAppPages.Page p, int score, string description, string? webUrl)
        {
            if (score <= 0) return;
            var i = found.FindIndex(r => r.Url == p.Url);
            var item = new AppResult(score, "app", p.Title, description, p.Section, p.Url, p.WebNote, p.WebNote is null ? null : webUrl);
            if (i < 0) found.Add(item);
            else found[i] = (score > found[i].Score ? item : found[i]) with { WebsiteUrl = item.WebsiteUrl ?? found[i].WebsiteUrl };
        }

        foreach (var p in app.Pages)
            Add(p, TextMatch.Score(q, p.Title) * 2 + TextMatch.Score(q, p.Hint) + TextMatch.Score(q, p.Section) / 2, p.Hint, null);

        var defs = NavigationCatalog.Pages.ToDictionary(p => p.Key);
        foreach (var p in nav.Pages)
        {
            var score = TextMatch.Score(q, p.Title) * 2 + TextMatch.Score(q, p.Description) + TextMatch.Score(q, p.ModuleTitle) / 2;
            if (score <= 0) continue;
            if (app.For(defs[p.Key]) is { } inApp) Add(inApp, score, p.Description, p.CanOpen ? p.Url : null);
            else found.Add(new AppResult(score, "website", p.Title, p.Soon ? "قريبًا" : p.Description, p.ModuleTitle, p.CanOpen ? p.Url : null, null, null));
        }
        var actionDefs = NavigationCatalog.Actions.ToDictionary(a => a.Key);
        foreach (var a in nav.Actions)
        {
            var score = TextMatch.Score(q, a.Title) * 2;
            if (score <= 0) continue;
            if (app.For(actionDefs[a.Key]) is { } inApp) Add(inApp, score, "إنشاء " + a.Title, a.Url);
            else found.Add(new AppResult(score, "website", "＋ " + a.Title, "إنشاء جديد", nav.Module(a.ModuleKey)?.Title ?? "", a.Url, null, null));
        }

        var results = found.OrderByDescending(r => r.Score).Take(8).ToList();
        var visible = nav.Pages.Select(p => p.Key).ToHashSet();
        var locked = NavigationCatalog.Pages
            .Where(p => !visible.Contains(p.Key) && !p.Soon && app.For(p) is null
                        && TextMatch.Score(q, p.Title) * 2 + TextMatch.Score(q, p.Description) > 0)
            .Take(3).Select(p => p.Title).ToList();

        var links = results.Where(r => r.Url is not null).Select(r => new AssistantLink(r.Title, r.Url!, r.Section))
            .Concat(results.Where(r => r.WebsiteUrl is not null).Select(r => new AssistantLink(r.Title, r.WebsiteUrl!, r.Section) { OnlyIfCited = true }))
            .ToList();
        return new AssistantToolResult(new
        {
            results = results.Select(r => new { where = r.Where, title = r.Title, description = r.Description, section = r.Section, url = r.Url,
                onWebsiteOnly = r.OnWebsiteOnly, websiteUrl = r.WebsiteUrl }),
            notPermitted = locked,
            hint = results.Count == 0 && locked.Count == 0 ? "No page matched; try other words or call list_my_modules." : null
        }, links);
    }
}

/// <summary>Lists the modules and pages the user can open (an overview of what they can do).</summary>
public sealed class ListModulesTool : IAssistantTool
{
    public ChatToolDefinition Definition { get; } = new("list_my_modules",
        "List the app modules and pages the current user is allowed to open. Use it for «what can I do here?» questions or when find_app_pages finds nothing.",
        ToolArgs.Schema("""{"type":"object","properties":{}}"""));

    public Task<AssistantToolResult> RunAsync(JsonElement args, AssistantContext ctx, CancellationToken ct) =>
        Task.FromResult(ctx.App is { } app ? ForApp(ctx.Navigation, app) : new AssistantToolResult(new
        {
            modules = ctx.Navigation.Modules.Select(m => new
            {
                title = m.Title,
                description = m.Description,
                url = m.Url,
                pages = m.Pages.Where(p => p.CanOpen).Select(p => p.Title).ToList(),
                quickActions = m.Actions.Select(a => a.Title).ToList()
            })
        }));

    private static AssistantToolResult ForApp(AuthorizedNavigation nav, MobileAppPages app)
    {
        var defs = NavigationCatalog.Pages.ToDictionary(p => p.Key);
        return new AssistantToolResult(new
        {
            inTheApp = app.Pages.GroupBy(p => p.Section).Select(g => new { section = g.Key, pages = g.Select(p => p.Title).ToList() }),
            onTheWebsiteOnly = nav.Pages.Where(p => p.CanOpen && app.For(defs[p.Key]) is null)
                .GroupBy(p => p.ModuleTitle).Select(g => new { module = g.Key, pages = g.Select(p => p.Title).ToList() }),
            hint = "Call find_app_pages to get the link of a page."
        });
    }
}

/// <summary>Explains the journal entry the app posts for an operation (read-only reference — it never posts).</summary>
public sealed class ExplainLedgerEntryTool : IAssistantTool
{
    public ChatToolDefinition Definition { get; } = new("explain_ledger_entry",
        "Explain which ledger accounts an operation in this app debits and credits (the journal entry the app posts automatically when the user saves). " +
        "Always use it instead of guessing when asked how a transaction affects the accounts. Pass an operation key or a description. Keys: " +
        string.Join(", ", LedgerGuide.Entries.Select(e => $"{e.Key} ({e.Title})")),
        ToolArgs.Schema("""{"type":"object","properties":{"operation":{"type":"string","description":"An operation key from the list, or the operation in the user's words."}},"required":["operation"]}"""));

    public Task<AssistantToolResult> RunAsync(JsonElement args, AssistantContext ctx, CancellationToken ct)
    {
        var e = LedgerGuide.Find(ToolArgs.Str(args, "operation"));
        if (e is null)
            return Task.FromResult(new AssistantToolResult(new
            {
                found = false,
                available = LedgerGuide.Entries.Select(x => new { x.Key, x.Title })
            }));

        var page = e.PageKey is null ? null : ctx.Navigation.Page(e.PageKey);
        var catalogPage = e.PageKey is null ? null : NavigationCatalog.Pages.FirstOrDefault(p => p.Key == e.PageKey);
        // Asked from the mobile app: the app's own page when it has one.
        var link = catalogPage is not null && ctx.App?.For(catalogPage) is { } inApp ? inApp.Link
            : page is { CanOpen: true } ? new AssistantLink(page.Title, page.Url, page.ModuleTitle) : null;
        return Task.FromResult(new AssistantToolResult(new
        {
            found = true,
            operation = e.Title,
            when = e.When,
            entry = e.Lines.Select(l => new { side = l.Side, account = l.Account, code = l.Code, note = l.Note }),
            notes = e.Notes,
            postedAutomatically = e.Key != "manual-journal",
            page = link is null ? null : new { title = link.Title, url = link.Url },
            pageNotPermitted = page is null && link is null && catalogPage is not null ? catalogPage.Title : null
        }, link is null ? null : new[] { link }));
    }
}
