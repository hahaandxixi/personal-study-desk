using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

internal sealed class StudyLibrary
{
    private static readonly Regex MarkdownHeading = new Regex(@"^ {0,3}(#{1,6})(?:[ \t]+|$)");
    private static readonly Regex MarkdownFence = new Regex(@"^ {0,3}(`{3,}|~{3,})(.*)$");
    private readonly string cachePath;

    public StudyLibrary(string cachePath) { this.cachePath = cachePath; }

    public AgentSource[] Find(string root, string query, out bool cacheAvailable)
    {
        cacheAvailable = false;
        var matches = new List<MatchSource>();
        var search = new StudyQuery(query);
        string exactQuery = NormalizeExactName((query ?? "").Trim());
        if (exactQuery.Length == 0) return new AgentSource[0];
        bool hasTerms = search.Terms.Length > 0;
        StudyPageCache cache = null;
        bool refreshNeeded = false;
        try
        {
            if (!StudyPaths.SafeRoot(root)) return new AgentSource[0];
            bool cacheMissing = hasTerms && !File.Exists(cachePath);
            try
            {
                if (hasTerms && !cacheMissing && StudyPaths.NoReparsePoints(cachePath))
                {
                    cache = new StudyPageCache(cachePath, root, search.Terms);
                    cacheAvailable = true;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            foreach (string path in StudyPaths.Files(root))
            {
                try
                {
                    if (!StudyPaths.SafeFile(root, path)) continue;
                    string ext = Path.GetExtension(path).ToLowerInvariant();
                    string fileName = Path.GetFileName(path);
                    string stem = Path.GetFileNameWithoutExtension(path);
                    string title = stem;
                    if (ext == ".py")
                        title = Path.GetFileName(Path.GetDirectoryName(path)) + "/" + fileName;
                    string relative = path.Substring(root.Length).Replace('\\', '/');
                    int exactRank = ExactNameEquals(exactQuery, relative) ? 2 : 0;
                    if (exactRank == 0 && (ExactNameEquals(exactQuery, fileName) ||
                        ExactNameEquals(exactQuery, stem) || (ext == ".py" &&
                        (ExactNameEquals(exactQuery, title) ||
                         ExactNameEquals(exactQuery, title.Substring(0, title.Length - ext.Length))))))
                        exactRank = 1;
                    if (!hasTerms && exactRank == 0) continue;
                    var file = new FileInfo(path);
                    var match = new MatchSource
                    {
                        ExactRank = exactRank,
                        Length = file.Length,
                        Modified = new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
                        Source = new AgentSource { Path = path, Title = title }
                    };
                    int titleScore = hasTerms ? search.Score(title) : 0;
                    if (titleScore > 0 || exactRank > 0)
                    {
                        match.Score = titleScore;
                        match.Source.Location = "资料目录";
                        match.Source.Preview = "资料目录 · " + relative;
                    }
                    if (!hasTerms)
                    {
                        matches.Add(match);
                        continue;
                    }
                    if (ext == ".pdf")
                    {
                        if (cacheMissing) refreshNeeded = true;
                        if (cache != null)
                        {
                            try
                            {
                                bool isCurrent;
                                var pages = cache.Read(relative, match.Length, match.Modified, out isCurrent);
                                if (!isCurrent) refreshNeeded = true;
                                foreach (var page in pages)
                                {
                                    int score = search.Score(page.Text);
                                    if (score == 0 || EvidenceScore(titleScore, score) <= match.Score) continue;
                                    match.Score = EvidenceScore(titleScore, score);
                                    match.Source.Location = String.Format(CultureInfo.InvariantCulture, "第 {0} 页", page.Number);
                                    match.Source.Preview = match.Source.Location + "\n" + search.Preview(page.Text, 400);
                                }
                            }
                            catch (IOException)
                            {
                                cache.Dispose();
                                cache = null;
                                cacheAvailable = false;
                            }
                        }
                    }
                    else if (ext != ".py")
                    {
                        try { ReadTextMatch(path, ext, search, titleScore, match); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                        catch (InvalidDataException) { }
                        catch (DecoderFallbackException) { }
                        catch (XmlException) { }
                    }
                    if (match.Score > 0 || exactRank > 0) matches.Add(match);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally { if (cache != null) cache.Dispose(); }
        if (refreshNeeded) StudyCacheRefresh.Queue(root, cachePath);

        var results = new List<AgentSource>(3);
        var titles = new HashSet<string>(StringComparer.Ordinal);
        var previews = new HashSet<string>(StringComparer.Ordinal);
        foreach (var match in matches.OrderByDescending(item => item.ExactRank)
            .ThenByDescending(item => item.Score)
            .ThenBy(item => item.Source.Path, StringComparer.OrdinalIgnoreCase))
        {
            AgentSource source = match.Source;
            if (!StillCurrent(root, match)) continue;
            string titleKey = Fingerprint(Regex.Replace(source.Title,
                @"(?i)(?:[\s_-]*(?:副本|copy)|\s*[（(]\d+[）)])+$", ""));
            string previewKey = source.Location == "资料目录" ? "" : Fingerprint(
                source.Location.EndsWith(" 页", StringComparison.Ordinal)
                    ? source.Preview.Substring(source.Location.Length) : source.Preview);
            if (match.ExactRank == 0 && ((titleKey.Length >= 5 && titles.Contains(titleKey)) ||
                (previewKey.Length >= 18 && previews.Contains(previewKey)))) continue;
            titles.Add(titleKey);
            previews.Add(previewKey);
            results.Add(source);
            if (results.Count == 3) break;
        }
        return results.ToArray();
    }

    private static string NormalizeExactName(string value)
    {
        return value.Normalize(NormalizationForm.FormKC).Replace('\\', '/');
    }

    private static bool ExactNameEquals(string query, string name)
    {
        return String.Equals(query, NormalizeExactName(name), StringComparison.OrdinalIgnoreCase);
    }

    private static bool StillCurrent(string root, MatchSource match)
    {
        try
        {
            if (!StudyPaths.SafeFile(root, match.Source.Path)) return false;
            var file = new FileInfo(match.Source.Path);
            return file.Length == match.Length &&
                new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds() == match.Modified;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static string Fingerprint(string value)
    {
        return Regex.Replace(StudyPaths.Normalize(value), @"[\W_]+", "");
    }

    private static int EvidenceScore(int title, int body) { return 2 * title + 2 * body + 4; }

    private static void ReadTextMatch(string path, string ext, StudyQuery search, int titleScore, MatchSource match)
    {
        string[] lines = ext == ".docx" ? StudyDocument.ReadDocxLines(path) : StudyDocument.ReadPlainLines(path);
        if (lines == null) return;
        if (String.Equals(Path.GetFileName(path), "代码解读导师交接指南.md", StringComparison.OrdinalIgnoreCase))
            ExcludeHistoricalSections(lines);
        int bestLine = -1;
        int bestBody = 0;
        int firstLine = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            if (String.IsNullOrWhiteSpace(lines[i])) continue;
            if (firstLine < 0) firstLine = i;
            int score = search.Score(lines[i]);
            if (score <= bestBody) continue;
            bestBody = score;
            bestLine = i;
        }
        if (bestLine < 0 && titleScore > 0) bestLine = firstLine;
        if (bestLine < 0) return;
        int lastLine = bestLine;
        string preview = search.Preview(lines[bestLine], 420);
        while (lastLine + 1 < lines.Length && lastLine - bestLine < 2)
        {
            string next = lines[lastLine + 1].Trim();
            if (next.Length == 0 || next.StartsWith("#") || preview.Length + next.Length + 1 > 420) break;
            preview += "\n" + next;
            lastLine++;
        }
        match.Score = EvidenceScore(titleScore, bestBody);
        match.Source.Location = bestLine == lastLine ? "第 " + (bestLine + 1) + " 行"
            : "第 " + (bestLine + 1) + "–" + (lastLine + 1) + " 行";
        if (ext == ".docx") match.Source.Location += "（DOCX 提取文本）";
        match.Source.Preview = preview;
    }

    private static void ExcludeHistoricalSections(string[] lines)
    {
        bool historical = false;
        string fence = null;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            Match marker = MarkdownFence.Match(line);
            if (marker.Success)
            {
                string delimiter = marker.Groups[1].Value;
                if (fence == null) fence = delimiter;
                else if (delimiter[0] == fence[0] && delimiter.Length >= fence.Length &&
                    String.IsNullOrWhiteSpace(marker.Groups[2].Value)) fence = null;
            }
            else if (fence == null)
            {
                Match heading = MarkdownHeading.Match(line);
                if (heading.Success && heading.Groups[1].Length <= 3)
                    historical = heading.Groups[1].Length == 3 &&
                        line.Substring(heading.Length).StartsWith("历史断点", StringComparison.Ordinal);
            }
            if (historical) lines[i] = "";
        }
    }

    private sealed class MatchSource
    {
        public AgentSource Source;
        public int ExactRank;
        public int Score;
        public long Length;
        public long Modified;
    }
}

internal static class StudyDocument
{
    private const int MaxTextBytes = 1024 * 1024;
    private const int MaxXmlBytes = 2 * MaxTextBytes;

    public static string[] ReadPlainLines(string path)
    {
        using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (input.Length > MaxTextBytes) return null;
            using (var reader = new StreamReader(input, new UTF8Encoding(false, true)))
            {
                var lines = new List<string>();
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Any(c => Char.IsControl(c) && c != '\t')) return null;
                    lines.Add(line);
                }
                return lines.ToArray();
            }
        }
    }

    public static string[] ReadDocxLines(string path)
    {
        const string word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        const string strictWord = "http://purl.oclc.org/ooxml/wordprocessingml/main";
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (stream.Length > 24L * MaxTextBytes) return null;
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                ZipArchiveEntry content = zip.GetEntry("word/document.xml");
                if (content == null || content.Length > MaxXmlBytes) return null;
                using (var input = content.Open())
                using (var reader = XmlReader.Create(input, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxXmlBytes
                }))
                {
                    var lines = new List<string>();
                    var paragraph = new StringBuilder();
                    int depth = -1;
                    bool read = reader.Read();
                    while (read)
                    {
                        if (reader.NamespaceURI == word || reader.NamespaceURI == strictWord)
                        {
                            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "p" && depth < 0)
                            {
                                if (reader.IsEmptyElement) lines.Add("");
                                else depth = reader.Depth;
                            }
                            else if (depth >= 0 && reader.NodeType == XmlNodeType.Element && reader.LocalName == "t")
                            {
                                paragraph.Append(reader.ReadElementContentAsString().Replace('\r', ' ').Replace('\n', ' '));
                                read = !reader.EOF;
                                continue;
                            }
                            else if (depth >= 0 && reader.NodeType == XmlNodeType.Element &&
                                (reader.LocalName == "tab" || reader.LocalName == "br"))
                                paragraph.Append(' ');
                            else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "p" && depth == reader.Depth)
                            {
                                lines.Add(paragraph.ToString());
                                paragraph.Clear();
                                depth = -1;
                            }
                        }
                        read = reader.Read();
                    }
                    return lines.ToArray();
                }
            }
        }
    }
}

