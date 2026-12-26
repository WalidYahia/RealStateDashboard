using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

namespace RealState.Web.Api.Mobile;

/// <summary>
/// Turns a finance / accounting web page (or popup form) into JSON the mobile app draws with its own widgets. It reads the
/// building blocks these views share — page head, KPI tiles, filter bar, cards, tables, <c>#appModalForm</c>, the owners
/// module's party lines — plus the few special ones (chart tree, salary lines, custody receipts, manual entry). What the
/// views' scripts do (show / hide by a choice, fill an amount, totals) is sent as rules: <c>when</c>, <c>fills</c>, <c>lookup</c>.
/// A new kind of block in one of these views needs a case here, and a widget in the app (lib/ui/screens/finance).
/// </summary>
public static class MobileWebPage
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ---- What the app receives ----
    public sealed class Page
    {
        public string Kind => "page";
        public string Path { get; set; } = "";
        public string? Title { get; set; }
        public string? Subtitle { get; set; }
        public List<Badge>? Badges { get; set; }
        public List<Act> Actions { get; } = new();
        /// <summary>Tabs of one page (each section carries its tab's key) — <see cref="Block.Items"/> of kind «tabs» are links instead.</summary>
        public List<Tab>? Tabs { get; set; }
        public List<Block> Blocks { get; } = new();
    }

    public sealed record Badge(string T, string? Tone);
    public sealed record Tab(string Title, string? Key, string? Url, string? Count, bool Active);
    public sealed record Kpi(string Label, string Value, string? Unit, string? Foot, string? Tone);

    /// <summary>A button. Kind: link | modal | post | print | file | form (a small form inside the page) | ext (tel / WhatsApp).</summary>
    public sealed class Act
    {
        public string Kind { get; set; } = "link";
        public string Text { get; set; } = "";
        public string? Url { get; set; }
        public string? Title { get; set; }
        public string? Confirm { get; set; }
        public bool? Danger { get; set; }
        public bool? Primary { get; set; }
        public Dictionary<string, string>? Fields { get; set; }
        public Block? Form { get; set; }
    }

    public sealed class Cell
    {
        public string T { get; set; } = "";
        public string? Tone { get; set; }
        public bool? B { get; set; }
        public Act? Link { get; set; }
        public List<Badge>? Badges { get; set; }
        /// <summary>Column index when a cell above / before spans several.</summary>
        public int? Col { get; set; }
    }

    public sealed class Row
    {
        /// <summary>section | subtotal | group (statements); null = a plain row.</summary>
        public string? Style { get; set; }
        public int? Depth { get; set; }
        public bool? Faded { get; set; }
        public List<Cell> Cells { get; set; } = new();
        public List<Act>? Actions { get; set; }
    }

    public sealed class Block
    {
        public string Type { get; set; } = "";
        public string? Tab { get; set; }
        public string? Text { get; set; }
        public string? Title { get; set; }
        public string? Tone { get; set; }
        public string? Pill { get; set; }
        public List<Badge>? Badges { get; set; }
        public List<Act>? Actions { get; set; }
        public List<Block>? Blocks { get; set; }
        public List<string>? Items { get; set; }
        public List<Kpi>? Kpis { get; set; }
        public List<Tab>? Tabs { get; set; }
        public Dictionary<string, string>? Live { get; set; }
        // table
        public List<string>? Headers { get; set; }
        public List<Row>? Rows { get; set; }
        public List<Row>? Foot { get; set; }
        public string? Empty { get; set; }
        public bool? Statement { get; set; }
        public bool? Search { get; set; }
        // tree (chart of accounts)
        public List<Node>? Nodes { get; set; }
        public string? SaveUrl { get; set; }
        // form / filter
        public string? Action { get; set; }
        public Dictionary<string, string>? Hidden { get; set; }
        public List<Block>? Fields { get; set; }
        public List<string>? Errors { get; set; }
        public string? Submit { get; set; }
        public bool? Danger { get; set; }
        public bool? Disabled { get; set; }
        public List<Fill>? Fills { get; set; }
        public Lookup? Lookup { get; set; }
        public Range? Range { get; set; }
        public string? Reset { get; set; }
        public Dictionary<string, double>? Extra { get; set; }
        // field
        public string? Name { get; set; }
        public string? Label { get; set; }
        public string? Value { get; set; }
        public string? Hint { get; set; }
        public string? Placeholder { get; set; }
        public string? Min { get; set; }
        public string? Max { get; set; }
        public bool? Integer { get; set; }
        public bool? ReadOnly { get; set; }
        public bool? Multiple { get; set; }
        public string? Accept { get; set; }
        public string? Error { get; set; }
        public List<Option>? Options { get; set; }
        /// <summary>Shown only when every group holds; a group holds when any of its rules does.</summary>
        public List<List<Rule>>? When { get; set; }
        /// <summary>Not editable while this holds (same shape as <see cref="When"/>).</summary>
        public List<List<Rule>>? LockWhen { get; set; }
        public AltLabel? Alt { get; set; }
        // lines
        public string? Mode { get; set; }
        public List<Block>? Cols { get; set; }
        public List<Dictionary<string, string>>? Lines { get; set; }
        public Dictionary<string, string>? Sums { get; set; }
        public string? Add { get; set; }
        public int? MinRows { get; set; }
        // salary lines
        public List<Pay>? Pays { get; set; }
    }

    /// <summary>F = field name, Op = in (its value) | tag (the chosen option's tag) | pos (a number above 0).</summary>
    public sealed record Rule(string F, string Op, string[] V);
    public sealed record AltLabel(string Label, Rule When);
    public sealed record Option(string V, string T, string[]? Tags, string? Info);
    /// <summary>Choosing From writes Map[value] into To (IfEmpty: only while To is empty / 0).</summary>
    public sealed record Fill(string From, string To, Dictionary<string, string> Map, bool IfEmpty, bool Start);
    /// <summary>Choosing the field calls Url + value; Prop of the answer is shown under it, or written into To.</summary>
    public sealed record Lookup(string Url, string Prop, string? To);
    public sealed record Range(string From, string To, string? FromValue, string? ToValue, string Label, bool Time, bool Auto, List<Preset> Presets);
    public sealed record Preset(string Label, string From, string To);
    public sealed record Pay(int I, string Id, string Name, string Sub, string Due, string Paid, string Remaining, bool Done, bool Selected, string Amount, string Max);
    public sealed record Node(string Id, string? Parent, int Depth, string Code, string Name, string Type, string Balance, bool Group, bool System, bool Off, string? Note, List<Act> Actions);

    // ---- Conversion ----
    public static Page Convert(string html, string path, List<string>? mistakes = null)
    {
        var doc = new HtmlParser().ParseDocument(html);
        foreach (var e in doc.QuerySelectorAll("script,style,svg,input[name=__RequestVerificationToken],tr[data-no-results],.audit-stamp + style").ToList()) e.Remove();
        var page = new Page { Path = path };
        foreach (var e in doc.Body!.Children.ToList())
        {
            if (e.ClassList.Contains("page-head")) Head(e, page);
            else if (e.HasAttribute("data-own-tabs"))
                page.Tabs = e.QuerySelectorAll("a").Select(a => new Tab(Text(a, ".subtab-count"), a.GetAttribute("data-tab"), null, a.QuerySelector(".subtab-count")?.TextContent.Trim(), a.ClassList.Contains("active"))).ToList();
            else Add(page.Blocks, e, null);
        }
        if (mistakes is not null && page.Blocks.FirstOrDefault(b => b.Type == "form") is { } form)
        {
            var shown = Clean(string.Join("\n", (form.Errors ?? new()).Concat(form.Fields!.Select(f => f.Error ?? ""))));
            if (mistakes.Where(m => !shown.Contains(Clean(m))).ToList() is { Count: > 0 } more) (form.Errors ??= new()).AddRange(more);
        }
        if (page.Tabs is null) foreach (var b in page.Blocks) b.Tab = null;
        // A refusal popup is bare text.
        if (page.Blocks.Count == 0 && page.Title is null && Text(doc.Body) is { Length: > 0 } t) page.Blocks.Add(new Block { Type = "notice", Text = t, Tone = "warn" });
        return page;
    }

    private static void Head(IElement e, Page page)
    {
        page.Title = e.QuerySelector("h1") is { } h ? Text(h) : null;
        if (e.QuerySelector("p") is { } p)
        {
            page.Badges = Badges(p);
            page.Subtitle = Null(Text(p, ".badge-state").Trim(' ', '·'));
        }
        // «رجوع …» is the app's own back button.
        page.Actions.AddRange(Actions(e).Where(a => !a.Text.StartsWith("رجوع")));
        foreach (var a in page.Actions.Where(a => a.Text == "❓")) a.Text = "شرح الصفحة";
    }

    private const string Structural = ".page-head,.status-message,.kpi-grid,.fb,.card-tile,.subtabs,table,form,ul,ol,p,h1,h2,h3,h4,button,a[class],input,select,textarea";

    private static void Add(List<Block> to, IElement e, string? tab)
    {
        if (e.ClassList.Contains("list-search-bar") || e.ClassList.Contains("coa-toolbar") || e.ClassList.Contains("coa-head") || Hidden(e) && !e.HasAttribute("data-own-panel")) return;
        if (e.ClassList.Contains("card-tile") && !e.ClassList.Contains("fb"))
        {
            var head = e.QuerySelector(".card-head");
            var s = new Block { Type = "section", Tab = e.GetAttribute("data-own-panel"), Blocks = new() };
            if (head is not null)
            {
                s.Title = head.QuerySelector("h3") is { } h ? Null(Text(h, ".badge-role,.badge-state")) : null;
                s.Badges = Badges(head);
                s.Pill = Null(string.Join(" · ", head.QuerySelectorAll(".pill").Select(p => Text(p)).Concat(head.Children.Where(c => c.TagName == "SPAN" && !IsBadge(c) && !c.ClassList.Contains("pill")).Select(c => Text(c)))));
                s.Actions = Some(Actions(head));
                head.Remove();
            }
            var searchable = e.QuerySelector(".list-search-bar") is not null;
            foreach (var c in e.Children.ToList()) Add(s.Blocks, c, null);
            if (searchable) foreach (var b in s.Blocks.Where(b => b.Type == "table")) b.Search = true;
            if (s.Blocks.Count > 0 || s.Title is not null) to.Add(s);
            return;
        }
        if (e.ClassList.Contains("fb")) { to.Add(Filter(e)); return; }
        if (e.ClassList.Contains("status-message")) { to.Add(Notice(e)); return; }
        if (e.ClassList.Contains("kpi-grid")) { to.Add(new Block { Type = "kpis", Kpis = e.QuerySelectorAll(".kpi").Select(K).ToList() }); return; }
        if (e.ClassList.Contains("subtabs"))
        {
            to.Add(new Block { Type = "tabs", Tabs = e.QuerySelectorAll("a").Select(a => new Tab(Text(a, ".pill"), null, LocalUrl(a.GetAttribute("href")), a.QuerySelector(".pill")?.TextContent.Trim(), a.ClassList.Contains("active"))).ToList() });
            return;
        }
        if (e.ClassList.Contains("salpay")) { to.Add(Salary(e)); return; }
        switch (e.TagName)
        {
            case "TABLE": to.Add(Table(e)); return;
            case "FORM":
                if (e.Id == "appModalForm") to.Add(Form(e));
                else if (FormAction(e) is { } a) to.Add(a.Form is { } f ? f : new Block { Type = "actions", Actions = new() { a } });
                return;
            case "UL" when e.Id == "coaTree":
                to.Add(new Block { Type = "tree", Nodes = Tree(e), SaveUrl = e.Owner!.QuerySelector("#coaSaveBtn") is null ? null : "/Accounting/ChartOfAccounts/Save" });
                return;
            case "UL" or "OL": to.Add(new Block { Type = "list", Items = e.Children.Select(li => Text(li)).Where(t => t.Length > 0).ToList() }); return;
            case "H1" or "H2" or "H3" or "H4": to.Add(new Block { Type = "heading", Text = Text(e) }); return;
            case "BR" or "HR" or "TEMPLATE" or "LABEL" or "LINK" or "META": return;
        }
        if (e.ClassList.Contains("rep-grid"))   // an employee report's head: a label over its value
        {
            to.Add(new Block { Type = "facts", Headers = new(), Rows = e.Children.Select(x => new Row { Cells = { new Cell { T = Text(x.QuerySelector("span")) }, new Cell { T = Text(x.QuerySelector("strong")) } } }).ToList() });
            return;
        }
        var actions = e.Matches("button,a") ? new List<Act>() : null;
        if (actions is not null) { if (Button(e) is { } b) to.Add(new Block { Type = "actions", Actions = new() { b } }); return; }
        var structured = e.QuerySelector(Structural) is not null;
        if (e.TagName == "P" || !structured)
        {
            if (Text(e) is { Length: > 0 } t && !t.StartsWith("💡 اسحب")) to.Add(new Block { Type = "text", Text = t, Tone = Tone(e) });
            if (Some(Actions(e)) is { } inside) to.Add(new Block { Type = "actions", Actions = inside });
            return;
        }
        // A plain wrapper: its loose text first (e.g. an entry's number and date), then what it holds.
        var loose = Clean(string.Concat(e.ChildNodes.Where(n => n is IText || n is IElement { TagName: "SPAN" or "STRONG" or "EM" } x && x.QuerySelector(Structural) is null).Select(n => n is IElement x ? " " + (IsBadge(x) ? $"· {x.TextContent}" : x.TextContent) + " " : n.TextContent)));
        if (loose.Length > 0) to.Add(new Block { Type = "text", Text = loose, Tone = Tone(e) });
        foreach (var c in e.Children.ToList())
            if (c.TagName is not ("SPAN" or "STRONG" or "EM") || c.QuerySelector(Structural) is not null) Add(to, c, tab);
    }

    private static Block Notice(IElement e) => new()
    {
        Type = "notice", Text = Text(e), Tone = Tone(e) ?? (e.GetAttribute("style")?.Contains("237,161,0") == true ? "warn" : e.GetAttribute("style")?.Contains("--surface-2") == true ? "info" : "ok"),
        Actions = Some(e.QuerySelectorAll("a[href]").Select(Link).OfType<Act>().ToList()),
        Live = e.GetAttribute("data-own-available") is string url ? new() { ["url"] = url, ["scope"] = "Scope", ["projectId"] = "ProjectId", ["investmentId"] = "InvestmentId" } : null
    };

    private static Kpi K(IElement e)
    {
        var tone = e.ClassList.Contains("k-alerts") ? "warn" : e.ClassList.Contains("k-sales") ? "ok" : e.ClassList.Contains("k-collect") ? "teal" : null;
        return new(Text(e.QuerySelector(".kpi-label")), Text(e.QuerySelector(".kpi-value"), ".kpi-unit"), Null(Text(e.QuerySelector(".kpi-unit"))), Null(Text(e.QuerySelector(".kpi-foot"))), tone);
    }

    // ---- Filter bar ----
    private static Block Filter(IElement e)
    {
        var form = e.QuerySelector("form")!;
        var b = new Block
        {
            Type = "filter", Title = Text(e.QuerySelector(".fb-title"), ".fb-count"), Action = form.GetAttribute("action"), Submit = Text(e.QuerySelector(".fb-submit")),
            Hidden = form.QuerySelectorAll("input[type=hidden]").GroupBy(i => i.GetAttribute("name") ?? "").ToDictionary(g => g.Key, g => g.First().GetAttribute("value") ?? ""),
            Reset = LocalUrl(e.QuerySelector(".fb-reset")?.GetAttribute("href")), Text = Null(Text(e.QuerySelector(".fb-summary"))), Fields = new(),
            Actions = Some(e.QuerySelectorAll(".fb-actions a").Select(Link).OfType<Act>().ToList())
        };
        if (e.QuerySelector("[data-fb-range]") is { } r)
        {
            string Val(string n) => (r.QuerySelector($"input[name='{n}']") as IHtmlInputElement)?.GetAttribute("value") ?? "";
            string from = r.GetAttribute("data-from-name")!, to = r.GetAttribute("data-to-name")!;
            b.Range = new(from, to, Null(Val(from)), Null(Val(to)), Text(r.QuerySelector(".fb-label")), r.GetAttribute("data-input-type") == "datetime-local",
                r.QuerySelector("[data-autosubmit]") is not null,
                r.QuerySelectorAll(".fb-chip").Select(c => new Preset(Text(c), c.GetAttribute("data-from") ?? "", c.GetAttribute("data-to") ?? "")).ToList());
        }
        foreach (var f in e.QuerySelectorAll(".fb-field:not(.fb-sort)"))
        {
            var label = Text(f.QuerySelector(".fb-label"));
            if (f.QuerySelector(".fb-checks") is { } checks)
                b.Fields.Add(new Block { Type = "checks", Name = checks.QuerySelector("input")?.GetAttribute("name"), Label = label, Options = checks.QuerySelectorAll("label").Select(l => new Option(l.QuerySelector("input")!.GetAttribute("value") ?? "", Text(l), l.QuerySelector("input")!.HasAttribute("checked") ? new[] { "on" } : null, null)).ToList() });
            else if (f.QuerySelector("select,input") is { } c) b.Fields.Add(Field(c, label));
        }
        return b;
    }

    // ---- Tables ----
    private static Block Table(IElement t)
    {
        var headers = new List<string>();
        var heads = t.QuerySelectorAll("thead tr").ToList();
        if (heads.Count == 1) foreach (var h in heads[0].Children) for (var i = 0; i < Span(h); i++) headers.Add(Text(h));
        else if (heads.Count == 2)   // «رصيد بداية» over «مدين / دائن»
        {
            var second = new Queue<string>(heads[1].Children.Select(c => Text(c)));
            foreach (var h in heads[0].Children)
                if (h.GetAttribute("rowspan") == "2") headers.Add(Text(h));
                else for (var i = 0; i < Span(h) && second.Count > 0; i++) headers.Add($"{Text(h)} {second.Dequeue()}");
        }
        var b = new Block { Type = "table", Headers = headers, Rows = new() };
        if (t.ClassList.Contains("is-report") || t.ClassList.Contains("tb-report")) b.Statement = true;
        var body = t.QuerySelectorAll("tr").Where(r => r.Closest("table") == t && r.ParentElement!.TagName is not ("THEAD" or "TFOOT")).ToList();
        foreach (var tr in body)
        {
            if (tr.Children.Length == 1 && Span(tr.Children[0]) > 1 && !tr.ClassList.Contains("is-sec"))
            {
                if (b.Statement == true) b.Rows.Add(new Row { Cells = { new Cell { T = Text(tr), Tone = "muted" } } });
                else b.Empty = Text(tr);
                continue;
            }
            if (headers.Count == 0 && tr.Children.Length == 1 && Tone(tr.Children[0]) == "muted" && tr.QuerySelector("a,button") is null) { b.Empty = Text(tr); continue; }
            b.Rows.Add(R(tr));
        }
        b.Foot = Some(t.QuerySelectorAll("tfoot tr").Select(R).ToList());
        // A label / value table.
        if (headers.Count == 0 && body.Count > 0 && body.All(r => r.Children.Length == 2 && (r.Children[0].ClassList.Contains("muted") || r.Children[0].TagName == "TH"))) b.Type = "facts";
        if (headers.Count > 0 && headers[^1].Length == 0) headers.RemoveAt(headers.Count - 1);
        return b;
    }

    private static int Span(IElement e) => int.TryParse(e.GetAttribute("colspan"), out var n) && n > 0 ? n : 1;

    private static Row R(IElement tr)
    {
        var row = new Row
        {
            Faded = tr.GetAttribute("style")?.Contains("opacity") == true ? true : null,
            Style = tr.ClassList.Contains("is-sec") ? "section" : tr.ClassList.Contains("is-subtot") ? "subtotal"
                : tr.ClassList.Contains("tb-group") || tr.GetAttribute("style")?.Contains("font-weight:700") == true ? "group" : null
        };
        if (tr.QuerySelector("[style*='padding-inline-start']") is { } d && Regex.Match(d.GetAttribute("style")!, @"padding-inline-start:\s*(\d+)px") is { Success: true } m)
            row.Depth = Math.Max(0, (int)Math.Round((int.Parse(m.Groups[1].Value, Inv) - 8) / 17.0));
        var actions = new List<Act>();
        var col = 0;
        // الأرصدة الافتتاحية: the row is an inline editor.
        if (tr.HasAttribute("data-target") && tr.QuerySelector(".ob-amount") is not null)
        {
            var name = Text(tr.Children[0]);
            actions.Add(new Act
            {
                Kind = "form", Text = "✏️ تعديل", Title = name, Form = new Block
                {
                    Type = "form", Action = "/Accounting/OpeningBalances/Save", Hidden = new() { ["target"] = tr.GetAttribute("data-target")! }, Submit = "💾 حفظ",
                    Fields = new() { new Block { Type = "number", Name = "amount", Label = "الرصيد الافتتاحي", Value = tr.GetAttribute("data-amount"), Min = "0" }, Field(tr.QuerySelector(".ob-side")!, "مدين / دائن") }
                }
            });
            foreach (var i in tr.QuerySelectorAll(".ob-amount")) i.Parent!.TextContent = Money(tr.GetAttribute("data-amount"));
            foreach (var i in tr.QuerySelectorAll(".ob-side")) i.Parent!.TextContent = tr.GetAttribute("data-amount") == "0" ? "—" : tr.GetAttribute("data-side") == "D" ? "مدين" : "دائن";
            foreach (var i in tr.QuerySelectorAll(".ob-save")) i.Remove();
        }
        foreach (var td in tr.Children)
        {
            var acts = Actions(td);
            actions.AddRange(acts);
            var link = td.QuerySelectorAll("a[href]").Where(a => !IsButton(a)).Select(Link).OfType<Act>().FirstOrDefault(a => a.Kind != "ext");
            // A name edited in place (بنود المصروفات والإيرادات): the cell shows the name, its form becomes «تعديل».
            var text = td.QuerySelector("form input.form-control") is { } input && acts.Any(a => a.Kind == "form") ? input.GetAttribute("value") ?? "" : Text(td, ".badge-state,.badge-role");
            row.Cells.Add(new Cell
            {
                T = text, Badges = Badges(td), Link = link, Tone = Tone(td) ?? (td.QuerySelector("[style*='color']") is { } x && Text(x).Length == text.Length ? Tone(x) : null),
                B = td.GetAttribute("style")?.Contains("font-weight") == true ? true : null, Col = col == row.Cells.Count ? null : col
            });
            col += Span(td);
        }
        // The last column only holds buttons.
        if (row.Cells.Count > 1 && row.Cells[^1] is { T: "", Badges: null, Link: null } && Actions(tr.Children[^1]).Count > 0) row.Cells.RemoveAt(row.Cells.Count - 1);
        row.Actions = Some(actions);
        return row;
    }

    private static string Money(string? v) => decimal.TryParse(v, NumberStyles.Any, Inv, out var d) && d != 0 ? d.ToString("N2", AppCulture.Ar) : "—";

    // ---- Chart of accounts ----
    private static List<Node> Tree(IElement ul)
    {
        var list = new List<Node>();
        void Walk(IElement parent, string? id, int depth)
        {
            foreach (var li in parent.Children.Where(c => c.TagName == "LI"))
            {
                var row = li.Children.First(c => c.ClassList.Contains("coa-row"));
                var mine = li.GetAttribute("data-id")!;
                list.Add(new(mine, id, depth, Text(row.QuerySelector(".coa-code")), Text(row.QuerySelector(".coa-nm"), ".badge-state"), Text(row.QuerySelector(".coa-type")), Text(row.QuerySelector(".coa-bal")),
                    row.ClassList.Contains("coa-group") || row.QuerySelector(".coa-ico")?.TextContent == "📁", li.GetAttribute("data-system") == "1", row.QuerySelector(".state-off") is not null, row.QuerySelector(".coa-info")?.GetAttribute("title"), Actions(row)));
                if (li.Children.FirstOrDefault(c => c.ClassList.Contains("coa-children")) is { } kids) Walk(kids, mine, depth + 1);
            }
        }
        Walk(ul, null, 0);
        return list;
    }

    // ---- Buttons and links ----
    private static bool IsButton(IElement a) => a.ClassList.Contains("btn-sm") || a.ClassList.Contains("btn-new-tenant") || a.ClassList.Contains("btn-primary");

    private static List<Act> Actions(IElement e)
    {
        var list = new List<Act>();
        var printing = new List<Act>();   // several buttons: after the others, so they don't push «➕ جديد» off the screen
        foreach (var x in e.QuerySelectorAll("button,a[href],form"))
        {
            if (x.TagName != "FORM" && x.Closest("form") is not null) continue;
            if (x.TagName == "FORM" && PrintForm(x) is { } prints) { printing.AddRange(prints); continue; }
            var a = x.TagName == "FORM" ? FormAction(x)
                : x.TagName == "A" && !IsButton(x) ? (x.GetAttribute("href")!.StartsWith("tel:") || x.GetAttribute("href")!.Contains("wa.me/") ? Link(x) : null)
                : Button(x);
            if (a is not null) list.Add(a);
        }
        list.AddRange(printing);
        return list;
    }

    private static readonly Regex Modal = new(@"appOpenModal\('([^']*)'\s*,\s*'([^']*)'", RegexOptions.Compiled);

    private static Act? Button(IElement e)
    {
        if (e.TagName == "A") return Link(e);
        string? url = e.GetAttribute("data-own-modal"), title = e.GetAttribute("data-own-title");
        if (url is null && Modal.Match(e.GetAttribute("onclick") ?? "") is { Success: true } m) { url = Regex.Unescape(m.Groups[1].Value); title = m.Groups[2].Value; }
        if ((url = LocalUrl(url)) is null) return null;   // a button of the page's own script (sort, search…)
        return new Act { Kind = "modal", Text = Caption(e), Url = url, Title = Null(title ?? ""), Danger = e.ClassList.Contains("btn-danger") ? true : null, Primary = e.ClassList.Contains("btn-new-tenant") ? true : null };
    }

    private static Act? Link(IElement e)
    {
        var href = e.GetAttribute("href") ?? "";
        if (href.StartsWith("tel:")) return new Act { Kind = "ext", Text = "📞 اتصال", Url = href };
        if (href.StartsWith("https://wa.me/")) return new Act { Kind = "ext", Text = "💬 واتساب", Url = href };
        if (LocalUrl(href) is not string url) return null;
        var q = url.IndexOf('?');
        string path = q < 0 ? url : url[..q], query = q < 0 ? "" : url[q..], action = MobileWebBridge.Action(path);
        var file = path.StartsWith("/Hr/") && action.StartsWith("Attachment") || action.EndsWith("Excel") || action.StartsWith("Csv") || action is "Attachment" or "Receipt" || path.StartsWith("/Accounting/OwnerFiles/Get") || query.Contains("export=excel");
        return new Act
        {
            Kind = MobileWebBridge.IsPrint(path, query) ? "print" : file ? "file" : "link", Text = Caption(e), Url = url,
            Danger = e.ClassList.Contains("btn-danger") ? true : null, Primary = e.ClassList.Contains("btn-new-tenant") ? true : null
        };
    }

    /// <summary>A print button with options (checkboxes): one print button for each choice of them.</summary>
    private static List<Act>? PrintForm(IElement f)
    {
        if (string.Equals(f.GetAttribute("method"), "post", StringComparison.OrdinalIgnoreCase) || LocalUrl(f.GetAttribute("action")) is not string url
            || !MobileWebBridge.IsPrint(url, "") || f.QuerySelector("button") is not { } button) return null;
        static string Q(string? n, string? v) => $"{Uri.EscapeDataString(n ?? "")}={Uri.EscapeDataString(v ?? "")}";
        var kept = f.QuerySelectorAll("input[type=hidden][name]").Where(i => i.GetAttribute("value") is { Length: > 0 }).Select(i => Q(i.GetAttribute("name"), i.GetAttribute("value"))).ToList();
        var options = f.QuerySelectorAll("input[type=checkbox][name]").Select(i => (Query: Q(i.GetAttribute("name"), i.GetAttribute("value")), Label: Text(i.Closest("label")))).ToList();
        Act A(string text, IEnumerable<string> chosen) => new() { Kind = "print", Text = text, Url = kept.Concat(chosen).ToList() is { Count: > 0 } q ? $"{url}?{string.Join('&', q)}" : url };
        var list = new List<Act> { A(Caption(button), Array.Empty<string>()) };
        list.AddRange(options.Select(o => A(o.Label, new[] { o.Query })));
        if (options.Count > 1) list.Add(A(options[0].Label + string.Concat(options.Skip(1).Select(o => " و" + o.Label.Replace("طباعة مع ", ""))), options.Select(o => o.Query)));
        return list;
    }

    /// <summary>A form inside a page: a confirm-and-post button, or a small form of its own (upload, add / rename a بند, a date).</summary>
    private static Act? FormAction(IElement f)
    {
        if (!string.Equals(f.GetAttribute("method"), "post", StringComparison.OrdinalIgnoreCase) || LocalUrl(f.GetAttribute("action")) is not string url) return null;
        var button = f.QuerySelector("button");
        if (button is null) return null;
        var hidden = f.QuerySelectorAll("input[type=hidden]").Where(i => i.HasAttribute("name")).ToDictionary(i => i.GetAttribute("name")!, i => i.GetAttribute("value") ?? "");
        var act = new Act { Kind = "post", Text = Caption(button), Url = url, Confirm = System.Net.WebUtility.HtmlDecode(f.GetAttribute("data-confirm")), Danger = f.HasAttribute("data-danger") ? true : null, Primary = button.ClassList.Contains("btn-new-tenant") ? true : null, Fields = hidden.Count > 0 ? hidden : null };
        var inputs = f.QuerySelectorAll("input:not([type=hidden]),select,textarea").ToList();
        if (inputs.Count == 0) return act;
        if (inputs.All(i => i.HasAttribute("disabled"))) return null;
        act.Kind = "form";
        // An input's own label (around it, for it, or beside it), else the form's first one.
        string Label(IElement i) => i.GetAttribute("type") == "file" ? "الملفات"
            : Null(Text(i.Closest("label"))) ?? (i.Id is { Length: > 0 } id ? Null(Text(f.QuerySelector($"label[for='{id}']"))) : null)
            ?? (i.ParentElement != f ? Null(Text(i.ParentElement!.QuerySelector("label"))) : null) ?? Null(Text(f.QuerySelector("label")))
            ?? i.GetAttribute("aria-label") ?? (i.GetAttribute("name") == "name" ? "اسم البند" : i.GetAttribute("placeholder")) ?? "";
        // data-app-title: the name of the button that opens this form in the app (on the website the form is in the page itself).
        if (f.GetAttribute("data-app-title") is { Length: > 0 } title) act.Text = title;
        else if (act.Text == "حفظ") act.Text = "✏️ تعديل";
        act.Form = new Block
        {
            Type = "form", Mode = "inline", Title = act.Text, Text = act.Confirm, Action = url, Hidden = hidden, Submit = Caption(button),
            Fields = inputs.Select(i => Field(i, Label(i))).ToList()
        };
        return act;
    }

    private static string Caption(IElement e)
    {
        var t = Text(e);
        if (t.Any(char.IsLetter) || t == "❓") return t;
        if (e.GetAttribute("title") is { Length: > 0 } title) return $"{t} {title}".Trim();
        return t switch { "🖨" => "🖨 طباعة", "🗑" => "🗑 حذف", "✏️" => "✏️ تعديل", "📄" => "📄 التفاصيل", _ => t };
    }

    /// <summary>A link the app can follow (one of the bridge's pages), without the host; null otherwise.</summary>
    public static string? LocalUrl(string? url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme.StartsWith("http")) url = u.PathAndQuery + u.Fragment;
        if (!url.StartsWith('/') || url.StartsWith("//")) return null;
        return MobileWebBridge.Allowed(url.Split('?', '#')[0]) ? url : null;
    }

    // ---- Popup forms ----
    private static Block Form(IElement f)
    {
        var b = new Block { Type = "form", Action = LocalUrl(f.GetAttribute("action")), Hidden = new(), Fields = new(), Fills = new(), Extra = new() };
        var bools = f.QuerySelectorAll("input[type=checkbox][name]").Select(i => i.GetAttribute("name")).ToHashSet();
        foreach (var h in f.QuerySelectorAll("input[type=hidden][name]"))
            if (h.GetAttribute("name") != "__Invariant" && h.Closest("[data-own-lines],[data-settle-lines],#manualLines,.salpay") is null && !bools.Contains(h.GetAttribute("name")) && !h.HasAttribute("disabled"))
                b.Hidden[h.GetAttribute("name")!] = h.GetAttribute("value") ?? "";
        b.Errors = Some(f.QuerySelectorAll(".validation-summary-errors li").Select(l => Text(l)).Where(t => t.Length > 0).ToList());

        if (f.QuerySelectorAll("button").LastOrDefault(x => x.GetAttribute("type") == "submit" || x.GetAttribute("onclick")?.StartsWith("manualSave") == true) is { } submit)
        {
            b.Submit = Text(submit);
            b.Danger = submit.GetAttribute("style")?.Contains("--critical") == true ? true : null;
            b.Disabled = submit.HasAttribute("disabled") ? true : null;
        }
        Walk(f, f, b, new());
        Rules(f, b);
        return b;
    }

    /// <summary>What the form's script does when a choice changes (txn / fixed-assets.js / chart of accounts).</summary>
    private static void Rules(IElement f, Block b)
    {
        Dictionary<string, string> Read(string json)
        {
            try { return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!.ToDictionary(p => p.Key.ToLowerInvariant(), p => p.Value.ToString()); } catch { return new(); }
        }
        Dictionary<string, string> FromOptions(IElement? s, Func<IElement, string?> v) =>
            s?.QuerySelectorAll("option").Where(o => o.GetAttribute("value") is { Length: > 0 } && v(o) is not null).ToDictionary(o => o.GetAttribute("value")!.ToLowerInvariant(), o => v(o)!) ?? new();

        if (f.GetAttribute("data-txn-amounts") is { Length: > 2 } amounts)
            foreach (var from in new[] { "AdvanceId", "RewardId" }) b.Fills!.Add(new(from, "Amount", Read(amounts), false, false));
        if (f.GetAttribute("data-lives") is { Length: > 2 } lives && f.QuerySelector("[data-fa-life][readonly]") is null)
            b.Fills!.Add(new("CategoryId", "UsefulLifeMonths", Read(lives), true, false));
        if (f.QuerySelector("[data-fa-dep-asset]") is { } asset)
        {
            decimal D(IElement o, string a) => decimal.TryParse(o.GetAttribute(a), NumberStyles.Any, Inv, out var d) ? d : 0;
            b.Fills!.Add(new("AssetId", "Amount", FromOptions(asset, o => D(o, "data-suggested") > 0 ? Math.Min(D(o, "data-suggested"), D(o, "data-remaining")).ToString("0.00", Inv) : ""), false, true));
        }
        if (f.QuerySelector("select[name=ParentId]") is { } parent && f.QuerySelector("#acctCodeInput") is not null)
        {
            b.Fills!.Add(new("ParentId", "Type", FromOptions(parent, o => o.GetAttribute("data-type") is { } t && Enum.TryParse<RealState.Application.Enums.AccountType>(t, out var e) ? ((int)e).ToString(Inv) : null), false, false));
            if (b.Fields!.FirstOrDefault(x => x.Name == "ParentId") is { } field) field.Lookup = new("/Accounting/ChartOfAccounts/NextCode?parentId=", "code", "Code");
        }
        if (f.GetAttribute("data-txn-expense") == "1" && b.Fields!.FirstOrDefault(x => x.Name == "Amount") is { } amount)
            amount.LockWhen = new() { new() { new("Party", "in", new[] { "Other" }) }, new() { new("CategoryId", "tag", new[] { "1", "2", "3" }) } };
        foreach (var (attr, key) in new[] { ("data-book", "book"), ("data-balance", "balance") })
            if (double.TryParse(f.GetAttribute(attr), NumberStyles.Any, Inv, out var d)) b.Extra![key] = d;
        if (b.Fills!.Count == 0) b.Fills = null;
        if (b.Extra!.Count == 0) b.Extra = null;
    }

    private static List<List<Rule>>? When(IElement e, IElement form)
    {
        var all = new List<List<Rule>>();
        for (var x = e; x is not null && x != form; x = x.ParentElement)
        {
            void One(string f, string op, params string[] v) => all.Add(new() { new(f, op, v) });
            var c = x.ClassList;
            if (x.GetAttribute("data-show-when") is { } sw) { var p = sw.Split('='); One(p[0], "in", p[1].Split(',')); }
            if (x.GetAttribute("data-need") is { } need && form.QuerySelector("[data-own-type]") is not null) One("Type", "tag", need);
            if (c.Contains("txn-party-customer")) One("Party", "in", "Customer");
            if (c.Contains("txn-party-supplier")) One("Party", "in", "Supplier");
            if (c.Contains("txn-party-contractor")) One("Party", "in", "Contractor");
            if (c.Contains("txn-party-other")) One("Party", "in", "Other");
            if (c.Contains("txn-advance")) One("CategoryId", "tag", "1");
            if (c.Contains("txn-reward")) One("CategoryId", "tag", "2");
            if (c.Contains("txn-salary")) One("CategoryId", "tag", "3");
            if (c.Contains("txn-desc")) all.Add(new() { new("Party", "in", new[] { "Customer", "Supplier", "Contractor" }), new("CategoryId", "tag", new[] { "0" }) });
            if (x.HasAttribute("data-fa-cash")) One("AcquisitionMethod", "in", "Cash");
            if (x.HasAttribute("data-fa-opening")) One("AcquisitionMethod", "in", "OpeningBalance");
            if (x.HasAttribute("data-fa-proceeds-safe")) One("Proceeds", "pos");
        }
        return all.Count == 0 ? null : all;
    }

    private static void Walk(IElement e, IElement form, Block b, HashSet<IElement> done)
    {
        foreach (var c in e.Children.ToList())
        {
            if (c.HasAttribute("data-need") && c.GetAttribute("data-need") != "safe" && form.QuerySelector("[data-own-type]") is null) continue;
            if (c.ClassList.Contains("validation-summary-errors") || c.Matches("input[type=hidden],button,template,.settle-foot,.settle-total")) continue;
            void Put(Block x) { x.When = When(c, form); b.Fields!.Add(x); }
            if (c.HasAttribute("data-checks")) Put(Checks(c));
            else if (c.ClassList.Contains("form-panel")) Walk(c, form, b, done);
            else if (c.ClassList.Contains("form-panel-title")) Put(new Block { Type = "heading", Text = Text(c) });
            else if (c.HasAttribute("data-own-lines")) Put(OwnLines(c));
            else if (c.HasAttribute("data-settle-lines")) Put(SettleLines(c));
            else if (c.QuerySelector("#manualLines") is { } manual && c.QuerySelector("form,.form-grid") is null) Put(ManualLines(manual));
            else if (c.ClassList.Contains("txn-salary-lines")) Put(c.QuerySelector(".salpay") is { } s ? Salary(s) : new Block { Type = "salary" });
            else if (c.ClassList.Contains("status-message")) Put(Notice(c));
            else if (c.ClassList.Contains("fa-section")) Put(new Block { Type = "heading", Text = Text(c) });
            else if (c.TagName == "TABLE") Put(Table(c));
            else if (c.ClassList.Contains("field-validation-error")) { if (Text(c) is { Length: > 0 } t) (b.Errors ??= new()).Add(t); }
            else if (c.Matches("input,select,textarea")) Put(Field(c, c.GetAttribute("type") == "checkbox" && Text(c.Closest("label")) is { Length: > 0 } own ? own : c.GetAttribute("placeholder") ?? ""));
            else if (c.Children.Any(x => x.Matches("label") || x.Matches(".sched-mode"))) Group(c, form, b);
            else if (c.QuerySelector("input,select,textarea,.status-message,table,.fa-section,[data-own-lines],[data-settle-lines],.txn-salary-lines,.field-validation-error") is not null) Walk(c, form, b, done);
            else if (Text(c) is { Length: > 0 } t) Put(new Block { Type = "text", Text = t, Tone = Tone(c) });
        }
    }

    /// <summary>One form cell: its label, control(s), hint and error.</summary>
    private static void Group(IElement cell, IElement form, Block b)
    {
        var when = When(cell, form);
        var error = Null(string.Join("\n", cell.QuerySelectorAll(".field-validation-error").Where(x => x.QuerySelector(".field-validation-error") is null).Select(x => Text(x)).Where(t => t.Length > 0)));
        var hint = Null(string.Join("\n", cell.Children.Where(x => x.Matches("span,small,div") && !x.Matches(".field-validation-error,.sched-mode,.txn-salary-lines,[data-mc-asset-info],[data-fa-dep-info],[data-own-hint],#sfFromBal,#acctCodeLabel") && x.QuerySelector("input,select") is null)
            .Select(x => Text(x, ".txn-party-balance")).Where(t => t.Length > 0)));
        var label = Null(Text(cell.Children.FirstOrDefault(x => x.Matches("label.form-label"))));
        Block? last = null;
        void Put(Block x) { x.When = when; b.Fields!.Add(x); last = x; }

        var radios = cell.QuerySelectorAll("input[type=radio]").ToList();
        if (radios.Count > 0)
            Put(new Block
            {
                Type = "choice", Name = radios[0].GetAttribute("name"), Label = label, Value = (radios.FirstOrDefault(r => r.HasAttribute("checked")) ?? radios[0]).GetAttribute("value"),
                Options = radios.Select(r => new Option(r.GetAttribute("value")!, Text(r.ParentElement), null, null)).ToList()
            });
        foreach (var c in cell.QuerySelectorAll("input:not([type=hidden]):not([type=radio]),select,textarea"))
            if (c.Closest(".salpay") is null)
                Put(Field(c, c.GetAttribute("type") == "checkbox" ? Text(c.Closest("label")) : label ?? ""));
        if (cell.QuerySelector("#acctCodeLabel") is not null) Put(new Block { Type = "display", Name = "Code", Label = "الكود (تلقائي)" });
        if (cell.QuerySelector(".txn-salary-lines") is { } sal) { var keep = last; Put(sal.QuerySelector(".salpay") is { } s ? Salary(s) : new Block { Type = "salary" }); last = keep; }
        if (last is null) { if (Text(cell) is { Length: > 0 } t) Put(new Block { Type = "text", Text = t }); return; }
        last.Error = error;
        last.Hint = hint;
        if (cell.QuerySelector("[data-own-amount-label]") is not null)
        {
            last.Label = "المبلغ";
            if (form.QuerySelector("[data-own-type]") is not null) last.Alt = new("متحصلات البيع (0 = بلا متحصلات)", new("Type", "tag", new[] { "proceeds" }));
        }
    }

    /// <summary>A list of checkboxes with one name: several choices of the same field (an option's «on» tag = ticked).</summary>
    private static Block Checks(IElement c)
    {
        var boxes = c.QuerySelectorAll("input[type=checkbox]").ToList();
        return new Block
        {
            Type = "checks", Name = boxes.FirstOrDefault()?.GetAttribute("name"), Label = Text(c.QuerySelector("label.form-label")), Hint = Null(Text(c.QuerySelector("p"))),
            Options = boxes.Select(i => new Option(i.GetAttribute("value") ?? "", Text(i.Closest("label")), i.HasAttribute("checked") ? new[] { "on" } : null, null)).ToList()
        };
    }

    private static Block Field(IElement c, string label)
    {
        var locked = c.HasAttribute("disabled");
        var b = new Block { Name = locked ? null : c.GetAttribute("name"), Label = label, ReadOnly = locked || c.HasAttribute("readonly") ? true : null, Placeholder = Null(c.GetAttribute("placeholder") ?? "") };
        if (c is IHtmlSelectElement)
        {
            b.Type = "select";
            b.Placeholder = null;
            var options = c.QuerySelectorAll("option").ToList();
            b.Options = options.Select(O).ToList();
            b.Value = (options.FirstOrDefault(o => o.HasAttribute("selected")) ?? options.FirstOrDefault())?.GetAttribute("value") ?? "";
            if (c.GetAttribute("data-balance-url") is { } url) b.Lookup = new($"{url}?party={c.GetAttribute("data-party")}&id=", "text", null);
            if (c.GetAttribute("data-lines-url") is { } lines) b.Lookup = new($"{lines}?sheetId=", "salary", null);
            return b;
        }
        b.Value = c.TagName == "TEXTAREA" ? c.TextContent.TrimStart('\r', '\n') : c.GetAttribute("value") ?? "";
        b.Type = c.TagName == "TEXTAREA" ? "multiline" : c.GetAttribute("type") switch
        {
            "number" => "number", "date" => "date", "datetime-local" => "datetime", "checkbox" => "bool", "file" => "file", _ => "text"
        };
        b.Min = c.GetAttribute("min"); b.Max = c.GetAttribute("max");
        if (b.Type == "number" && c.GetAttribute("step") is null) b.Integer = true;
        if (b.Type == "bool") b.Value = c.HasAttribute("checked") ? "true" : "false";
        if (b.Type == "file") { b.Multiple = c.HasAttribute("multiple") ? true : null; b.Accept = c.GetAttribute("accept"); b.Value = null; }
        return b;
    }

    private static Option O(IElement o)
    {
        string? A(string n) => o.GetAttribute(n);
        static string Num(string? v, string f) => decimal.TryParse(v, NumberStyles.Any, Inv, out var d) ? d.ToString(f, AppCulture.Ar) : "0";
        var tags = A("data-kind") is { } k ? new[] { k } : A("data-needs") is { Length: > 0 } n ? n.Split(' ') : null;
        string? info = Null(A("data-hint") ?? "");
        if (A("data-balance-text") is { } bal) info = $"الرصيد المتاح: {bal} ج.م{(o.HasAttribute("data-overdraft") ? " — يُسمح بالسحب على المكشوف" : "")}";
        if (A("data-remaining") is { } rem) info = $"المتبقي للإهلاك (حتى القيمة التخريدية): {Num(rem, "N2")} ج.م{(Num(A("data-suggested"), "N2") is var sug && sug != Num("0", "N2") ? $" · المقترح شهريًا: {sug} ج.م" : "")}";
        if (o.HasAttribute("data-qty"))
            info = string.Join(" · ", new[]
            {
                A("data-category") is { Length: > 0 } cat ? "الفئة: " + cat : null, A("data-serial") is { Length: > 0 } ser ? "الرقم التسلسلي: " + ser : null,
                A("data-qty") is var qty && qty != "1" ? "الكمية: " + qty : null, "تكلفة الوحدة: " + Num(A("data-cost"), "#,##0.##") + " ج.م"
            }.Where(x => x is not null));
        return new(A("value") ?? "", Text(o), tags, info);
    }

    // ---- Lines ----
    private static Dictionary<string, string> Values(IElement row, Func<string, string> key) =>
        row.QuerySelectorAll("input,select,textarea").Where(i => i.HasAttribute("name") && i.GetAttribute("type") != "file")
            .ToDictionary(i => key(i.GetAttribute("name")!), i => Field(i, "").Value ?? "");

    private static string ColName(string name) => name[(name.LastIndexOf('.') + 1)..];

    private static Block OwnLines(IElement box)
    {
        var heads = box.QuerySelectorAll("thead th").Select(h => Text(h)).ToList();
        var template = ((IHtmlTemplateElement)box.QuerySelector("template")!).Content.QuerySelector("tr")!;
        var cols = template.Children.Select((td, i) => td.QuerySelector("input,select") is { } c ? Field(c, heads[i]) : null).OfType<Block>().ToList();
        foreach (var c in cols) c.Name = ColName(c.Name!);
        return new Block
        {
            Type = "lines", Mode = "rows", Name = "Lines", Cols = cols, Add = "إضافة سطر", MinRows = 0,
            Lines = box.QuerySelectorAll("tbody [data-own-row]").Select(r => Values(r, ColName)).ToList(),
            Sums = box.QuerySelectorAll("[data-own-sum]").ToDictionary(s => s.GetAttribute("data-own-sum")! is var k ? char.ToUpperInvariant(k[0]) + k[1..] : "", s => s.GetAttribute("data-own-target") ?? "")
        };
    }

    private static Block SettleLines(IElement box)
    {
        var rows = box.QuerySelectorAll("[data-settle-line]").ToList();
        var cols = rows[0].QuerySelectorAll(".form-grid > div").Select(d => Field(d.QuerySelector("input,select")!, Text(d.QuerySelector("label")))).ToList();
        foreach (var c in cols) c.Name = ColName(c.Name!);
        return new Block { Type = "lines", Mode = "settle", Name = "Lines", Title = "مصروف", Cols = cols, Add = "إضافة مصروف", MinRows = 1, Lines = rows.Select(r => Values(r, ColName)).ToList(), Sums = new() { ["Amount"] = "" } };
    }

    private static Block ManualLines(IElement t)
    {
        var heads = t.QuerySelectorAll("thead th").Select(h => Text(h)).ToList();
        var rows = t.QuerySelectorAll("tbody tr").ToList();
        var cols = rows[0].Children.Select((td, i) => td.QuerySelector("input,select") is { } c ? Field(c, heads[i]) : null).OfType<Block>().ToList();
        foreach (var c in cols) c.Name = ColName(c.Name!);
        return new Block { Type = "lines", Mode = "entry", Name = "payload", Title = "سطر", Cols = cols, Add = "إضافة سطر", MinRows = 2, Lines = rows.Select(r => Values(r, ColName)).ToList(), Sums = new() { ["Debit"] = "", ["Credit"] = "" } };
    }

    private static Block Salary(IElement e) => new()
    {
        Type = "salary", Pays = e.QuerySelectorAll("tbody tr").Select(tr =>
        {
            var pick = tr.QuerySelector(".salpay-pick");
            var amount = tr.QuerySelector(".salpay-amt");
            return new Pay(pick is null ? -1 : int.Parse(Regex.Match(pick.GetAttribute("name")!, @"\d+").Value, Inv), tr.QuerySelector("input[type=hidden]")?.GetAttribute("value") ?? "",
                Text(tr.QuerySelector("strong")), Text(tr.QuerySelector(".muted")), Text(tr.Children[2]), Text(tr.Children[3]), Text(tr.Children[4]), pick is null, pick?.HasAttribute("checked") == true,
                amount?.GetAttribute("value") ?? "", amount?.GetAttribute("data-max") ?? "");
        }).ToList()
    };

    // ---- Text ----
    private static bool IsBadge(IElement e) => e.ClassList.Contains("badge-state") || e.ClassList.Contains("badge-role");
    private static bool Hidden(IElement e) => e.GetAttribute("style")?.Replace(" ", "").Contains("display:none") == true;

    private static List<Badge>? Badges(IElement e) => Some(e.QuerySelectorAll(".badge-state,.badge-role").Select(b => new Badge(Text(b),
        b.ClassList.Contains("state-on") ? "ok" : b.ClassList.Contains("state-off") ? "danger" : b.ClassList.Contains("state-warn") ? "warn" : Tone(b))).Where(b => b.T.Length > 0).ToList());

    private static string? Tone(IElement e)
    {
        var s = (e.GetAttribute("style") ?? "").Replace(" ", "");
        var m = Regex.Match(s, @"(?<![-\w])color:var\(--([\w-]+)");
        return (m.Success ? m.Groups[1].Value : e.ClassList.Contains("tag-up") ? "good" : "") switch
        {
            "critical" => "danger", "good" => "ok", "warning" => "warn", "muted" => "muted", "series-1" => "info", _ => null
        };
    }

    /// <summary>The text a reader sees: buttons, inline forms and what's skipped left out, blocks on their own line.</summary>
    private static string Text(IElement? e, string? skip = null)
    {
        if (e is null) return "";
        var sb = new StringBuilder();
        void Go(INode n)
        {
            foreach (var c in n.ChildNodes)
            {
                if (c is IText t) { sb.Append(Regex.Replace(t.TextContent, @"\s+", " ")); continue; }
                if (c is not IElement x || Hidden(x) || x.TagName is "FORM" or "BUTTON" or "TEMPLATE" or "SELECT" or "INPUT" or "TEXTAREA" || x.TagName == "A" && IsButton(x) || skip is not null && x.Matches(skip)) continue;
                var block = x.TagName is "DIV" or "P" or "LI" or "BR" or "TR";
                if (block) sb.Append('\n');
                Go(x);
                if (block) sb.Append('\n');
            }
        }
        Go(e);
        return Clean(sb.ToString());
    }

    private static string Clean(string s) => string.Join("\n", s.Replace('\u00a0', ' ').Split('\n').Select(l => Regex.Replace(l, @"\s+", " ").Trim()).Where(l => l.Length > 0));
    private static string? Null(string s) => s.Length == 0 ? null : s;
    private static List<T>? Some<T>(List<T> list) => list.Count == 0 ? null : list;
}
