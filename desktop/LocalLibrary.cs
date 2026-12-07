using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

[DataContract]
internal sealed class AgentSource
{
    [DataMember(EmitDefaultValue = false)] public string ChatId;
    [DataMember(EmitDefaultValue = false)] public int TurnNumber;
    [DataMember] public string Title;
    [DataMember] public string Path;
    [DataMember] public string Location;
    [DataMember(EmitDefaultValue = false)] public string Url;

    public static bool PublicLink(string value)
    {
        Uri uri;
        return Uri.TryCreate(value, UriKind.Absolute, out uri) && (uri.Scheme == "https" || uri.Scheme == "http")
            && uri.UserInfo.Length == 0 && uri.IsDefaultPort && uri.HostNameType == UriHostNameType.Dns
            && uri.Host.Contains(".") && !uri.IsLoopback && !uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
    }
    [DataMember] public string Preview;
    [DataMember] public string NodeId;

    public bool CanOpen
    {
        get
        {
            if (String.IsNullOrEmpty(Path) || !System.IO.Path.IsPathRooted(Path) ||
                !new[] { ".md", ".txt", ".py", ".cs", ".java", ".json", ".pdf", ".docx", ".pptx" }
                    .Contains(System.IO.Path.GetExtension(Path), StringComparer.OrdinalIgnoreCase)) return false;
            try { return StudyPaths.NoReparsePoints(System.IO.Path.GetFullPath(Path)) && File.Exists(Path); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}

internal sealed class LocalLibrary
{
    private readonly KnowledgeCatalog catalog;
    private readonly string indexPath;
    private readonly StudyLibrary study;

    public LocalLibrary(KnowledgeCatalog catalog, string indexPath)
    {
        this.catalog = catalog;
        this.indexPath = indexPath;
        study = new StudyLibrary(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(indexPath)), "study-pages.sqlite3"));
    }

    public AgentSource[] FindStudy(string query)
    {
        string root = catalog.CurrentKnowledgeDirectory;
        bool cacheAvailable;
        AgentSource[] sources = study.Find(root, query, out cacheAvailable);
        return catalog.CurrentKnowledgeDirectory == root ? sources : new AgentSource[0];
    }

    public AgentSource ReadMemorySection(string section, out string hint)
    {
        const string name = "Game Theory.md";
        string path = Path.Combine(catalog.CurrentKnowledgeDirectory, name);
        hint = "当前知识库没有可读取的长期记忆文件 " + name + "。";
        if (!StudyPaths.NoReparsePoints(path) || !File.Exists(path)) return null;

        string[] lines = File.ReadAllLines(path, Encoding.UTF8);
        var headings = Enumerable.Range(0, lines.Length).Where(i => lines[i].StartsWith("## ")).ToList();
        if (lines.Length == 0) { hint = "本地记忆文件为空。"; return null; }
        if (headings.Count == 0) headings.Add(0);
        string[] titles = headings.Select(i => lines[i].StartsWith("## ") ? lines[i].Substring(3).Trim() : "全文").ToArray();
        int selected = Array.FindIndex(titles, title => String.Equals(title, section.Trim(), StringComparison.OrdinalIgnoreCase));
        if (selected < 0)
        {
            hint = "本地记忆章节如下。请选择与问题相关的一个标题，再调用 read_local_memory 读取原文：\n" + String.Join("\n", titles);
            return null;
        }
        int start = headings[selected];
        int end = selected + 1 == headings.Count ? lines.Length : headings[selected + 1];
        while (end > start + 1 && String.IsNullOrWhiteSpace(lines[end - 1])) end--;
        return new AgentSource { Title = name + " · " + titles[selected], Path = path,
            Location = name + " · 第 " + (start + 1) + "–" + end + " 行",
            Preview = String.Join("\n", lines, start, end - start) };
    }

    public bool HasCourseFiles
    {
        get { KnowledgeNode bank; return catalog.ById.TryGetValue("question-bank", out bank) && bank.CourseFiles != null && bank.CourseFiles.Length > 0; }
    }

    public AgentSource[] FindCourse(string query)
    {
        var search = new StudyQuery(query);
        KnowledgeNode bank = catalog.ById["question-bank"];
        Excerpt source = catalog.ReadSource(bank.Source);
        if (!source.CanOpen || source.Issue.Length > 0) throw new IOException(source.Issue);
        string root = Path.GetDirectoryName(source.FilePath) + Path.DirectorySeparatorChar;
        var matches = new List<RankedSource>();
        foreach (string name in bank.CourseFiles)
        {
            string file = Path.GetFullPath(Path.Combine(root, name));
            if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !StudyPaths.NoReparsePoints(file) || !File.Exists(file)) continue;
            RankedSource best = null;
            foreach (AgentSource item in CoursePassages(file))
            {
                int score = search.Score(item.Preview);
                if (score > 0 && (best == null || best.Score < score))
                    best = new RankedSource { Score = score, Source = item };
            }
            if (best != null) matches.Add(best);
        }
        return matches.OrderByDescending(hit => hit.Score).GroupBy(hit => Path.GetExtension(hit.Source.Path), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First().Source).ToArray();
    }

