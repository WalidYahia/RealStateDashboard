using System.Text.Json;
using Microsoft.Extensions.Options;
using RealState.Application.Assistant;

namespace RealState.Web.Assistant;

public sealed record AssistantTurn(string Role, string Text);

public sealed record AssistantAnswer(
    string Reply,
    IReadOnlyList<AssistantLink> Links,
    IReadOnlyList<ChatSource> Sources,
    string Profile,
    string Model,
    bool WebSearchUsed,
    ChatUsage? Usage);

/// <summary>
/// The in-app guide. Sends the conversation to the active model profile with the guide tools, runs the tool calls the
/// model asks for (as the calling user, within their permissions and tenant) and returns the final answer with the links
/// the tools found. It only explains and points — it never creates, edits or posts anything.
/// </summary>
public sealed class AssistantService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IChatModelRouter _router;
    private readonly IEnumerable<IAssistantTool> _tools;
    private readonly IOptionsMonitor<AssistantOptions> _options;
    private readonly ILogger<AssistantService> _log;

    public AssistantService(IChatModelRouter router, IEnumerable<IAssistantTool> tools, IOptionsMonitor<AssistantOptions> options,
        ILogger<AssistantService> log)
    {
        _router = router;
        _tools = tools;
        _options = options;
        _log = log;
    }

    public async Task<AssistantAnswer> AskAsync(IReadOnlyList<AssistantTurn> conversation, string? currentPage, AssistantContext ctx,
        CancellationToken ct)
    {
        var o = _options.CurrentValue;
        var profile = _router.Profile();
        var provider = _router.ProviderFor(profile);
        var tools = _tools.ToDictionary(t => t.Definition.Name, StringComparer.Ordinal);

        var messages = conversation
            .Where(t => !string.IsNullOrWhiteSpace(t.Text))
            .TakeLast(Math.Max(1, o.MaxHistoryMessages))
            .Select(t => string.Equals(t.Role, "assistant", StringComparison.OrdinalIgnoreCase) || string.Equals(t.Role, "model", StringComparison.OrdinalIgnoreCase)
                ? ChatMessage.Assistant(t.Text) : ChatMessage.User(t.Text))
            .SkipWhile(m => m.Role != ChatRole.User)   // a conversation starts with the user
            .ToList();

        var request = new ChatModelRequest
        {
            SystemInstruction = SystemPrompt(ctx, currentPage, profile.WebSearch && DateTime.UtcNow >= _searchPausedUntil),
            Messages = messages,
            Tools = tools.Values.Select(t => t.Definition).ToList(),
            WebSearch = profile.WebSearch && DateTime.UtcNow >= _searchPausedUntil
        };

        var links = new List<AssistantLink>();
        var sources = new List<ChatSource>();
        int inTokens = 0, outTokens = 0;
        var webSearch = request.WebSearch;

        for (var round = 0; ; round++)
        {
            ChatModelResponse res;
            try
            {
                res = await provider.GenerateAsync(profile, request, ct);
            }
            catch (ChatModelException ex) when (webSearch && ex.Kind is ChatModelErrorKind.RateLimited or ChatModelErrorKind.BadRequest)
            {
                // Web search has its own quota (and not every model mixes it with tools): answer without it rather than fail,
                // and skip it for a while so every question doesn't pay for the refused call first.
                _log.LogWarning("Assistant: retrying without web search ({Kind}: {Message})", ex.Kind, ex.Message);
                _searchPausedUntil = DateTime.UtcNow.AddMinutes(15);
                webSearch = false;
                request = request with { WebSearch = false, SystemInstruction = SystemPrompt(ctx, currentPage, false) };
                (res, profile, provider) = await WithFallbackAsync(profile, provider, request, round, ct);
            }
            catch (ChatModelException ex) when (round == 0 && ex.Kind is ChatModelErrorKind.RateLimited or ChatModelErrorKind.Unavailable)
            {
                (res, profile, provider) = await WithFallbackAsync(profile, provider, request, round, ct, ex);
            }

            if (res.Usage is { } u) { inTokens += u.InputTokens; outTokens += u.OutputTokens; }
            foreach (var s in res.Sources) if (sources.All(x => x.Url != s.Url)) sources.Add(s);

            var calls = res.ToolCalls;
            if (calls.Count == 0 || round >= o.MaxToolRounds)
            {
                var reply = res.Message.Text.Trim();
                if (reply.Length == 0)
                    reply = calls.Count > 0 ? "لم أتمكن من إكمال الإجابة. حاول صياغة السؤال بشكل أبسط." : "لم أجد إجابة مناسبة. حاول مرة أخرى.";
                return new AssistantAnswer(reply, RelevantLinks(reply, links), sources, profile.Name, res.Model, webSearch,
                    new ChatUsage(inTokens, outTokens));
            }

            // Run the calls and send the results back with the model's turn (kept verbatim for the provider).
            var results = new List<ChatPart>();
            foreach (var call in calls)
            {
                object data;
                if (!tools.TryGetValue(call.Name, out var tool))
                    data = new { error = $"Unknown tool '{call.Name}'." };
                else
                {
                    try
                    {
                        var r = await tool.RunAsync(call.Arguments, ctx, ct);
                        if (r.Links is not null) links.AddRange(r.Links);
                        data = r.Data;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _log.LogError(ex, "Assistant tool {Tool} failed", call.Name);
                        data = new { error = "The tool failed; answer without it." };
                    }
                }
                results.Add(new ChatPart { ToolResult = new ChatToolResult(call.Id, call.Name, JsonSerializer.SerializeToElement(data, Json)) });
            }

            request = request with
            {
                Messages = request.Messages.Concat(new[] { res.Message, new ChatMessage(ChatRole.User, results) }).ToList()
            };
        }
    }

    /// <summary>When web search was refused (quota): skip it until then. Shared by all requests.</summary>
    private static DateTime _searchPausedUntil = DateTime.MinValue;

    /// <summary>
    /// Calls the model; when it is busy / out of quota on the first round, answers with <see cref="AssistantOptions.FallbackProfile"/>
    /// instead (only on the first round, so one answer never mixes providers' tool-call state).
    /// </summary>
    private async Task<(ChatModelResponse, ChatModelProfile, IChatModelProvider)> WithFallbackAsync(ChatModelProfile profile,
        IChatModelProvider provider, ChatModelRequest request, int round, CancellationToken ct, ChatModelException? failed = null)
    {
        if (failed is null)
        {
            try { return (await provider.GenerateAsync(profile, request, ct), profile, provider); }
            catch (ChatModelException ex) when (round == 0 && ex.Kind is ChatModelErrorKind.RateLimited or ChatModelErrorKind.Unavailable) { failed = ex; }
        }
        var fallback = _options.CurrentValue.FallbackProfile;
        if (string.IsNullOrWhiteSpace(fallback) || string.Equals(fallback, profile.Name, StringComparison.OrdinalIgnoreCase)) throw failed;

        _log.LogWarning("Assistant: profile {Profile} failed ({Kind}); answering with {Fallback}", profile.Name, failed.Kind, fallback);
        var p = _router.Profile(fallback);
        var prov = _router.ProviderFor(p);
        return (await prov.GenerateAsync(p, request with { WebSearch = request.WebSearch && p.WebSearch }, ct), p, prov);
    }

    /// <summary>The links the reply points to (in its order of appearance); the first found when it names none.</summary>
    private static List<AssistantLink> RelevantLinks(string reply, List<AssistantLink> found)
    {
        var distinct = found.DistinctBy(l => l.Url).ToList();
        var cited = distinct.Where(l => reply.Contains("(" + l.Url + ")", StringComparison.Ordinal))
            .OrderBy(l => reply.IndexOf("(" + l.Url + ")", StringComparison.Ordinal)).ToList();
        return (cited.Count > 0 ? cited : distinct.Take(2)).Take(6).ToList();
    }

    private static string SystemPrompt(AssistantContext ctx, string? currentPage, bool webSearch)
    {
        var tenant = ctx.User.TenantName();
        var name = ctx.User.Identity?.Name;
        var web = webSearch
            ? "- You may search the web for general knowledge (tax rules, accounting concepts, exchange rates) when it helps; say that it comes from the web and cite it."
            : "- Web search is off right now: answer general questions (tax rules, rates) from what you know, say it may be out of date and should be checked, and never claim you searched the web.";
        return $"""
            You are «مساعد سينكرو», the in-app guide of Syncro ERP — an Arabic real-estate / contracting ERP (projects and units,
            sale contracts and installments, sales and purchases, inventory, contractors, safes and vouchers, double-entry
            accounting, HR). Most users are not accountants.

            Your job:
            - Explain how to do things in the app, step by step, in plain words, and send the user to the right page.
            - When a question involves money, explain which accounts the operation debits and credits (call explain_ledger_entry,
              never guess) and what that means in simple terms (e.g. «the customer now owes you…»).
            - Point to screens only through find_app_pages / list_my_modules results, and only with the links they return. Never
              invent URLs. When a page is listed as not permitted, say the user needs that permission from their administrator.
            {web}

            Rules:
            - You only guide. You cannot create, edit, delete, approve or post anything, and you have no access to the company's
              records (balances, customers, invoices). If asked to do or look up such things, explain where in the app the user
              can do it themselves.
            - Answer in the language of the user's latest message: English question → English answer; Arabic → Arabic (Egyptian-friendly Modern Standard Arabic). Be brief: short steps,
              bullet points, account names with their codes. Write links as Markdown: [عنوان الصفحة](url).
            - Stay on the app, accounting and business topics. Politely decline unrelated requests.

            Context: user «{name}»{(tenant is null ? "" : $", company «{tenant}»")}{(string.IsNullOrWhiteSpace(currentPage) ? "" : $", currently on page «{currentPage}»")}.
            """;
    }
}
