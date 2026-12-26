using System.Text;
using System.Text.Json;
using RealState.Application.Assistant;

namespace RealState.Web.Assistant;

/// <summary>One «##» topic of the knowledge files.</summary>
public sealed record GuideSection(string File, string Module, string Topic, string Keywords, string Body);

/// <summary>
/// The assistant's reference on how the app works: the Markdown files in <c>Assistant/Knowledge</c> (one per module, one
/// topic per «##» heading — see the README there). Edited by the team without code changes: the files are re-read when
/// they change. The bot answers how-to questions from these topics only.
/// </summary>
public class AppGuide
{
    private readonly string _folder;
    private readonly ILogger<AppGuide> _log;
    private readonly object _lock = new();
    private IReadOnlyList<GuideSection> _sections = Array.Empty<GuideSection>();
    private DateTime _stamp = DateTime.MinValue;
    private DateTime _checkedAt = DateTime.MinValue;

    public AppGuide(IWebHostEnvironment env, ILogger<AppGuide> log) : this(Path.Combine(env.ContentRootPath, "Assistant", "Knowledge"), log) { }

    protected AppGuide(string folder, ILogger<AppGuide> log)
    {
        _folder = folder;
        _log = log;
    }

    public IReadOnlyList<GuideSection> Sections
    {
        get
        {
            lock (_lock)
            {
                if (DateTime.UtcNow - _checkedAt < TimeSpan.FromSeconds(5)) return _sections;
                _checkedAt = DateTime.UtcNow;
                var files = Directory.Exists(_folder)
                    ? Directory.GetFiles(_folder, "*.md").Where(f => !Path.GetFileName(f).Equals("README.md", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f).ToArray()
                    : Array.Empty<string>();
                var stamp = files.Length == 0 ? DateTime.MinValue : files.Max(File.GetLastWriteTimeUtc);
                if (stamp == _stamp && (_sections.Count > 0 || files.Length == 0)) return _sections;
                _sections = files.SelectMany(Parse).ToList();
                _stamp = stamp;
                _log.LogInformation("Assistant guide loaded from {Folder}: {Topics} topics from {Files} files", Path.GetFileName(_folder), _sections.Count, files.Length);
                return _sections;
            }
        }
    }

    private static IEnumerable<GuideSection> Parse(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var module = name;
        string? topic = null, keywords = "";
        var body = new StringBuilder();
        var result = new List<GuideSection>();

        void Flush()
        {
            if (topic is not null && body.ToString().Trim().Length > 0)
                result.Add(new GuideSection(name, module, topic, keywords, body.ToString().Trim()));
            body.Clear(); keywords = "";
        }

        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("# ")) { module = line[2..].Trim(); continue; }
            if (line.StartsWith("## ")) { Flush(); topic = line[3..].Trim(); continue; }
            if (topic is null) continue;
            if (body.Length == 0 && line.StartsWith("كلمات:")) { keywords = line["كلمات:".Length..].Trim(); continue; }
            body.AppendLine(line);
        }
        Flush();
        return result;
    }

    /// <summary>The topics that best match the question, best first.</summary>
    public IReadOnlyList<GuideSection> Search(string query, int max = 3)
    {
        var q = TextMatch.Normalize(query);
        if (q.Length == 0) return Array.Empty<GuideSection>();
        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.StartsWith("ال") && w.Length > 3 ? w[2..] : w).Where(w => w.Length >= 3).Distinct().ToList();

        return Sections
            .Select(s =>
            {
                var body = TextMatch.Normalize(s.Body);
                var score = TextMatch.Score(q, s.Topic) * 4 + TextMatch.Score(q, s.Keywords) * 3 + TextMatch.Score(q, s.Module)
                            + Math.Min(12, words.Count(w => body.Contains(w)) * 2);
                return (s, score);
            })
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score)
            .Take(max)
            .Select(x => x.s)
            .ToList();
    }

    /// <summary>The topic list for the system prompt: «module: topic · topic …».</summary>
    public string TableOfContents() =>
        string.Join("\n", Sections.GroupBy(s => s.Module).Select(g => $"- {g.Key}: {string.Join(" · ", g.Select(s => s.Topic))}"));

    /// <summary>Only the module names, for a long reference whose topics would crowd the system prompt.</summary>
    public string ModuleList() => string.Join("\n", Sections.Select(s => s.Module).Distinct().Select(m => "- " + m));
}

