using System;
using System.Globalization;
using System.IO;
using System.Text;

// Appends practice records to the growth archive without rewriting the existing
// document. It backs up the original file first, preserves the UTF-8 BOM and uses the
// same atomic write helper as the rest of the workbench.
internal static class StudyArchive
{
    public const string Marker = "## 工作台练习记录（自动追加）";

    public static string DefaultPath(string knowledgeDirectory)
    {
        return Path.Combine(knowledgeDirectory, "01-学习管理", "代码解读能力成长档案.md");
    }

    public static string BuildBlock(PracticeRecord record)
    {
        var text = new StringBuilder();
        text.AppendLine("### " + record.Id);
        text.AppendLine("- 日期：" + StudyPlan.ToLocal(record.CreatedAt).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        text.AppendLine("- 科目： " + record.Subject);
        text.AppendLine("- 主题：" + record.Topic);
        text.AppendLine("- 维度：" + record.Dimension + " · 模式：" + record.Mode + " · 提示：" + record.Hint);
        text.AppendLine("- 结果：" + StudyPlan.OutcomeLabel(record.Outcome));
        if (!String.IsNullOrEmpty(record.Source)) text.AppendLine("- 出处：" + record.Source);
        text.AppendLine();
        text.AppendLine("**问题**");
        text.AppendLine(record.Question ?? "");
        text.AppendLine();
        text.AppendLine("**我的回答**");
        text.AppendLine(record.Answer ?? "");
        text.AppendLine();
        text.AppendLine("**参考答案 / 导师反馈**");
        text.AppendLine(record.Reference ?? "");
        if (!String.IsNullOrEmpty(record.WeakPoints))
        {
            text.AppendLine();
            text.AppendLine("**薄弱点 / 下一步**");
            text.AppendLine(record.WeakPoints);
        }
        return text.ToString().TrimEnd();
    }

    public static string Append(string file, PracticeRecord record, out string backup)
    {
        if (!File.Exists(file)) throw new FileNotFoundException("找不到成长档案。", file);
        DateTime now = DateTime.Now;
        backup = file + ".bak-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        int suffix = 1;
        while (File.Exists(backup))
        {
            backup = file + ".bak-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
                + "-" + suffix.ToString(CultureInfo.InvariantCulture);
            suffix++;
        }
        File.Copy(file, backup);

        byte[] original = File.ReadAllBytes(file);
        bool bom = original.Length >= 3 && original[0] == 0xEF && original[1] == 0xBB && original[2] == 0xBF;
        string existing = new UTF8Encoding(bom).GetString(original, bom ? 3 : 0, original.Length - (bom ? 3 : 0));

        var addition = new StringBuilder();
        if (existing.IndexOf(Marker, StringComparison.Ordinal) < 0)
        {
            addition.AppendLine();
            addition.AppendLine();
            addition.AppendLine(Marker);
            addition.AppendLine();
            addition.AppendLine("> 本节由「个人工作台」按成长档案格式追加；上面的既有内容没有被改写。");
        }
        addition.AppendLine();
        addition.AppendLine(BuildBlock(record));

        string next = existing.TrimEnd() + addition.ToString() + "\r\n";
        SettingsStore.WriteLocalState(file, stream =>
        {
            byte[] data = new UTF8Encoding(bom).GetBytes(next);
            stream.Write(data, 0, data.Length);
        });
        return backup;
    }
}
