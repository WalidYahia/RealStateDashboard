using System.Security.Claims;
using System.Text.Json;
using RealState.Application.Assistant;
using RealState.Web.Navigation;

namespace RealState.Web.Assistant;

/// <summary>What a tool may know about the caller: their principal (permissions, tenant) and the navigation they can see.</summary>
public sealed record AssistantContext(ClaimsPrincipal User, AuthorizedNavigation Navigation);

/// <summary>A link the assistant offers the user (rendered as a button by the web / mobile client).</summary>
public sealed record AssistantLink(string Title, string Url, string? Module = null);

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
}

/// <summary>Lists the modules and pages the user can open (an overview of what they can do).</summary>
public sealed class ListModulesTool : IAssistantTool
{
    public ChatToolDefinition Definition { get; } = new("list_my_modules",
        "List the app modules and pages the current user is allowed to open. Use it for «what can I do here?» questions or when find_app_pages finds nothing.",
        ToolArgs.Schema("""{"type":"object","properties":{}}"""));

    public Task<AssistantToolResult> RunAsync(JsonElement args, AssistantContext ctx, CancellationToken ct) =>
        Task.FromResult(new AssistantToolResult(new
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
        var links = page is { CanOpen: true } ? new[] { new AssistantLink(page.Title, page.Url, page.ModuleTitle) } : null;
        return Task.FromResult(new AssistantToolResult(new
        {
            found = true,
            operation = e.Title,
            when = e.When,
            entry = e.Lines.Select(l => new { side = l.Side, account = l.Account, code = l.Code, note = l.Note }),
            notes = e.Notes,
            postedAutomatically = e.Key != "manual-journal",
            page = page is { CanOpen: true } ? new { title = page.Title, url = page.Url } : null,
            pageNotPermitted = page is null && catalogPage is not null ? catalogPage.Title : null
        }, links));
    }
}
