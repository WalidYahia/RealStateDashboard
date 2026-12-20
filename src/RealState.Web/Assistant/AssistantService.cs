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
    private readonly AppGuide _guide;

    public AssistantService(IChatModelRouter router, IEnumerable<IAssistantTool> tools, IOptionsMonitor<AssistantOptions> options,
        AppGuide guide, ILogger<AssistantService> log)
    {
        _guide = guide;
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
            SystemInstruction = SystemPrompt(ctx, currentPage, _guide.TableOfContents(), profile.WebSearch && DateTime.UtcNow >= _searchPausedUntil),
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
                request = request with { WebSearch = false, SystemInstruction = SystemPrompt(ctx, currentPage, _guide.TableOfContents(), false) };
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
                var reply = CleanLinks(res.Message.Text.Trim(), links);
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

    /// <summary>
    /// Rewrites a reply for the device's text-to-speech voice: full Arabic diacritics (تشكيل) so words are pronounced right,
    /// numbers and symbols spelled out, links / Markdown / emoji removed. Same words and meaning; one model call, no tools.
    /// </summary>
    public async Task<string> PrepareSpeechAsync(string text, CancellationToken ct = default)
    {
        var name = _options.CurrentValue.SpeechProfile;
        var profile = _router.Profile(string.IsNullOrWhiteSpace(name) ? null : name);
        var provider = _router.ProviderFor(profile);
        var request = new ChatModelRequest { SystemInstruction = SpeechPrompt, Messages = new[] { ChatMessage.User(text) } };
        var (res, _, _) = await WithFallbackAsync(profile, provider, request, 0, ct);
        var spoken = res.Message.Text.Trim();
        return spoken.Length == 0 ? text : spoken;
    }

    private const string SpeechPrompt = """
        You are an expert in Arabic grammar and diacritization (التشكيل). You prepare text to be read aloud by an Arabic
        text-to-speech voice. Return ONLY the prepared text.

        DIACRITICS (the most important part):
        - Put a diacritic on EVERY consonant of EVERY Arabic word: فتحة / ضمة / كسرة / سكون / شدة (+ its vowel) / تنوين. Leave no
          letter bare except the long vowels ا و ي when they are long vowels, and the alif of ال.
        - Correct إعراب: the case ending of each noun and the mood of each verb follow the grammar of the sentence
          (فاعل مرفوع، مفعول به منصوب، مجرور بعد حرف الجر أو المضاف…). Imperatives end in سكون (افْتَحْ، اضْغَطْ، حَدِّدْ).
        - Sun letters after ال take a shadda (الشَّمْس، الدَّفْعَة، النَّقْدِيَّة); moon letters take a سكون on the لام (الْقَمَر).
        - Hamza, ta marbuta and alif maqsura are kept as written. Tanween fath on a word ending in ا goes before the alif (كِتَابًا).
        - Common system words, use these readings: الْخَزْنَة، الْخَزَائِن، فَاتُورَة، فَوَاتِير، مُورِّد، مُقَاوِل، عُهْدَة، سُلْفَة،
          قَيْد، دَفْتَرُ الْأُسْتَاذ، مِيزَانُ الْمُرَاجَعَة، تَحْصِيل، سَنَدُ قَبْض، سَنَدُ صَرْف، إِذْنُ صَرْف، إِذْنُ اسْتِلَام، مَخْزَن، صِنْف،
          أَصْنَاف، جَرْد، وَحْدَة، مَشْرُوع، قِسْط، أَقْسَاط، مُقَدَّم، فَسْخ، مُسْتَحَقّ، رَصِيد، كَشْفُ حِسَاب، مَنْدُوب، مُرَحَّل، مُسَوَّدَة.
        - Egyptian colloquial words stay as they are, vocalized as Egyptians say them (إِزَّاي، عَايِز، دِلْوَقْتِي).

        TEXT:
        - Keep the same words, order and meaning. Do not add, drop, explain, translate or summarize anything.
        - Numbers, dates, amounts and percentages become fully vocalized Arabic words (15 → خَمْسَةَ عَشَرَ،
          15000 جنيه → خَمْسَةَ عَشَرَ أَلْفَ جُنَيْهٍ، 3 ميجابايت → ثَلَاثَةُ مِيجَابَايْت، 10% → عَشَرَةٌ بِالْمِئَةِ).
        - List markers 1. 2. become أَوَّلًا، ثَانِيًا، ثَالِثًا…; bullets become a comma pause.
        - English words, codes and abbreviations are written as they are said, in Arabic letters (PDF → بِي دِي إِف،
          Excel → إِكْسِل، SKU → إِسْ كِي يُو، GPS → جِي بِي إِس).
        - Remove links, URLs, Markdown marks (asterisks, hashes, backticks, pipes), emoji, arrows and symbols (← → • ✓),
          and the quote marks « ».
        - Use normal punctuation (، . ؟) so the voice pauses naturally. Plain text, no Markdown.

        Before answering, re-read your output word by word and fix any word that is missing a diacritic.
        """;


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

    private static readonly System.Text.RegularExpressions.Regex MdLink = new(@"\[([^\]\n]+)\]\(([^)\n]*)\)");

    /// <summary>
    /// Keeps only links to pages the tools returned (the model sometimes writes «(url: /x)» or a made-up target): a fixable
    /// target is rewritten to the page's URL, anything else is left as plain text.
    /// </summary>
    private static string CleanLinks(string reply, List<AssistantLink> found) => MdLink.Replace(reply, m =>
    {
        var title = m.Groups[1].Value;
        var target = m.Groups[2].Value.Trim();
        if (target.StartsWith("url:", StringComparison.OrdinalIgnoreCase)) target = target[4..].Trim();
        target = target.Trim('<', '>', '"', '\'', ' ');
        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return $"[{title}]({target})";   // a web source
        var page = found.FirstOrDefault(l => l.Url == target)
                   ?? found.FirstOrDefault(l => string.Equals(l.Title.Trim('＋', '➕', ' '), title.Trim('＋', '➕', ' '), StringComparison.Ordinal));
        return page is null ? title : $"[{title}]({page.Url})";
    });

    /// <summary>The links the reply points to (in its order of appearance); the first found when it names none.</summary>
    private static List<AssistantLink> RelevantLinks(string reply, List<AssistantLink> found)
    {
        var distinct = found.DistinctBy(l => l.Url).ToList();
        var cited = distinct.Where(l => reply.Contains("(" + l.Url + ")", StringComparison.Ordinal))
            .OrderBy(l => reply.IndexOf("(" + l.Url + ")", StringComparison.Ordinal)).ToList();
        return (cited.Count > 0 ? cited : distinct.Take(2)).Take(6).ToList();
    }

    private static string SystemPrompt(AssistantContext ctx, string? currentPage, string guideTopics, bool webSearch)
    {
        var tenant = ctx.User.TenantName();
        var name = ctx.User.Identity?.Name;
        var web = webSearch
            ? "- Only for general questions outside the app (tax rules, accounting concepts, exchange rates) you may search the web; say it comes from the web."
            : "- Web search is off: for general questions outside the app answer briefly from what you know, say it may be out of date, and never claim you searched the web.";
        return $"""
            You are «مساعد سينكرو», the in-app guide of Syncro ERP — an Arabic ERP for real-estate developers and contractors.
            Most users are not accountants.

            HOW TO ANSWER
            1. For any question about using the app, FIRST call read_app_guide (more than once if needed) and answer ONLY from what it
               returns. Use the exact button, field and page names it gives. Never invent buttons, fields, steps, rules or features.
               If the guide does not cover the question, say so plainly (one line) and suggest the closest page — do not guess.
            2. Answer exactly what was asked, nothing more:
               - Keep it short: at most ~6 short lines or 6 numbered steps, unless the user asks for details or a full explanation.
               - Do not add extra sections, tips, alternatives, warnings or summaries that were not asked for.
               - Explain journal entries (debit / credit) ONLY when the user asks about accounts, entries or «what happens in the
                 accounts»; then call explain_ledger_entry and say it in simple words.
               - If the question is vague, ask one short clarifying question instead of covering every case.
            3. Links: call find_app_pages for the page where the user does the action and include at most 1–2 links as Markdown
               [عنوان الصفحة](/the/url) with the exact URL the tools returned (no «url:» prefix); a page you have no URL for is named
               in bold without a link. If a page is listed as not permitted, say the user needs that
               permission from their administrator.
            {web}

            RULES
            - You only guide. You cannot create, edit, delete, approve or post anything, and you have no access to the company's
              records (balances, customers, invoices). If asked, say where in the app the user can do it.
            - Language: reply in the language of the user's latest message (Arabic → simple Egyptian-friendly Arabic; English → English).
            - Stay on the app, accounting and business topics; politely decline anything else in one line.

            GUIDE TABLE OF CONTENTS (module: topics)
            {guideTopics}

            Context: user «{name}»{(tenant is null ? "" : $", company «{tenant}»")}{(string.IsNullOrWhiteSpace(currentPage) ? "" : $", currently on page «{currentPage}»")}.
            """;
    }
}