internal sealed class StudyQuery
{
    private static readonly Regex Words = new Regex(
        @"[a-z][+*]?[\u3400-\u9fff]+|[a-z0-9][a-z0-9_]*(?:\+\+|#)?|[\u3400-\u9fff]{2,}");
    private static readonly Regex TopicSuffix = new Regex(
        @"^(.{2,}?)(?:学习资料|课程资料|学习笔记|入门教程|讲义|资料|教程|例题|课程|练习|入门)$");
    private static readonly Regex HanSpace = new Regex(@"(?<=[\u3400-\u9fff])\s+(?=[\u3400-\u9fff])");
    private static readonly Regex Leading = new Regex(
        @"^(?:(?:请问|麻烦|帮我|给我|我想|想了解|介绍一下|请|查找|查询|搜索|找一找|" +
        @"查学习资料|查资料|找资料|搜一下|能不能|能否|有没有|能给|可不可以|想知道|" +
        @"讲解|解释|介绍|总结|整理|判断)\s*[：:]?\s*)+");
    private static readonly Regex QuestionWords = new Regex(
        "是什么意思|是什么|什么是|怎么办|怎么|如何|为什么|有哪些|有什么|什么|" +
        "在哪里|哪里|的区别|的用法|的计算|的例子|区别|分别是|相关的|一下|" +
        @"(?<=[\u3400-\u9fff]{2})(?:的|与|(?<!调)和)(?=[\u3400-\u9fff]{2})");
    private static readonly HashSet<string> Noise = new HashSet<string>(StringComparer.Ordinal)
    {
        "资料", "学习", "文档", "文件", "笔记", "课程", "内容", "问题", "概念", "方法", "原理",
        "基础", "知识", "知识库", "入门", "指南", "教程", "教学", "说明", "复习", "例子",
        "例题", "示例", "练习", "步骤", "本地资料", "相关资料", "学习资料", "所有资料", "参考资料",
        "课程资料", "本地学习资料", "学习笔记", "学习文档", "入门教程", "基础知识",
        "使用", "用法", "证明", "说明一下", "帮忙",
        "study", "learning", "guide", "tutorial", "notes", "document", "example", "examples",
        "pdf", "docx", "markdown", "the", "how", "what", "when", "can", "you", "and", "for",
        "with", "this", "from", "about", "show", "find", "please", "explain"
    };