/// <summary>
/// Accounting reference: the textbook «مبادئ المحاسبة المالية» split into Markdown in <c>Assistant/Knowledge/Accounting</c>
/// (same format as the app guide). The bot answers accounting-concept questions from it, never from the web.
/// </summary>
public sealed class AccountingReference : AppGuide
{
    public AccountingReference(IWebHostEnvironment env, ILogger<AppGuide> log)
        : base(Path.Combine(env.ContentRootPath, "Assistant", "Knowledge", "Accounting"), log) { }
}

/// <summary>Reads the accounting reference topics that answer a concept question.</summary>
public sealed class ReadAccountingReferenceTool : IAssistantTool
{
    private readonly AccountingReference _book;
    public ReadAccountingReferenceTool(AccountingReference book) => _book = book;

    public ChatToolDefinition Definition { get; } = new("read_accounting_reference",
        "Read the saved accounting reference (textbook «مبادئ المحاسبة المالية»): accounting concepts, principles and assumptions, " +
        "the accounting equation, the accounting cycle and journal entries, adjusting entries, merchandising, cash, receivables, " +
        "inventory costing (FIFO / LIFO / average), fixed assets and depreciation, subsidiary records, cash-flow statement. Call it " +
        "for any general accounting question (not about using the app) and answer ONLY from what it returns. Query in Arabic.",
        ToolArgs.Schema("""{"type":"object","properties":{"query":{"type":"string","description":"The concept or the question's key words, in Arabic."}},"required":["query"]}"""));

    public Task<AssistantToolResult> RunAsync(JsonElement args, AssistantContext ctx, CancellationToken ct)
    {
        var found = _book.Search(ToolArgs.Str(args, "query") ?? "", 4);
        return Task.FromResult(new AssistantToolResult(found.Count == 0
            ? (object)new { found = false, note = "Nothing in the accounting reference matches. Try other Arabic words; if still nothing, tell the user the saved references don't cover it." }
            : new
            {
                found = true,
                source = "مبادئ المحاسبة المالية",
                topics = found.Select(s => new { unit = s.Module, topic = s.Topic, text = s.Body })
            }));
    }
}

/// <summary>Reads the topics of the app guide that answer a question.</summary>
public sealed class ReadAppGuideTool : IAssistantTool
{
    private readonly AppGuide _guide;
    public ReadAppGuideTool(AppGuide guide) => _guide = guide;

    public ChatToolDefinition Definition { get; } = new("read_app_guide",
        "Read the official Syncro ERP user guide: how features work, step by step, with the exact button and field names and the " +
        "rules (what is allowed, what happens on save). Call it before answering any question about using the app, and answer only " +
        "from what it returns. Query with the topic name from the guide's table of contents or the user's words (Arabic works best). " +
        "Call it again with other words if the first result doesn't cover the question.",
        ToolArgs.Schema("""{"type":"object","properties":{"query":{"type":"string","description":"A topic name from the table of contents, or the question's key words."}},"required":["query"]}"""));

    public Task<AssistantToolResult> RunAsync(JsonElement args, AssistantContext ctx, CancellationToken ct)
    {
        var found = _guide.Search(ToolArgs.Str(args, "query") ?? "");
        return Task.FromResult(new AssistantToolResult(found.Count == 0
            ? (object)new { found = false, note = "Nothing in the guide matches. Try other words or a topic name; if still nothing, tell the user the guide doesn't cover it." }
            : new
            {
                found = true,
                topics = found.Select(s => new { module = s.Module, topic = s.Topic, text = s.Body })
            }));
    }
}
