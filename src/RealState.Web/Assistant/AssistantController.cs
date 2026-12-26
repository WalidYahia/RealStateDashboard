using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using RealState.Application.Assistant;
using RealState.Web.Api.Mobile;
using RealState.Web.Filters;
using RealState.Web.Navigation;

namespace RealState.Web.Assistant;

/// <summary>
/// The in-app assistant, one endpoint for both clients: the web app (sign-in cookie, same origin) and the mobile app
/// (bearer token, like <c>/api/mobile/…</c>). Stateless: the client sends the conversation so far on every call.
/// <code>
/// POST /api/assistant/chat
/// { "messages": [ { "role": "user", "text": "إزاي أسجل فاتورة مشتريات؟" } ], "currentPage": "فواتير المشتريات" }
///   the mobile app also sends "appPages": [ { "id", "title", "section", "hint", "web": [ "/Inventory/Products" ], "webNote" } ]
/// → { "reply": "…markdown…", "links": [ { "title", "url", "module" } ], "sources": [ { "title", "url" } ], "profile", "model" }
/// </code>
/// With <c>appPages</c>, a page the app has is linked as <c>app:{id}</c> (opened inside the app); others keep their website link.
/// Errors: <c>{ "code": "…", "error": "…" }</c> — 400 bad_request, 429 rate_limited / model_busy, 503 not_configured /
/// unavailable.
/// </summary>
[ApiController]
[Route("api/assistant")]
[Authorize(AuthenticationSchemes = AuthSchemes)]
[Produces("application/json")]
[SkipActivityLog]
public sealed class AssistantController : ControllerBase
{
    public const string AuthSchemes = "Identity.Application," + MobileAuth.Scheme;
    private const int PerMinuteLimit = 15;
    private const int VoicePerMinuteLimit = 40;   // one answer is read in several parts

    private readonly AssistantService _assistant;
    private readonly INavigationService _navigation;
    private readonly IOptionsMonitor<AssistantOptions> _options;
    private readonly IChatModelRouter _router;
    private readonly IMemoryCache _cache;
    private readonly ILogger<AssistantController> _log;
    private readonly IWebHostEnvironment _env;

    public AssistantController(AssistantService assistant, INavigationService navigation, IOptionsMonitor<AssistantOptions> options,
        IChatModelRouter router, IMemoryCache cache, ILogger<AssistantController> log, IWebHostEnvironment env)
    {
        _env = env;
        _assistant = assistant;
        _navigation = navigation;
        _options = options;
        _router = router;
        _cache = cache;
        _log = log;
    }

    public sealed record ChatTurnDto(string? Role, string? Text);
    public sealed record ChatRequestDto(List<ChatTurnDto>? Messages, string? CurrentPage, List<MobileAppPageDto>? AppPages = null);

    /// <summary>Whether the assistant is on, and which profile / model answers (never the key).</summary>
    [HttpGet("status")]
    public IActionResult Status()
    {
        var o = _options.CurrentValue;
        if (!Allowed) return Ok(new { enabled = false, allowed = false });
        try
        {
            var p = _router.Profile();
            return Ok(new { enabled = o.Enabled, profile = p.Name, provider = p.Provider, model = p.Model, webSearch = p.WebSearch,
                configured = !string.IsNullOrWhiteSpace(p.ApiKey), voice = o.Voice.Enabled && !string.IsNullOrWhiteSpace(o.Voice.Model) });
        }
        catch (ChatModelException)
        {
            return Ok(new { enabled = o.Enabled, configured = false });
        }
    }

