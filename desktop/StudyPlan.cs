using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;

// Local-first learning model. It follows the rules already used in the knowledge base:
// one main goal per practice, six capability dimensions, explicit outcome states and
// evidence notes. Review scheduling is deliberately simple and explainable (1/3/7/21 day
// windows) instead of an opaque SM-2 implementation.
[DataContract]
internal sealed class LearningData
{
    [DataMember] public LearnerProfile Profile;
    [DataMember] public List<StudyCard> Cards = new List<StudyCard>();
    [DataMember] public List<PracticeRecord> Practices = new List<PracticeRecord>();
    [DataMember] public List<StudySession> Sessions = new List<StudySession>();
}

[DataContract]
internal sealed class LearnerProfile
{
    [DataMember] public string Focus;
    [DataMember] public string Goal;
    [DataMember] public int DailyMinutes;
    [DataMember] public string DefaultMode;
    [DataMember] public List<StudySubject> Subjects = new List<StudySubject>();
    [DataMember] public long UpdatedAt;
}

[DataContract]
internal sealed class StudySubject
{
    [DataMember] public string Name;
    [DataMember] public string Priority;
    [DataMember] public string Goal;
}

[DataContract]
internal sealed class StudyCard
{
    [DataMember] public string Id;
    [DataMember] public string Subject;
    [DataMember] public string Topic;
    [DataMember] public string Dimension;
    [DataMember] public string Question;
    [DataMember] public string Reference;
    [DataMember] public string Source;
    [DataMember] public string PracticeId;
    [DataMember] public long CreatedAt;
    [DataMember] public long DueAt;
    [DataMember] public int IntervalDays;
    [DataMember] public double Ease;
    [DataMember] public int Reviews;
    [DataMember] public int Lapses;
    [DataMember] public string LastResult;
    [DataMember] public long LastReviewedAt;
    [DataMember] public bool Retired;
}

[DataContract]
internal sealed class PracticeRecord
{
    [DataMember] public string Id;
    [DataMember] public long CreatedAt;
    [DataMember] public string Subject;
    [DataMember] public string Topic;
    [DataMember] public string Dimension;
    [DataMember] public string Mode;
    [DataMember] public string Question;
    [DataMember] public string Answer;
    [DataMember] public string Reference;
    [DataMember] public string Outcome;
    [DataMember] public string Hint;
    [DataMember] public string WeakPoints;
    [DataMember] public string Source;
    [DataMember] public int DurationMs;
    [DataMember] public string CardId;
}

[DataContract]
internal sealed class StudySession
{
    [DataMember] public string Id;
    [DataMember] public long StartedAt;
    [DataMember] public long EndedAt;
    [DataMember] public string Mode;
    [DataMember] public string Topic;
    [DataMember] public int Turns;
    [DataMember] public int DurationMs;
}

internal sealed class StudyStats
{
    public int DueCards;
    public int Cards;
    public int Practices;
    public int Streak;
    public int WeekMinutes;
    public int WeekPractices;
}

internal static class StudyPlan
{
    public static readonly string[] Modes = { "讲解", "自测", "费曼", "复习" };
    public static readonly string[] Dimensions = { "解释", "推演", "修改", "实现", "排错", "迁移" };
    public static readonly string[] OutcomeValues = { "NOT_ASSESSED", "NEEDS_PRACTICE", "PASSED", "REVIEW_DUE" };
    public static readonly string[] OutcomeLabels = { "未评估", "需练习", "通过", "待复习" };
    public static readonly string[] HintLevels = { "无", "轻提示", "强提示", "直接答案" };

    public static LearningData DefaultLearning()
    {
        var learning = new LearningData { Profile = DefaultProfile() };
        return learning;
    }