    private static IEnumerable<AgentSource> CoursePassages(string file)
    {
        string title = Path.GetFileName(file);
        if (file.EndsWith(".java", StringComparison.OrdinalIgnoreCase))
        {
            string[] lines = File.ReadAllLines(file, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i += 8)
            {
                int end = Math.Min(i + 14, lines.Length);
                yield return new AgentSource { Title = title, Path = file, Location = title + "  ·  第 " + (i + 1) + "–" + end + " 行",
                    Preview = String.Join("\n", lines, i, end - i) };
            }
        }
        else if (file.EndsWith(".pptx", StringComparison.OrdinalIgnoreCase))
        {
            using (var stream = File.OpenRead(file))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                var slides = ReadXml(zip.GetEntry("ppt/presentation.xml"));
                var rels = ReadXml(zip.GetEntry("ppt/_rels/presentation.xml.rels")).DocumentElement.ChildNodes.OfType<XmlElement>()
                    .ToDictionary(rel => rel.GetAttribute("Id"), rel => rel.GetAttribute("Target"));
                int page = 0;
                foreach (XmlElement slide in slides.GetElementsByTagName("sldId", "*"))
                {
                    page++;
                    string id = slide.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships");
                    string path = new Uri(new Uri("https://ppt.invalid/ppt/presentation.xml"), rels[id]).AbsolutePath.TrimStart('/');
                    var xml = ReadXml(zip.GetEntry(path));
                    string content = String.Join("\n", xml.GetElementsByTagName("p", "http://schemas.openxmlformats.org/drawingml/2006/main")
                        .OfType<XmlElement>().Select(p => p.InnerText).Where(t => t.Length > 0));
                    yield return new AgentSource { Title = title, Path = file, Location = title + "  ·  第 " + page + " 页", Preview = content };
                }
            }
        }
    }

    private static XmlDocument ReadXml(ZipArchiveEntry entry)
    {
        if (entry == null) throw new InvalidDataException("课件缺少幻灯片内容。");
        var xml = new XmlDocument { XmlResolver = null };
        using (Stream input = entry.Open()) xml.Load(input);
        return xml;
    }

    public AgentSource[] Find(string query, out bool indexAvailable)
    {
        string[] terms = Terms(query);
        var matches = new List<RankedSource>();
        foreach (var node in catalog.ById.Values.Where(node => node.Source != null))
        {
            string heading = node.Title + " " + String.Join(" ", node.Keywords ?? new string[0]);
            int score = Score(query, terms, heading, node.Summary);
            if (score == 0) continue;
            Excerpt excerpt = catalog.ReadSource(node.Source);
            if (excerpt.Issue.Length == 0)
                matches.Add(new RankedSource { Score = score + 10, Source = new AgentSource {
                    Title = node.Title, Path = excerpt.FilePath, Location = excerpt.Location,
                    Preview = TrimPreview(excerpt.Text, terms), NodeId = node.Id
                }});
        }
        indexAvailable = File.Exists(indexPath);
        if (indexAvailable)
        {
            try
            {
                foreach (var row in IndexedExcerpts.Read(indexPath))
                {
                    if (!catalog.UsesDefaultKnowledgeDirectory && row[7] == "knowledge") continue;
                    int score = Score(query, terms, row[0] + " " + row[1], row[2]);
                    if (score == 0) continue;
                    matches.Add(new RankedSource { Score = score, Source = new AgentSource {
                        Title = String.IsNullOrWhiteSpace(row[1]) ? row[0] : row[1], Path = row[3],
                        Location = IndexedLocation(row), Preview = TrimPreview(row[2], terms)
                    }});
                }
            }
            catch (IOException) { indexAvailable = false; }
        }
        return matches.OrderByDescending(entry => entry.Score)
            .GroupBy(entry => entry.Source.Path, StringComparer.OrdinalIgnoreCase).Select(group => group.First().Source).Take(3).ToArray();
    }

    private static string IndexedLocation(string[] row)
    {
        string range = row[4].Length > 0 ? "第 " + row[4] + "–" + row[5] + " 行" : row[6];
        return row[3] + (range.Length > 0 ? "  ·  " + range : "") + "  ·  索引摘录";
    }

    private static string[] Terms(string query)
    {
        string cleaned = Regex.Replace(query, "帮我|一下|请问|什么|怎么|如何|为什么|从哪里|的|了吗|是什么|哪里", " ");
        var terms = new List<string>();
        foreach (Match match in Regex.Matches(cleaned, @"[A-Za-z0-9_]{2,}|[\u3400-\u9fff]{2,}"))
        {
            terms.Add(match.Value);
            if (match.Value[0] < '\u3400' || match.Length <= 3) continue;
            for (int i = 0; i + 2 <= match.Length; i++) terms.Add(match.Value.Substring(i, 2));
        }
        return terms.Distinct(StringComparer.OrdinalIgnoreCase).Take(24).ToArray();
    }

    private static bool Includes(string text, string value) { return text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0; }

    private static int Score(string query, string[] terms, string heading, string body)
    {
        int hits = terms.Count(term => Includes(heading, term) || Includes(body, term));
        if (hits == 0 && !Includes(heading, query) && !Includes(body, query)) return 0;
        return (Includes(heading, query) ? 42 : 0) + (Includes(body, query) ? 18 : 0)
            + terms.Sum(term => Includes(heading, term) ? 8 : Includes(body, term) ? 3 : 0);
    }

    private static string TrimPreview(string text, string[] terms)
    {
        if (text.Length <= 420) return text.Trim();
        int hit = terms.Select(term => text.IndexOf(term, StringComparison.OrdinalIgnoreCase)).Where(index => index >= 0).DefaultIfEmpty(0).Min();
        int start = Math.Max(0, hit - 100);
        int length = Math.Min(420, text.Length - start);
        return (start > 0 ? "…" : "") + text.Substring(start, length).Trim() + (start + length < text.Length ? "…" : "");
    }

    private sealed class RankedSource
    {
        public int Score;
        public AgentSource Source;
    }
}