    [HttpPost("chat")]
    public async Task<IActionResult> Chat([FromBody] ChatRequestDto body, CancellationToken ct)
    {
        if (!Allowed) return NoPermission();
        var o = _options.CurrentValue;
        if (!o.Enabled) return Error(503, "disabled", "المساعد غير مفعّل حاليًا.");

        var turns = (body.Messages ?? new()).Where(m => !string.IsNullOrWhiteSpace(m.Text)).ToList();
        if (turns.Count == 0 || !string.Equals(turns[^1].Role ?? "user", "user", StringComparison.OrdinalIgnoreCase))
            return Error(400, "bad_request", "أرسل رسالة المستخدم في آخر المحادثة.");
        if (turns.Any(t => t.Text!.Length > o.MaxMessageLength))
            return Error(400, "too_long", $"الرسالة أطول من {o.MaxMessageLength} حرف.");

        if (!TakeQuota()) return Error(429, "rate_limited", "أرسلت رسائل كثيرة في وقت قصير. انتظر دقيقة ثم حاول مرة أخرى.");

        var page = body.CurrentPage?.Trim();
        if (page is { Length: > 120 }) page = page[..120];

        var ctx = new AssistantContext(User, _navigation.For(User, Url), MobileAppPages.From(body.AppPages));
        try
        {
            var answer = await _assistant.AskAsync(turns.Select(t => new AssistantTurn(t.Role ?? "user", t.Text!.Trim())).ToList(), page, ctx, ct);
            return Ok(answer);
        }
        catch (ChatModelException ex)
        {
            _log.LogWarning("Assistant failed: {Kind} {Message}", ex.Kind, ex.Message);
            return ex.Kind switch
            {
                ChatModelErrorKind.RateLimited => Error(429, "model_busy", "المساعد مشغول الآن (تم تجاوز حد الاستخدام). حاول بعد قليل."),
                ChatModelErrorKind.Blocked => Error(422, "blocked", "لا يمكنني الإجابة على هذا السؤال. جرّب صياغة أخرى."),
                ChatModelErrorKind.NotConfigured or ChatModelErrorKind.Unauthorized => Error(503, "not_configured", "المساعد غير مُعدّ بعد. تواصل مع مسؤول النظام."),
                _ => Error(503, "unavailable", "تعذّر الوصول إلى المساعد الآن. حاول مرة أخرى بعد قليل.")
            };
        }
    }

    public sealed record SpeechRequestDto(string? Text);

    /// <summary>
    /// The reply prepared for reading aloud: <c>POST /api/assistant/speech { "text": "…" } → { "text": "…مُشَكَّل…" }</c>.
    /// The client speaks it with the device's own voice; on any error it can read the plain reply instead.
    /// </summary>
    [HttpPost("speech")]
    public async Task<IActionResult> Speech([FromBody] SpeechRequestDto body, CancellationToken ct)
    {
        if (!Allowed) return NoPermission();
        var o = _options.CurrentValue;
        if (!o.Enabled) return Error(503, "disabled", "المساعد غير مفعّل حاليًا.");
        var text = body.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return Error(400, "bad_request", "أرسل النص المطلوب قراءته.");
        if (text.Length > o.MaxMessageLength) return Error(400, "too_long", $"النص أطول من {o.MaxMessageLength} حرف.");
        if (!TakeQuota()) return Error(429, "rate_limited", "أرسلت طلبات كثيرة في وقت قصير. انتظر دقيقة ثم حاول مرة أخرى.");
        try
        {
            return Ok(new { text = await _assistant.PrepareSpeechAsync(text, ct) });
        }
        catch (ChatModelException ex)
        {
            _log.LogWarning("Assistant speech failed: {Kind} {Message}", ex.Kind, ex.Message);
            return Error(ex.Kind == ChatModelErrorKind.RateLimited ? 429 : 503, "unavailable", "تعذّر تجهيز النص للقراءة.");
        }
    }