    public static LearnerProfile DefaultProfile()
    {
        return new LearnerProfile
        {
            Focus = "Python 后端实习面试准备",
            Goal = "能独立讲清简历里的技术：原理、做法、局限，并有小样本或运行证据",
            DailyMinutes = 25,
            DefaultMode = "讲解",
            Subjects = new List<StudySubject>
            {
                Subject("Python 后端与数据清洗", "核心", "去重、去空、标准化、薪资口径，配一个可运行小样本"),
                Subject("后端接口与 AI 校验", "核心", "FastAPI 路由、Pydantic 校验、引用与证据边界"),
                Subject("求职面试表达", "核心", "简历原句 → 60 秒口述 → 一个小验证 → 一个追问"),
                Subject("考研数学一／二", "次要", "极限与等价无穷小，错题能自己讲清适用结构"),
                Subject("408 计算机基础", "次要", "树、存储、进程与网络能画图说明"),
                Subject("Agent 开发与 RAG", "探索", "工具调用、检索、引用和评测串成一条线")
            }
        };
    }

    private static StudySubject Subject(string name, string priority, string goal)
    {
        return new StudySubject { Name = name, Priority = priority, Goal = goal };
    }

    public static LearningData Of(LearningData learning)
    {
        if (learning == null) return DefaultLearning();
        if (learning.Cards == null) learning.Cards = new List<StudyCard>();
        if (learning.Practices == null) learning.Practices = new List<PracticeRecord>();
        if (learning.Sessions == null) learning.Sessions = new List<StudySession>();
        return learning;
    }

    public static LearnerProfile ProfileOf(LearningData learning)
    {
        LearningData current = Of(learning);
        if (current.Profile == null) current.Profile = DefaultProfile();
        if (current.Profile.Subjects == null) current.Profile.Subjects = DefaultProfile().Subjects;
        if (String.IsNullOrEmpty(current.Profile.DefaultMode)) current.Profile.DefaultMode = "讲解";
        if (current.Profile.DailyMinutes <= 0) current.Profile.DailyMinutes = 25;
        return current.Profile;
    }

    public static string NormalizeMode(string mode)
    {
        return Modes.Contains(mode) ? mode : "讲解";
    }

    public static string OutcomeLabel(string value)
    {
        int index = Array.IndexOf(OutcomeValues, value);
        return index >= 0 ? OutcomeLabels[index] : "未评估";
    }

    public static string OutcomeFromLabel(string label)
    {
        int index = Array.IndexOf(OutcomeLabels, label);
        return index >= 0 ? OutcomeValues[index] : "NOT_ASSESSED";
    }

    public static string NewPracticeId(LearningData learning, DateTime localNow)
    {
        string prefix = "PRACTICE-" + localNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        int count = 0;
        foreach (PracticeRecord record in Of(learning).Practices)
            if (record.Id != null && record.Id.StartsWith(prefix, StringComparison.Ordinal)) count++;
        return prefix + "-" + (count + 1).ToString("00", CultureInfo.InvariantCulture);
    }

    public static bool IsDue(StudyCard card, long now)
    {
        return card != null && !card.Retired && card.DueAt <= now;
    }

    public static int DueCount(LearningData learning, long now)
    {
        return Of(learning).Cards.Count(card => IsDue(card, now));
    }

    public static StudyCard BuildCard(LearningData learning, PracticeRecord practice, long now)
    {
        var card = new StudyCard
        {
            Id = Guid.NewGuid().ToString("N"),
            Subject = practice.Subject, Topic = practice.Topic, Dimension = practice.Dimension,
            Question = practice.Question, Reference = practice.Reference, Source = practice.Source,
            PracticeId = practice.Id, CreatedAt = now, DueAt = now, IntervalDays = 0, Ease = 2.5
        };
        practice.CardId = card.Id;
        return card;
    }