internal static class IndexedExcerpts
{
    public static IEnumerable<string[]> Read(string path)
    {
        IntPtr database = IntPtr.Zero;
        IntPtr statement = IntPtr.Zero;
        try
        {
            Require(sqlite3_open_v2(Utf8(path), out database, 1, IntPtr.Zero));
            const string query = "SELECT title, heading, body, path, line_start, line_end, locator, kind FROM excerpts";
            Require(sqlite3_prepare_v2(database, Utf8(query), -1, out statement, IntPtr.Zero));
            int state;
            while ((state = sqlite3_step(statement)) == 100)
            {
                var row = new string[8];
                for (int i = 0; i < row.Length; i++)
                {
                    IntPtr value = sqlite3_column_text(statement, i);
                    int size = sqlite3_column_bytes(statement, i);
                    var bytes = new byte[size];
                    if (size > 0) Marshal.Copy(value, bytes, 0, size);
                    row[i] = Encoding.UTF8.GetString(bytes);
                }
                yield return row;
            }
            if (state != 101) Require(state);
        }
        finally
        {
            if (statement != IntPtr.Zero) sqlite3_finalize(statement);
            if (database != IntPtr.Zero) sqlite3_close(database);
        }
    }

    private static byte[] Utf8(string value) { return Encoding.UTF8.GetBytes(value + '\0'); }
    private static void Require(int code) { if (code != 0) throw new IOException("暂时无法读取资料索引（" + code + "）。"); }

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_open_v2(byte[] file, out IntPtr database, int flags, IntPtr vfs);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_prepare_v2(IntPtr database, byte[] query, int length, out IntPtr statement, IntPtr tail);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_step(IntPtr statement);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_column_bytes(IntPtr statement, int column);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_finalize(IntPtr statement);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_close(IntPtr database);
}