    public readonly Term[] Terms;

    public StudyQuery(string input)
    {
        input = (input ?? "").Trim();
        if (input.Length > 512) input = input.Substring(0, Char.IsHighSurrogate(input[511]) ? 511 : 512);
        string cleaned = QuestionWords.Replace(Leading.Replace(StudyPaths.Normalize(input), ""), " ");
        var primary = Words.Matches(cleaned).Cast<Match>()
            .Select(match => match.Value.Trim('_'))
            .Where(value => !Noise.Contains(value))
            .Select(value => TopicSuffix.Replace(value, "$1"))
            .Where(value => value.Length >= 2 && !Noise.Contains(value) && !value.All(Char.IsDigit))
            .Distinct(StringComparer.Ordinal).Take(8).ToArray();
        var terms = primary.Select(value => new Term
        {
            Text = value, Han = value.Any(IsHan), Weight = value.Any(IsHan) ? 8 + Math.Min(8, value.Length) : 10
        }).ToList();
        foreach (string phrase in primary.Where(word => IsHan(word[0]) && word.Length >= 6))
        {
            for (int i = 0; i + 5 <= phrase.Length && terms.Count < 18; i++)
            {
                string piece = phrase.Substring(i, 5);
                if (!terms.Any(term => term.Text == piece))
                    terms.Add(new Term { Text = piece, Han = true, Weight = 5, Partial = true });
            }
        }
        Terms = terms.ToArray();
    }

