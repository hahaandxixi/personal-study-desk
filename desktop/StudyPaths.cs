using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

internal static class StudyPaths
{
    private const FileAttributes ExcludedAttributes =
        FileAttributes.Hidden | FileAttributes.ReparsePoint | FileAttributes.Temporary;
    private static readonly HashSet<string> PdfFolders = new HashSet<string>(StringComparer.Ordinal)
    {
        "00-知识库治理", "01-学习管理", "02-考研", "03-计算机技术与ai",
        "04-项目与职业发展", "05-运动科学", "90-独立工具与模板",
        "考研数学课程资料", "rag与agent", "pdf"
    };
    // Keep the PDF name/path policy in sync with study_desk.study_pages.
    private static readonly Regex PrivateName = new Regex(
        "resume|curriculumvitae|coverletter|candidate|recruit|jobapplication|" +
        "简历|簡歷|履历|履歷|候选人|候选者|应聘者|投递记录|人才库|个人资料|求职信|求职材料");
    private static readonly Regex Sensitive = new Regex(
        "凭据|密码|密钥|令牌|身份证|聊天记录|对话历史|credential|" +
        "apikey|password|passwd|privatekey|secrets?|chathistory|chatlog|" +
        "accesstoken|refreshtoken|authtoken|bearertoken|workbenchsettings");
    private static readonly HashSet<string> CredentialNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "auth", "token", "tokens", "key", "keys", "cookies", "appsettings"
    };
    private static readonly Regex Cv = new Regex(@"(?:^|[^\w]|_)(?:c[\W_]*vs?\d*|curriculum vitae)(?:$|[^\w]|_)");
    private static readonly Regex Archive = new Regex(@"^archives?(?:\d|[_. -]|$)");
    private static readonly Regex Temp = new Regex(
        @"^(?:temps?|tmp|temporary|caches?|backups?)(?:\d|[_. -]|$)|" +
        @"(?:[_. -](?:archive|temp|tmp|cache|backup)|临时|备份)$");
    private static readonly Regex Role = new Regex(
        "工程师|分析师|设计师|开发岗|实习生|求职|应聘|招聘|投递|" +
        @"(?:developer|engineer)\d*$|internship|jobseeker|" +
        "(?:算法|前端|后端|测试|数据分析|产品|运营|运维|java|python|开发)实习");
    private static readonly Regex NamedRole = new Regex(
        @"(?:[_. -](?:前端开发|后端开发|全栈开发|软件开发|数据分析|前端|后端|" +
        @"frontend|backend)(?:$|[_. -]|\d)|数据科学家|产品经理|应届生|" +
        @"^[\u3400-\u9fff]{2,4}(?:前端开发|后端开发|全栈开发|软件开发)$)");
    private static readonly Regex Teaching = new Regex(
        @"^(?:技术岗求职学习文档careerproof版(?:修订版|修订稿|v[0-9]+)?|" +
        @"(?:如何|怎么|怎样|教你)(?:写|撰写|优化|修改|制作)(?:技术岗|个人|求职)?简历" +
        @"(?:教程|指南|讲义|课程|练习)?|" +
        @"(?:技术岗|求职|个人|校招|计算机|程序员|英文|中文)?简历" +
        @"(?:项目描述|项目经历)?(?:写作|撰写|编写|制作|修改|优化|写法|训练|教学|教程|指南|模板)" +
        @"(?:教程|指南|手册|文档|讲义|练习|训练|模板|示范|课程|入门|教学|v[0-9]+|[0-9]+)*|" +
        @"(?:技术岗|求职|校招|程序员|前端|后端|算法|数据分析|开发|测试|java|python|" +
        @"工程师|软件工程师|面试|编程|技术|计算机){0,3}" +
        @"面试(?:指南|教程|讲义|题库|手册|训练|学习文档|复习资料|八股文)" +
        @"(?:v[0-9]+|[0-9]+|版)*)$");
    private static readonly Regex TeachingDirectory = new Regex(
        @"^(?:(?:技术岗|校招|个人|程序员|计算机)?(?:求职(?:与?面试)?|简历(?:写作|撰写|优化|与面试)|面试与求职)" +
        @"(?:学习文档|学习资料|学习指南|指南|指导|教程|讲义|课程)|" +
        @"(?:resume(?:writing)?|jobsearch|jobapplication|interview)guides?)$");

    public static string Normalize(string text) { return text.Normalize(NormalizationForm.FormKC).ToLowerInvariant(); }

    private static bool Excluded(string name, bool directory, bool topLevel, bool ancestor)
    {
        name = Normalize(name);
        if (!ancestor && (name.StartsWith(".") || name.StartsWith("~") || name.StartsWith("$"))) return true;
        string stem = directory ? name : Path.GetFileNameWithoutExtension(name);
        string compact = Regex.Replace(stem, @"[\W_]+", "");
        if ((topLevel && compact == "机器学习") || Cv.IsMatch(stem) ||
            Sensitive.IsMatch(compact) || CredentialNames.Contains(compact)) return true;
        string nameWithoutPrefix = stem.TrimStart('_', '-', ' ');
        if (Archive.IsMatch(nameWithoutPrefix) || compact == "归档" || compact == "存档") return true;
        if (!ancestor && (compact == "temp" || compact == "tmp" || compact == "backup" ||
            compact == "cache" || compact == "备份" || compact == "临时" || Temp.IsMatch(nameWithoutPrefix))) return true;
        if (Teaching.IsMatch(compact) && !(directory && compact.EndsWith("简历模板", StringComparison.Ordinal))) return false;
        if (directory && TeachingDirectory.IsMatch(compact)) return false;
        return PrivateName.IsMatch(compact) || Role.IsMatch(compact) || NamedRole.IsMatch(stem);
    }

    public static bool NoReparsePoints(string path)
    {
        string volume = Path.GetPathRoot(path);
        if (volume == null || !Regex.IsMatch(volume, @"^[a-zA-Z]:\\$")) return false;
        if ((File.GetAttributes(volume) & FileAttributes.ReparsePoint) != 0) return false;
        string current = volume;
        foreach (string name in path.Substring(volume.Length).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, name);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return false;
        }
        return true;
    }

    public static bool SafeRoot(string root)
    {
        var directory = new DirectoryInfo(root);
        for (DirectoryInfo item = directory; item.Parent != null; item = item.Parent)
            if (Excluded(item.Name, true, true, item != directory)) return false;
        return NoReparsePoints(root) && AllowedAttributes(root, true);
    }

    private static bool AllowedAttributes(string path, bool directory)
    {
        FileAttributes attributes = File.GetAttributes(path);
        return (attributes & ExcludedAttributes) == 0 && ((attributes & FileAttributes.Directory) != 0) == directory;
    }

    public static bool SafeFile(string root, string file) { return SafePath(root, file, false); }

    private static bool SafePath(string root, string path, bool directory)
    {
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !SafeRoot(root)) return false;
        string[] parts = path.Substring(root.Length).Split('\\');
        string current = root;
        for (int i = 0; i < parts.Length; i++)
        {
            string name = parts[i];
            bool isDirectory = directory || i < parts.Length - 1;
            if (name.Length == 0 || name.IndexOf(':') >= 0 || Excluded(name, isDirectory, i == 0, false)) return false;
            current = Path.Combine(current, name);
            if (!AllowedAttributes(current, isDirectory)) return false;
        }
        return true;
    }

    public static IEnumerable<string> Files(string root)
    {
        // Carry the PDF permission down from the top-level directory.
        var pending = new Stack<Tuple<string, bool>>();
        pending.Push(Tuple.Create(root, true));
        while (pending.Count > 0)
        {
            var next = pending.Pop();
            string directory = next.Item1;
            bool top = directory == root;
            string[] entries;
            try
            {
                if (top ? !SafeRoot(root) : !SafePath(root, directory, true)) continue;
                entries = Directory.GetFileSystemEntries(directory);
            }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            foreach (string entry in entries)
            {
                string name = Path.GetFileName(entry);
                FileAttributes attributes;
                try { attributes = File.GetAttributes(entry); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                bool isDirectory = (attributes & FileAttributes.Directory) != 0;
                if ((attributes & ExcludedAttributes) != 0 || Excluded(name, isDirectory, top, false)) continue;
                if (isDirectory)
                    pending.Push(Tuple.Create(entry, top ? PdfFolders.Contains(Normalize(name)) : next.Item2));
                else
                {
                    string extension = Path.GetExtension(name).ToLowerInvariant();
                    if (extension == ".md" || extension == ".txt" || extension == ".docx" ||
                        (extension == ".pdf" && next.Item2) ||
                        (extension == ".py" && Normalize(Path.GetFileName(directory.TrimEnd('\\'))) == "rag与agent"))
                        yield return entry;
                }
            }
        }
    }
}
