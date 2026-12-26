using RealState.Application.Entities;
using RealState.Application.Interfaces;

namespace RealState.Web.Areas.Tasks;

/// <summary>
/// Voice logs on tasks: a recorded voice note saved as a log entry (with an optional written statement), from the
/// web (the browser's recorder) or the mobile app. The audio is kept in <see cref="WorkTaskLogVoice"/>.
/// </summary>
public static class TaskVoice
{
    public const long MaxBytes = 5 * 1024 * 1024;
    public const int MaxSeconds = 5 * 60;

    private static readonly string[] Types = { "audio/webm", "audio/ogg", "audio/mp4", "audio/m4a", "audio/x-m4a", "audio/aac", "audio/mpeg", "audio/wav", "audio/x-wav", "audio/3gpp" };

    /// <summary>The recording's content type without parameters (e.g. "audio/webm;codecs=opus" → "audio/webm"), or null when not audio we accept.</summary>
    public static string? NormalizeType(IFormFile f)
    {
        var t = (f.ContentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
        if (t is "" or "application/octet-stream")
            t = Path.GetExtension(f.FileName).ToLowerInvariant() switch
            {
                ".m4a" or ".mp4" => "audio/mp4", ".aac" => "audio/aac", ".webm" => "audio/webm", ".ogg" or ".opus" => "audio/ogg",
                ".mp3" => "audio/mpeg", ".wav" => "audio/wav", ".3gp" => "audio/3gpp", _ => t
            };
        if (t == "video/webm") t = "audio/webm";   // some browsers label an audio-only recording this way
        if (t is "audio/m4a" or "audio/x-m4a") t = "audio/mp4";
        return Types.Contains(t) ? t : null;
    }

    /// <summary>Why the recording can't be saved, or null.</summary>
    public static string? Validate(IFormFile? voice, int? seconds)
    {
        if (voice is null || voice.Length == 0) return "لا يوجد تسجيل.";
        if (voice.Length > MaxBytes) return $"التسجيل أكبر من {MaxBytes / (1024 * 1024)} ميجابايت.";
        if (NormalizeType(voice) is null) return "صيغة التسجيل غير مدعومة.";
        if (seconds is int s && s > MaxSeconds + 5) return $"أقصى مدة للتسجيل {MaxSeconds / 60} دقائق.";
        return null;
    }

    public static string Duration(int seconds) => $"{seconds / 60}:{seconds % 60:D2}";

    /// <summary>The log's text when the voice note has no written statement.</summary>
    public static string DefaultText(int seconds) => $"🎤 رسالة صوتية ({Duration(seconds)})";

    /// <summary>Text for notifications and prints: the statement with the voice mark.</summary>
    public static string Describe(WorkTaskLog l) =>
        l.VoiceSeconds is int s && !l.Text.StartsWith("🎤") ? $"🎤 ({Duration(s)}) {l.Text}" : l.Text;

    /// <summary>Adds a voice log (and its audio) to the task; no SaveChanges. Returns the log.</summary>
    public static async Task<WorkTaskLog> AddAsync(IApplicationDbContext db, Guid taskId, IFormFile voice, int? seconds, string? text,
        DateTime at, string byName, Guid? byUserId, CancellationToken ct)
    {
        var secs = Math.Clamp(seconds ?? 0, 1, MaxSeconds);
        var log = new WorkTaskLog
        {
            WorkTaskId = taskId, At = at, ByName = byName, ByUserId = byUserId, VoiceSeconds = secs,
            Text = string.IsNullOrWhiteSpace(text) ? DefaultText(secs) : text.Trim()
        };
        db.WorkTaskLogs.Add(log);
        using var ms = new MemoryStream();
        await voice.CopyToAsync(ms, ct);
        db.WorkTaskLogVoices.Add(new WorkTaskLogVoice { LogId = log.Id, WorkTaskId = taskId, ContentType = NormalizeType(voice)!, Data = ms.ToArray() });
        return log;
    }
}
