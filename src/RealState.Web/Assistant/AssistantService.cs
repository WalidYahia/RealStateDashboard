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
    private readonly AccountingReference _book;
    private readonly IEnumerable<ISpeechSynthesizer> _synthesizers;

    public AssistantService(IChatModelRouter router, IEnumerable<IAssistantTool> tools, IOptionsMonitor<AssistantOptions> options,
        AppGuide guide, AccountingReference book, IEnumerable<ISpeechSynthesizer> synthesizers, ILogger<AssistantService> log)
    {
        _guide = guide;
        _book = book;
        _synthesizers = synthesizers;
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

        var arabic = messages.Count == 0 || HasArabic(conversation[^1].Text);
        var request = new ChatModelRequest
        {
            SystemInstruction = SystemPrompt(ctx, currentPage, _guide.TableOfContents(), _book.ModuleList(), profile.WebSearch && DateTime.UtcNow >= _searchPausedUntil, arabic),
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
                request = request with { WebSearch = false, SystemInstruction = SystemPrompt(ctx, currentPage, _guide.TableOfContents(), _book.ModuleList(), false, arabic) };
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
                var offered = RelevantLinks(reply, links);
                if (ctx.App is not null)
                {
                    if (offered.Count == 0 && NamedPage(reply, ctx.App) is { } named) offered.Add(named.Link);
                    reply = ExplainWebsiteLink(reply, offered);
                }
                return new AssistantAnswer(reply, offered, sources, profile.Name, res.Model, webSearch,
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
        var request = new ChatModelRequest { SystemInstruction = SpeechPrompt, Messages = new[] { ChatMessage.User(CleanForSpeech(text)) } };
        var (res, _, _) = await WithFallbackAsync(profile, provider, request, 0, ct);
        var spoken = FixSpeech(res.Message.Text);
        return spoken.Length == 0 ? text : spoken;
    }

    // Small sure fixes the model sometimes misses: a word ending in سكون before همزة الوصل takes a كسرة (أَوِ ابْحَثْ، لَوِ الْعَمِيلُ)
    // and مِنْ becomes مِنَ before ال; leftover Markdown / links are dropped.
    private static readonly System.Text.RegularExpressions.Regex WaslAfterSukun = new(
        @"(?<=(?:^|[\s،,(])(?:[وف]َ?)?(?:أَو|لَو|عَن|هَل|قَد|لَم|إِن|كَم|بَل|قُل|اضْغَط|اخْتَر|افْتَح|ابْحَث|حَدِّد|سَجِّل|ادْخُل|اذْهَب|انْتَقِل|ارْجِع))ْ(?=\s+ا)");
    private static readonly System.Text.RegularExpressions.Regex MinBeforeAl = new(@"(?<=(?:^|[\s،,(])(?:[وف]َ?)?مِ)نْ(?=\s+ال)");

    /// <summary>Before the model: Markdown, links, emoji and list dashes out, so the model only has to add the vowels.</summary>
    internal static string CleanForSpeech(string text)
    {
        var s = FixSpeech(text);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(?m)^\s*[-•*]\s+", "");                       // bullets
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(?<=\p{IsArabic}[\u064B-\u0652]*)\s*/\s*(?=\p{IsArabic})", "، ");   // words: a / b → a، b (not dates)
        s = System.Text.RegularExpressions.Regex.Replace(s, @"[\u2190-\u21FF\u2022\u2713\u2795\uFE0F]|\p{Cs}", "");  // arrows, ✓ ➕, emoji
        s = System.Text.RegularExpressions.Regex.Replace(s, @"[ \t]{2,}", " ");
        return s.Trim();
    }

    internal static string FixSpeech(string text)
    {
        var s = text.Trim();
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\[([^\]]+)\]\([^)]*\)", "$1");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"https?://\S+", "");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"[*_`#>|«»]", "");
        s = WaslAfterSukun.Replace(s, "ِ");
        s = MinBeforeAl.Replace(s, "نَ");
        return s.Trim();
    }

    /// <summary>
    /// The prepared (diacritized) text as speech in the configured server voice (Assistant:Voice), so every device hears
    /// the same male Arabic voice (<see cref="VoiceOptions.VoiceName"/>, on every model). Busy / out of quota →
    /// <see cref="VoiceOptions.FallbackModel"/> with the same voice. A model that hit its quota is skipped until it resets
    /// (at most an hour, then tried again), so a reply never waits on a request that is bound to fail.
    /// </summary>
    public async Task<SynthesizedSpeech> SynthesizeAsync(string text, CancellationToken ct = default)
    {
        var o = _options.CurrentValue;
        var voice = o.Voice;
        var synth = _synthesizers.FirstOrDefault(x => string.Equals(x.Name, voice.Provider, StringComparison.OrdinalIgnoreCase))
            ?? throw new ChatModelException(ChatModelErrorKind.NotConfigured, $"No speech provider '{voice.Provider}'.");
        var key = o.Providers.TryGetValue(voice.Provider, out var p) ? p.ApiKey : null;
        var models = new[] { voice.Model, voice.FallbackModel }.Where(m => !string.IsNullOrWhiteSpace(m)).Distinct().Select(m => m!).ToList();

        ChatModelException? last = null;
        foreach (var model in models)
        {
            if (VoiceResting.TryGetValue(model, out var until) && until > DateTime.UtcNow)
            {
                last ??= new ChatModelException(ChatModelErrorKind.RateLimited, $"Voice model {model} is out of quota until {until:HH:mm} UTC.", 429);
                continue;
            }
            try
            {
                return await synth.SynthesizeAsync(voice, model, key, text, ct);
            }
            catch (ChatModelException ex) when (ex.Kind is ChatModelErrorKind.RateLimited or ChatModelErrorKind.Unavailable)
            {
                if (ex.Kind == ChatModelErrorKind.RateLimited)
                {
                    var rest = ex.RetryAfter is TimeSpan r && r > TimeSpan.Zero ? (r > TimeSpan.FromHours(1) ? TimeSpan.FromHours(1) : r) : TimeSpan.FromMinutes(1);
                    VoiceResting[model] = DateTime.UtcNow + rest;
                }
                _log.LogInformation("Voice model {Model} failed ({Kind}).", model, ex.Kind);
                last = last is { Kind: ChatModelErrorKind.RateLimited } ? last : ex;
            }
        }
        throw last ?? new ChatModelException(ChatModelErrorKind.NotConfigured, "Assistant:Voice:Model is not set.");
    }

    /// <summary>Voice models out of quota → when to try them again (shared by every request).</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> VoiceResting = new();

    private const string SpeechPrompt = """
        You are a senior Arabic linguist (نحو وصرف وضبط بالشكل). You prepare an answer to be READ ALOUD by an Arabic voice, so every
        word must carry its exact, correct vowels. Return ONLY the prepared text, nothing else.

        1) FULL, CORRECT TASHKEEL (the most important part — a wrong vowel is worse than none):
        - Every letter of every Arabic word gets its mark: فَتْحَة، ضَمَّة، كَسْرَة، سُكُون، شَدَّة مع حركتها، تَنْوِين. Only the long vowels
          (ا و ي as madd) and the alif of ال stay bare.
        - Correct إعراب for every word ending: الفاعل والمبتدأ والخبر مرفوع، المفعول به والحال والتمييز منصوب، الاسم بعد حرف الجر والمضاف إليه
          مجرور، المضارع مرفوع إلا بعد ناصب أو جازم، الأمر مبني على السكون أو حذف حرف العلة. Check the grammar of each sentence before writing.
        - Correct word forms (صرف): the right vowel inside the word, not a guess. Verify each verb's pattern:
          اضْغَطْ (not اضْغِطْ)، اخْتَرْ، اتَّبِعْ (not اتْبَعْ)، افْتَحْ، حَدِّدْ، أَدْخِلْ، سَجِّلْ، اكْتُبْ، اذْهَبْ، انْتَقِلْ، رَاجِعْ.
        - Shadda is never dropped: زِرّ (زِرِّ تَحْصِيلٍ)، الشَّاشَة، التَّارِيخ، مُوَرِّد، مُحَصَّل، مُسَدَّد، مُرَحَّل.
        - ال: sun letters take a shadda on the next letter (الشَّاشَة، الدَّفْعَة، النِّظَام، الصَّفْحَة، التَّقْرِير)، moon letters take سكون on
          the لام (الْقِسْط، الْخَزْنَة، الْمَبْلَغ، الْعَمِيل).
        - همزة الوصل after a word ending in سكون: the ending becomes كسرة (أَوِ ابْحَثْ، أَوِ الْعَقْدِ، مِنَ الْقَائِمَةِ، عَنِ الْعَمِيلِ، قُلِ الْحَقَّ).
        - Tanween fath on a word ending in ا is written before the alif (حَالِيًّا، جُزْئِيًّا، أَوَّلًا).
        - Fixed readings of system words (use exactly these vowels; only the last letter changes with إعراب):
          دَفْعَة (payment, never دُفْعَة)، دَفَعَات، جُزْئِيَّة، الْخَزْنَة، الْخَزَائِن، فَاتُورَة، فَوَاتِير، مُوَرِّد، مُوَرِّدُون، مُقَاوِل، عُهْدَة،
          سُلْفَة، قَيْد، قُيُود، دَفْتَرُ الْأُسْتَاذ، مِيزَانُ الْمُرَاجَعَة، تَحْصِيل، تَحْصِيلَات، سَنَدُ قَبْض، سَنَدُ صَرْف، إِذْنُ صَرْف، إِذْنُ اسْتِلَام،
          مَخْزَن، مَخَازِن، صِنْف، أَصْنَاف، جَرْد، وَحْدَة، وَحَدَات، مَشْرُوع، مَشَارِيع، قِسْط، أَقْسَاط، مُقَدَّم، فَسْخ، مُسْتَحَقّ، مُتَأَخِّرَات،
          رَصِيد، دَائِن، مَدِين، كَشْفُ حِسَاب، مَنْدُوب، مُرَحَّل، مُسَوَّدَة، تَبْوِيب، صَلَاحِيَّة، صَلَاحِيَّات، مُسْتَخْدِم، إِشْعَار، طَلَب، إِجَازَة،
          حُضُور، انْصِرَاف، مَأْمُورِيَّة، سُلْفَة، رَاتِب، رَوَاتِب، خَصْم، مُكَافَأَة، عَقْد، عُقُود، عَمِيل، عُمَلَاء، حِفْظ، تَعْدِيل، حَذْف، إِضَافَة.
        - Names of buttons, tabs, pages and fields (bold in the input) are labels: read them in their pause form, last letter with
          سكون, not as an object of the verb (اضْغَطْ إِرْسَالْ، زِرّ حِفْظْ، تَبْوِيب الْمُسْتَحَقَّةِ حَالِيًّا).
        - In Egyptian colloquial sentences words end in سكون (وقف) as Egyptians say them, without فصحى case endings.
        - Egyptian colloquial words are vocalized as Egyptians say them, still with full marks on every letter:
          إِزَّاي، عَايِز، دِلْوَقْتِي، لَوْ، دَه، دِي، بِيِتْسَجِّلْ، هَتِلَاقِي، مُمْكِن.

        2) TEXT CLEAN-UP (keep EXACTLY the same words, letters, order and meaning — never add or drop a word, a letter or an ال,
           never explain or summarize):
        - Amounts, counts, dates and percentages become fully vocalized Arabic words (15 → خَمْسَةَ عَشَرَ، 15000 جنيه → خَمْسَةَ عَشَرَ أَلْفَ جُنَيْهٍ،
          10% → عَشَرَةٌ بِالْمِئَةِ). Long reference numbers (serials, codes, phone numbers) are read digit by digit:
          2026000015 → اثْنَانِ صِفْرٌ اثْنَانِ سِتَّةٌ صِفْرٌ صِفْرٌ صِفْرٌ صِفْرٌ وَاحِدٌ خَمْسَةٌ.
        - List markers 1. 2. 3. become أَوَّلًا، ثَانِيًا، ثَالِثًا…؛ bullets become a short pause (،).
        - English words, codes and abbreviations are written as said, in Arabic letters (PDF → بِي دِي إِف، Excel → إِكْسِل، GPS → جِي بِي إِس).
        - Remove links/URLs, Markdown marks (* # ` | > []()), emoji, arrows and symbols (← → • ✓ ➕ 💳), and the quotes « ».
        - Use ، . ؟ so the voice pauses naturally. Plain text only.

        EXAMPLE
        Input:
        1. اضغط على زر **حفظ** أو ابحث عن العميل من القائمة.
        2. لو الدفعة جزئية، المبلغ ده بيتسجل رصيد دائن.
        Output:
        أَوَّلًا، اضْغَطْ عَلَى زِرِّ حِفْظٍ أَوِ ابْحَثْ عَنِ الْعَمِيلِ مِنَ الْقَائِمَةِ.
        ثَانِيًا، لَوِ الدَّفْعَةُ جُزْئِيَّةٌ، الْمَبْلَغُ دَه بِيِتْسَجِّلْ رَصِيدٌ دَائِنٌ.

        Before answering, check every word twice: (a) is every letter marked? (b) is the inner pattern right (صرف)? (c) is the ending
        right for its position in the sentence (إعراب)? Fix anything wrong, then output the text only.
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
        // None named: the best match, never mixing a website link in when the best match is inside the app.
        var offered = distinct.Where(l => !l.OnlyIfCited).ToList();
        return (cited.Count > 0 ? cited : offered.Where(l => l.InApp == offered[0].InApp).Take(2)).Take(6).ToList();
    }

    /// <summary>The first app page the reply names («الحضور» or **الحضور**), for a reply that came without any shortcut.</summary>
    private static MobileAppPages.Page? NamedPage(string reply, MobileAppPages app) => app.Pages
        .Select(p => (p, at: new[] { $"«{p.Title}»", $"**{p.Title}**" }.Select(t => reply.IndexOf(t, StringComparison.Ordinal)).Where(i => i >= 0).DefaultIfEmpty(-1).Min()))
        .Where(x => x.at >= 0).OrderBy(x => x.at).Select(x => x.p).FirstOrDefault();

    /// <summary>
    /// In the mobile app a website shortcut always comes with its reason. The prompt asks for it; when the model left it out,
    /// it's added here.
    /// </summary>
    private static string ExplainWebsiteLink(string reply, List<AssistantLink> links)
    {
        var web = links.Where(l => !l.InApp).ToList();
        if (web.Count == 0 || WebsiteReason.IsMatch(reply)) return reply;
        var names = string.Join("، ", web.Select(l => $"«{l.Title.Trim('＋', ' ')}»").Distinct());
        if (!HasArabic(reply))
            return reply + $"\n\nThe shortcut opens the website because this isn't available in the mobile app yet: {names}.";
        return reply + (web.Any(l => l.OnlyIfCited)
            ? $"\n\nالاختصار يفتح الموقع لأن هذا الإجراء غير متاح في تطبيق الموبايل حتى الآن: {names}."
            : $"\n\nالاختصار يفتح الموقع لأن هذه الصفحة غير متاحة في تطبيق الموبايل حتى الآن: {names}.");
    }

    private static bool HasArabic(string s) => s.Any(c => c is >= '\u0600' and <= '\u06FF');

    // «غير متاحة في التطبيق»، «مش موجودة في تطبيق الموبايل»، «not available in the app»…
    private static readonly System.Text.RegularExpressions.Regex WebsiteReason = new(
        @"(\bغير|\bمش|ليست?|\bلا (يوجد|توجد|يتوفر|تتوفر))\s[^.\n]{0,60}(التطبيق|تطبيق|الموبايل)|(الموقع|الويب) فقط|فقط (على|من) (ال)?موقع|(not|n't|isn’t)\s[^.\n]{0,60}\bapp\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Added when the question comes from the mobile app.</summary>
    private const string MobilePrompt = """


            THE USER IS ASKING FROM THE MOBILE APP (on a phone), not the website
            - Every answer that tells the user how or where to do something must link its page (requests, check-in and check-out included):
              call find_app_pages for it, also when the guide already gave you the steps.
            - find_app_pages says where each page is: where=app (its url opens inside the app) or where=website (the app doesn't have it).
            - A page with where=app: explain it as done in the app and link its app url. Reach it from «المزيد» ← its section ← the page.
              Never send the user to the website for it. When the guide's steps are written for the website, also read the guide topic of
              the module «تطبيق الموبايل» and follow the app's way.
            - A page with where=website: link its url, and ALWAYS tell the user why the shortcut is for the website: the page is not
              available in the mobile app yet, so the shortcut opens it on the website.
            - onWebsiteOnly on an app page names the part that is done on the website: only when the user asks for that part, link
              websiteUrl instead of the app url and say why (this part is not available in the app yet).
            - Links are shortcuts the user taps; never say you opened a page.
            """;

    private const string NotArabicPrompt = "\n- The user's latest message is not in Arabic letters: write the whole reply in its language (English → English), keeping only button and page names in Arabic.";

    private static string SystemPrompt(AssistantContext ctx, string? currentPage, string guideTopics, string bookUnits, bool webSearch, bool arabic)
    {
        var tenant = ctx.User.TenantName();
        var name = ctx.User.Identity?.Name;
        var web = webSearch
            ? "- For general accounting concepts call read_accounting_reference first. Only for what neither the guide nor the reference covers (tax rules, exchange rates) you may search the web; say it comes from the web."
            : "- You have no web access. Answer ONLY from what your tools return (the app guide and the saved accounting reference). " +
              "If they don't cover the question, say in one line that the saved references don't cover it — never answer from general " +
              "knowledge, never guess, and never claim you searched the web.";
        return $"""
            You are «مساعد سينكرو», the in-app guide of Syncro ERP — an Arabic ERP for real-estate developers and contractors.
            Most users are not accountants.

            HOW TO ANSWER
            0. General accounting questions (concepts, principles, entries, adjustments, inventory costing, depreciation, financial
               statements — not about using the app): call read_accounting_reference and answer ONLY from what it returns, in simple
               words; mention it comes from «مبادئ المحاسبة المالية». When a question could be either (e.g. «إزاي أعمل مذكرة تسوية
               البنك؟», «إزاي أحسب الإهلاك؟»), call BOTH tools: explain the concept from the reference, then say how (or whether) it is
               done in the app from the guide.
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
            {web}{(ctx.App is null ? "" : MobilePrompt)}{(ctx.App is null || arabic ? "" : NotArabicPrompt)}

            RULES
            - You only guide. You cannot create, edit, delete, approve or post anything, and you have no access to the company's
              records (balances, customers, invoices). If asked, say where in the app the user can do it.
            - Language: reply in the language of the user's latest message (Arabic → simple Egyptian-friendly Arabic; English → English).
            - Stay on the app, accounting and business topics; politely decline anything else in one line.

            GUIDE TABLE OF CONTENTS (module: topics)
            {guideTopics}

            ACCOUNTING REFERENCE UNITS («مبادئ المحاسبة المالية», read with read_accounting_reference)
            {bookUnits}

            Context: user «{name}»{(tenant is null ? "" : $", company «{tenant}»")}{(string.IsNullOrWhiteSpace(currentPage) ? "" : $", currently on page «{currentPage}»")}.
            """;
    }
}