    public int Score(string text)
    {
        string normalized = SearchText(text);
        int exact = 0;
        int partial = 0;
        foreach (Term term in Terms)
        {
            if (Hit(normalized, term) < 0) continue;
            if (term.Partial) partial++;
            else exact += term.Weight;
        }
        return exact > 0 ? exact : partial > 0 ? 4 + Math.Min(4, partial) : 0;
    }

    public string Preview(string text, int limit)
    {
        text = text.Trim();
        if (text.Length <= limit) return text;
        int hit = FirstHit(text.ToLowerInvariant());
        if (hit < 0)
        {
            string normalized = HanSpace.Replace(text.Normalize(NormalizationForm.FormKC), "");
            hit = FirstHit(normalized.ToLowerInvariant());
            if (hit >= 0) text = normalized;
        }
        if (text.Length <= limit) return text;
        int start = Math.Max(0, hit - 70);
        int length = Math.Min(limit - 2, text.Length - start);
        if (start > 0 && Char.IsLowSurrogate(text[start])) start--;
        if (Char.IsHighSurrogate(text[start + length - 1])) length--;
        return (start > 0 ? "…" : "") + text.Substring(start, length).Trim() +
            (start + length < text.Length ? "…" : "");
    }

    private int FirstHit(string text)
    {
        foreach (Term term in Terms)
        {
            int hit = Hit(text, term);
            if (hit >= 0) return hit;
        }
        return -1;
    }

    private static string SearchText(string text) { return HanSpace.Replace(StudyPaths.Normalize(text), ""); }
    private static bool IsHan(char c) { return c >= '\u3400' && c <= '\u9fff'; }
    private static bool Identifier(char c) { return (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '+' || c == '#'; }

    private static int Hit(string field, Term term)
    {
        int start = 0;
        while (start < field.Length)
        {
            int hit = field.IndexOf(term.Text, start, StringComparison.Ordinal);
            if (hit < 0) break;
            int end = hit + term.Text.Length;
            if (term.Han || ((hit == 0 || !Identifier(field[hit - 1])) &&
                (end == field.Length || !Identifier(field[end])))) return hit;
            start = hit + 1;
        }
        return -1;
    }

    public sealed class Term
    {
        public string Text;
        public int Weight;
        public bool Han;
        public bool Partial;
    }
}