    /// <summary>
    /// Speech audio (WAV) of an already-prepared text (from <c>speech</c>) in the server's male Arabic voice. Clients send a
    /// long answer in parts and play them in order. Same text → the same audio, kept on disk (App_Data/assistant-voice), so
    /// playing a reply again costs no speech quota.
    /// Errors: 503 voice_off, 429 voice_quota (out of speech quota for now), 503 unavailable. Clients don't switch to another
    /// voice on an error: they say so and let the user try again.
    /// </summary>
    [HttpPost("voice")]
    public async Task<IActionResult> Voice([FromBody] SpeechRequestDto body, CancellationToken ct)
    {
        if (!Allowed) return NoPermission();
        var o = _options.CurrentValue;
        if (!o.Enabled || !o.Voice.Enabled || string.IsNullOrWhiteSpace(o.Voice.Model))
            return Error(503, "voice_off", "الصوت غير مفعّل على الخادم.");
        var text = body.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return Error(400, "bad_request", "أرسل النص المطلوب قراءته.");
        if (text.Length > o.Voice.MaxChars) return Error(400, "too_long", $"النص أطول من {o.Voice.MaxChars} حرف.");

        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{o.Voice.VoiceName}|{o.Voice.Style}|{text}")));
        var cacheKey = "assistant-voice:" + hash;
        if (_cache.TryGetValue(cacheKey, out SynthesizedSpeech? cached) && cached is not null)
            return File(cached.Audio, cached.ContentType);
        var dir = Path.Combine(_env.ContentRootPath, "App_Data", "assistant-voice");
        var file = Path.Combine(dir, hash + ".wav");
        if (System.IO.File.Exists(file))
        {
            var saved = new SynthesizedSpeech(await System.IO.File.ReadAllBytesAsync(file, ct), "audio/wav");
            _cache.Set(cacheKey, saved, TimeSpan.FromHours(1));
            return File(saved.Audio, saved.ContentType);
        }
        if (!TakeQuota(VoicePerMinuteLimit, "voice")) return Error(429, "rate_limited", "طلبات صوت كثيرة في وقت قصير. انتظر دقيقة.");
        try
        {
            var audio = await _assistant.SynthesizeAsync(text, ct);
            _cache.Set(cacheKey, audio, TimeSpan.FromHours(1));
            if (audio.ContentType == "audio/wav") SaveVoice(dir, file, audio.Audio);
            return File(audio.Audio, audio.ContentType);
        }
        catch (ChatModelException ex)
        {
            _log.LogWarning("Assistant voice failed: {Kind} {Message}", ex.Kind, ex.Message);
            return ex.Kind == ChatModelErrorKind.RateLimited
                ? Error(429, "voice_quota", "الصوت غير متاح الآن: انتهت حصة الصوت المتاحة من Google لهذه الفترة. حاول لاحقًا.")
                : Error(503, "unavailable", "تعذّر توليد الصوت الآن. حاول مرة أخرى.");
        }
    }

    /// <summary>Keeps a generated voice part on disk (the newest 3000 files).</summary>
    private void SaveVoice(string dir, string file, byte[] audio)
    {
        try
        {
            Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(file, audio);
            var files = new DirectoryInfo(dir).GetFiles("*.wav");
            if (files.Length > 3000)
                foreach (var old in files.OrderBy(f => f.LastWriteTimeUtc).Take(files.Length - 3000)) old.Delete();
        }
        catch (Exception ex) { _log.LogWarning(ex, "Could not keep the voice file."); }
    }

    /// <summary>A small per-user budget so one user can't run up the model bill.</summary>
    private bool TakeQuota(int limit = PerMinuteLimit, string bucket = "rate")
    {
        var key = $"assistant-{bucket}:{User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? User.Identity?.Name}:{DateTime.UtcNow:yyyyMMddHHmm}";
        var count = _cache.GetOrCreate(key, e => { e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(2); return new int[1]; })!;
        return Interlocked.Increment(ref count[0]) <= limit;
    }

    /// <summary>The chatbot is per user: only users granted «استخدام المساعد الذكي».</summary>
    private bool Allowed => User.HasClaim("permission", RealState.Application.Common.PermissionNames.AssistantUse);
    private ObjectResult NoPermission() => Error(403, "forbidden", "ليس لديك صلاحية استخدام المساعد الذكي.");

    private ObjectResult Error(int status, string code, string message) => StatusCode(status, new ApiError(code, message));
}