    // again / hard / good / easy -> 1 / 3 / 7+ / 21+ day windows, capped at 120 days.
    public static void Rate(LearningData learning, StudyCard card, string rating, long now)
    {
        if (card.Ease <= 0) card.Ease = 2.5;
        int interval;
        if (rating == "again")
        {
            interval = 1;
            card.Ease = Math.Max(1.3, card.Ease - 0.2);
            card.Lapses++;
        }
        else if (rating == "hard")
        {
            interval = 3;
            card.Ease = Math.Max(1.3, card.Ease - 0.1);
        }
        else if (rating == "easy")
        {
            interval = Math.Min(120, Math.Max(7, (int)Math.Round(Math.Max(card.IntervalDays, 1) * 2.5)));
            card.Ease = Math.Min(3.2, card.Ease + 0.1);
        }
        else
        {
            interval = Math.Min(120, Math.Max(3, (int)Math.Round(Math.Max(card.IntervalDays, 1) * 2.0)));
        }
        card.IntervalDays = interval;
        card.DueAt = now + TimeSpan.FromDays(interval).Ticks;
        card.LastReviewedAt = now;
        card.LastResult = rating;
        card.Reviews++;

        PracticeRecord practice = Of(learning).Practices.FirstOrDefault(record => record.Id == card.PracticeId);
        if (practice != null)
            practice.Outcome = rating == "again" || rating == "hard" ? "NEEDS_PRACTICE" : "PASSED";
    }

    public static StudyStats Summarize(LearningData learning, DateTime today)
    {
        LearningData current = Of(learning);
        long now = DateTime.UtcNow.Ticks;
        var stats = new StudyStats
        {
            Cards = current.Cards.Count,
            DueCards = DueCount(current, now),
            Practices = current.Practices.Count,
            Streak = Streak(current, today)
        };
        DateTime weekStart = today.Date.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        DateTime weekEnd = weekStart.AddDays(7);
        long weekMilliseconds = 0;
        foreach (StudySession session in current.Sessions)
        {
            if (session.EndedAt <= 0) continue;
            DateTime day = ToLocal(session.EndedAt);
            if (day < weekStart || day >= weekEnd) continue;
            weekMilliseconds += session.DurationMs;
        }
        stats.WeekMinutes = (int)(weekMilliseconds / 60000);
        foreach (PracticeRecord record in current.Practices)
        {
            DateTime day = ToLocal(record.CreatedAt);
            if (day >= weekStart && day < weekEnd) stats.WeekPractices++;
        }
        return stats;
    }

    public static int Streak(LearningData learning, DateTime today)
    {
        var days = new HashSet<DateTime>();
        foreach (StudySession session in Of(learning).Sessions)
            if (session.EndedAt > 0) days.Add(ToLocal(session.EndedAt).Date);
        DateTime cursor = today.Date;
        if (!days.Contains(cursor)) cursor = cursor.AddDays(-1);
        int count = 0;
        while (days.Contains(cursor))
        {
            count++;
            cursor = cursor.AddDays(-1);
        }
        return count;
    }

    public static DateTime ToLocal(long ticks)
    {
        return new DateTime(ticks, DateTimeKind.Utc).ToLocalTime();
    }

    public static string ModeProtocol(string mode)
    {
        if (mode == "自测")
            return "本轮是自测。只出一道核心题并等待学习者作答；作答前不要展开参考答案。"
                + "收到回答后，先用一句话判定（答对／部分正确／未答），再指出正确点、错误机制和一个遗漏，最后给一个换情景的变式题。"
                + "答错时先给一个关键提示并让学习者再试一次；不要直接写出完整解答，也不要替学习者完成最后一步。";
        if (mode == "费曼")
            return "本轮是费曼复述。请学习者用自己的话讲清一个概念或流程；只指出缺口、含糊和错误，不替他说完；"
                + "一次最多追问三个最关键的问题；然后要求他用更短的话重述一次。";
        if (mode == "复习")
            return "本轮是复习。先只给出一个复习问题并等待作答；作答后再给参考答案，指出差异；"
                + "最后请学习者用一句自评：忘记、困难、良好还是简单。不要一次给多道题。";
        return "本轮是讲解。一次只讲一个点：先给结论，再给一个具体例子，最后提一个检查问题。"
            + "不要堆砌术语，也不要把讲解内容算作学习者已经掌握。";
    }

    public static string ProfileSummary(LearnerProfile profile)
    {
        if (profile == null) return "";
        var subjects = String.Join("、", profile.Subjects.Take(4).Select(subject => subject.Name));
        return "当前主线：" + (profile.Focus ?? "未设置") + "；阶段目标：" + (profile.Goal ?? "未设置")
            + "；每日预算：" + profile.DailyMinutes + " 分钟；科目：" + subjects + "。";
    }
}
