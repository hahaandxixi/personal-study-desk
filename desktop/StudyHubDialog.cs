using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

internal sealed class StudyHubDialog
{
    private readonly Window window;
    private readonly LocalAgent agent;
    private readonly Action<string, string> startStudy;
    private readonly string archivePath;
    private readonly Button appendArchiveButton;
    private readonly List<ToggleButton> modeChips = new List<ToggleButton>();
    private readonly ListBox sections;
    private readonly ListBox reviewFilter;
    private readonly StackPanel todayPanel;
    private readonly StackPanel reviewPanel;
    private readonly StackPanel recordsPanel;
    private readonly StackPanel profilePanel;
    private readonly StackPanel todayDueHost;
    private readonly StackPanel cardHost;
    private readonly StackPanel practiceHost;
    private readonly StackPanel subjectHost;
    private readonly WrapPanel modeChoices;
    private readonly ScrollViewer reader;
    private readonly TextBlock headerSummary;
    private readonly TextBlock statusText;
    private readonly TextBlock recordsSummary;
    private readonly TextBlock practiceDetailTitle;
    private readonly TextBlock practiceDetailText;
    private readonly TextBlock profileStatus;
    private readonly Border practiceDetail;
    private readonly TextBox focusBox;
    private readonly TextBox goalBox;
    private readonly TextBox minutesBox;
    private AgentData data;
    private LearningData learning;
    private LearnerProfile profile;
    private string selectedPracticeId;
    private bool profileLoaded;
    private int modeIndex;

    public StudyHubDialog(Window owner, string xaml, LocalAgent agent, Action<string, string> startStudy,
        string archivePath, int initialSection = 0)
    {
        this.agent = agent;
        this.startStudy = startStudy;
        this.archivePath = archivePath;
        data = agent.Load();
        learning = agent.Learning(data);
        profile = StudyPlan.ProfileOf(learning);

        window = WorkbenchView.Load(xaml);
        window.Owner = owner;
        WindowChrome.UseDarkTitleBar(window);

        sections = Get<ListBox>("Sections");
        reviewFilter = Get<ListBox>("ReviewFilter");
        todayPanel = Get<StackPanel>("TodayPanel");
        reviewPanel = Get<StackPanel>("ReviewPanel");
        recordsPanel = Get<StackPanel>("RecordsPanel");
        profilePanel = Get<StackPanel>("ProfilePanel");
        todayDueHost = Get<StackPanel>("TodayDueHost");
        cardHost = Get<StackPanel>("CardHost");
        practiceHost = Get<StackPanel>("PracticeHost");
        subjectHost = Get<StackPanel>("SubjectHost");
        modeChoices = Get<WrapPanel>("ModeChoices");
        reader = Get<ScrollViewer>("Reader");
        headerSummary = Get<TextBlock>("HeaderSummary");
        statusText = Get<TextBlock>("StatusText");
        recordsSummary = Get<TextBlock>("RecordsSummary");
        practiceDetail = Get<Border>("PracticeDetail");
        practiceDetailTitle = Get<TextBlock>("PracticeDetailTitle");
        practiceDetailText = Get<TextBlock>("PracticeDetailText");
        profileStatus = Get<TextBlock>("ProfileStatus");
        focusBox = Get<TextBox>("FocusBox");
        goalBox = Get<TextBox>("GoalBox");
        minutesBox = Get<TextBox>("MinutesBox");

        Get<Button>("CloseButton").Click += (sender, e) => window.Close();
        Get<Button>("StartExplain").Click += (sender, e) => Start("讲解");
        Get<Button>("StartQuiz").Click += (sender, e) => Start("自测");
        Get<Button>("StartFeynman").Click += (sender, e) => Start("费曼");
        Get<Button>("StartReview").Click += (sender, e) => Start("复习");
        Get<Button>("NewCardButton").Click += (sender, e) => NewCard();
        Get<Button>("NewPracticeButton").Click += (sender, e) => NewPractice();
        Get<Button>("SaveProfileButton").Click += (sender, e) => SaveProfile();
        Get<Button>("CopyPracticeButton").Click += (sender, e) => CopyPractice();
        appendArchiveButton = Get<Button>("AppendArchiveButton");
        appendArchiveButton.Click += (sender, e) => AppendPractice();
        sections.SelectionChanged += (sender, e) => ShowSection();
        reviewFilter.SelectionChanged += (sender, e) => RenderReview();

        BuildModeChips();
        RenderAll();
        int target = Math.Max(0, Math.Min(3, initialSection));
        if (sections.SelectedIndex == target) ShowSection();
        else sections.SelectedIndex = target;
    }

    public void ShowDialog() { window.ShowDialog(); }

    private T Get<T>(string name) where T : class { return (T)window.FindName(name); }

    private Brush Res(string key) { return (Brush)window.FindResource(key); }

    private TextBlock Text(string value, double size, string brushKey)
    {
        return new TextBlock
        {
            Text = value, FontSize = size, Foreground = Res(brushKey), TextWrapping = TextWrapping.Wrap
        };
    }

    private void Status(string message) { statusText.Text = message ?? ""; }

    private void Start(string mode)
    {
        window.Close();
        if (startStudy != null) startStudy(mode, "");
    }

    private void StartCard(StudyCard card)
    {
        window.Close();
        if (startStudy != null) startStudy("复习", card.Question);
    }

    private void ShowSection()
    {
        int index = sections.SelectedIndex;
        todayPanel.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        reviewPanel.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        recordsPanel.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        profilePanel.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        reader.ScrollToTop();
        if (index == 3) LoadProfileFields();
    }

    private void Reload()
    {
        data = agent.Load();
        learning = agent.Learning(data);
        profile = StudyPlan.ProfileOf(learning);
    }

    private void RenderAll()
    {
        StudyStats stats = StudyPlan.Summarize(learning, DateTime.Now);
        headerSummary.Text = DateTime.Now.ToString("M月d日 dddd", CultureInfo.GetCultureInfo("zh-CN"))
            + " · 连续 " + stats.Streak + " 天 · 待复习 " + stats.DueCards + " 张 · 本周 " + stats.WeekMinutes + " 分钟";
        RenderToday(stats);
        RenderReview();
        RenderRecords(stats);
        if (sections.SelectedIndex == 3) LoadProfileFields();
        RenderSubjects();
    }

    private void RenderToday(StudyStats stats)
    {
        Get<TextBlock>("StatStreak").Text = stats.Streak + " 天";
        Get<TextBlock>("StatMinutes").Text = stats.WeekMinutes + " 分钟";
        Get<TextBlock>("StatDue").Text = stats.DueCards + " 张";
        Get<TextBlock>("StatPractices").Text = stats.Practices + " 次";
        Get<TextBlock>("FocusText").Text = String.IsNullOrEmpty(profile.Focus) ? "还没有设置主线" : profile.Focus;
        Get<TextBlock>("GoalText").Text = String.IsNullOrEmpty(profile.Goal) ? "在「档案」里写一句阶段目标。" : profile.Goal;
        Get<TextBlock>("BudgetText").Text = "每日 " + profile.DailyMinutes + " 分钟 · 默认模式 "
            + StudyPlan.NormalizeMode(profile.DefaultMode) + " · 本周练习 " + stats.WeekPractices + " 次";
        Get<TextBlock>("DueHint").Text = stats.DueCards == 0 ? "" : "共 " + stats.DueCards + " 张";

        todayDueHost.Children.Clear();
        StudyCard[] due = learning.Cards.Where(card => StudyPlan.IsDue(card, DateTime.UtcNow.Ticks))
            .OrderBy(card => card.DueAt).Take(3).ToArray();
        if (due.Length == 0)
        {
            todayDueHost.Children.Add(Text("今天没有到期卡片。可以开始一轮讲解或自测；通过后把题存成复习卡。", 12, "Faint"));
            return;
        }
        foreach (StudyCard card in due) todayDueHost.Children.Add(DueRow(card));
    }

    private UIElement DueRow(StudyCard card)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel();
        left.Children.Add(Text(String.IsNullOrEmpty(card.Topic) ? card.Subject : card.Topic, 13, "Ink"));
        var question = Text(Shorten(card.Question, 90), 11.5, "Muted");
        question.Margin = new Thickness(0, 3, 0, 0);
        left.Children.Add(question);
        row.Children.Add(left);
        var start = new Button
        {
            Content = "开始复习", Style = (Style)window.FindResource("GhostButton"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0)
        };
        start.Click += (sender, e) => StartCard(card);
        Grid.SetColumn(start, 1);
        row.Children.Add(start);
        return new Border
        {
            Background = Res("Surface"), BorderBrush = Res("LineSoft"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 6),
            Child = row
        };
    }

    private void RenderReview()
    {
        if (cardHost == null) return;
        bool dueOnly = reviewFilter.SelectedIndex == 0;
        long now = DateTime.UtcNow.Ticks;
        StudyCard[] cards = learning.Cards
            .Where(card => !card.Retired && (!dueOnly || StudyPlan.IsDue(card, now)))
            .OrderBy(card => StudyPlan.IsDue(card, now) ? 0 : 1).ThenBy(card => card.DueAt).ToArray();
        cardHost.Children.Clear();
        if (cards.Length == 0)
        {
            cardHost.Children.Add(Text(dueOnly ? "没有到期卡片。切到「全部」查看，或在练习记录里存卡。"
                : "还没有复习卡。点右上角新增，或在对话里记录练习时勾选加入复习。", 12.5, "Faint"));
            return;
        }
        foreach (StudyCard card in cards) cardHost.Children.Add(CardRow(card, now));
    }

    private UIElement CardRow(StudyCard card, long now)
    {
        var panel = new StackPanel();
        string meta = (String.IsNullOrEmpty(card.Subject) ? "未分类" : card.Subject)
            + " · " + (String.IsNullOrEmpty(card.Dimension) ? "解释" : card.Dimension)
            + " · " + (StudyPlan.IsDue(card, now) ? "今天到期" : "下次 " + StudyPlan.ToLocal(card.DueAt).ToString("M月d日"))
            + " · 复习 " + card.Reviews + " 次" + (card.Lapses > 0 ? " / 遗忘 " + card.Lapses + " 次" : "");
        panel.Children.Add(Text(meta, 11, "Faint"));
        var question = Text(card.Question, 14.5, "Ink");
        question.Margin = new Thickness(0, 5, 0, 6);
        panel.Children.Add(question);

        UIElement answer = AgentMarkdown.Render(
            String.IsNullOrEmpty(card.Reference) ? "（没有参考答案）" : card.Reference,
            12.5, Res("InkSoft"), Res("Muted"), Res("Accent"), Res("Line"), Res("Bg0"));
        var answerHost = new Border
        {
            BorderBrush = Res("Accent"), BorderThickness = new Thickness(2, 0, 0, 0),
            Padding = new Thickness(10, 1, 0, 1), Margin = new Thickness(0, 4, 0, 8), Child = answer,
            Visibility = Visibility.Collapsed
        };
        panel.Children.Add(answerHost);

        var actions = new WrapPanel();
        var reveal = new Button { Content = "显示答案", Style = (Style)window.FindResource("GhostButton"), FontSize = 11.5, Margin = new Thickness(0, 0, 6, 0) };
        reveal.Click += (sender, e) =>
        {
            bool open = answerHost.Visibility != Visibility.Visible;
            answerHost.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            reveal.Content = open ? "隐藏答案" : "显示答案";
        };
        actions.Children.Add(reveal);
        actions.Children.Add(RateButton(card, "again", "忘记", "明天再复习"));
        actions.Children.Add(RateButton(card, "hard", "困难", "3 天后再复习"));
        actions.Children.Add(RateButton(card, "good", "良好", "至少 3 天，之后按间隔翻倍"));
        actions.Children.Add(RateButton(card, "easy", "简单", "至少 7 天，之后按间隔 ×2.5"));
        var delete = new Button { Content = "删除", Style = (Style)window.FindResource("DangerGhostButton"), FontSize = 11.5, Margin = new Thickness(10, 0, 0, 0) };
        delete.Click += (sender, e) => DeleteCard(card);
        actions.Children.Add(delete);
        panel.Children.Add(actions);

        return new Border
        {
            Background = Res("Surface"), BorderBrush = Res("Line"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(13, 10, 13, 8), Margin = new Thickness(0, 0, 0, 8),
            Child = panel
        };
    }

    private UIElement RateButton(StudyCard card, string rating, string label, string tip)
    {
        var button = new Button
        {
            Content = label, ToolTip = tip, FontSize = 11.5, Margin = new Thickness(0, 0, 6, 0),
            Style = (Style)window.FindResource("GhostButton")
        };
        button.Click += (sender, e) => RateCard(card, rating);
        return button;
    }

    private void RateCard(StudyCard card, string rating)
    {
        try
        {
            agent.RateCard(card.Id, rating);
            Reload();
            RenderAll();
            StudyCard updated = learning.Cards.FirstOrDefault(item => item.Id == card.Id);
            Status(updated == null ? "已记录复习。" : "已记录。下次复习："
                + StudyPlan.ToLocal(updated.DueAt).ToString("M月d日", CultureInfo.GetCultureInfo("zh-CN")) + "。");
        }
        catch (Exception error)
        {
            Status("无法保存复习结果：" + error.Message);
        }
    }

    private void DeleteCard(StudyCard card)
    {
        if (MessageBox.Show(window, "删除这张复习卡？练习记录会保留。", "删除复习卡",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            agent.DeleteCard(card.Id);
            Reload();
            RenderAll();
            Status("已删除复习卡。");
        }
        catch (Exception error)
        {
            Status("无法删除：" + error.Message);
        }
    }

    private void NewCard()
    {
        var dialog = new StudyCardDialog(window, profile, null);
        dialog.ShowDialog();
        if (!dialog.Saved) return;
        try
        {
            agent.SaveCard(dialog.Card);
            Reload();
            RenderAll();
            Status("已新增复习卡，今天就可以复习。");
        }
        catch (Exception error)
        {
            Status("无法保存复习卡：" + error.Message);
        }
    }

    private void NewPractice()
    {
        var draft = new PracticeRecord
        {
            Subject = profile.Subjects.Count > 0 ? profile.Subjects[0].Name : "未分类",
            Dimension = "解释", Mode = StudyPlan.NormalizeMode(profile.DefaultMode),
            Outcome = "NOT_ASSESSED", Hint = "无"
        };
        var dialog = new PracticeDialog(window, profile, draft);
        dialog.ShowDialog();
        if (!dialog.Saved) return;
        try
        {
            agent.SavePractice(dialog.Practice, dialog.CreateCard);
            Reload();
            RenderAll();
            Status(dialog.CreateCard ? "已记录练习并加入复习卡。" : "已记录练习。");
        }
        catch (Exception error)
        {
            Status("无法保存练习记录：" + error.Message);
        }
    }

    private void RenderRecords(StudyStats stats)
    {
        PracticeRecord[] practices = learning.Practices.ToArray();
        int passed = practices.Count(record => record.Outcome == "PASSED");
        int needs = practices.Count(record => record.Outcome == "NEEDS_PRACTICE");
        recordsSummary.Text = "共 " + practices.Length + " 次练习 · 本周 " + stats.WeekPractices
            + " 次 · 通过 " + passed + " · 需练习 " + needs + "。记录只描述这次作答，不代表长期能力。";
        practiceHost.Children.Clear();
        if (selectedPracticeId == null && practices.Length > 0) selectedPracticeId = practices[0].Id;
        if (practices.Length == 0)
        {
            practiceHost.Children.Add(Text("还没有练习记录。在对话中收到学习指导回复后，点「记录练习」保存一次。", 12.5, "Faint"));
        }
        foreach (PracticeRecord record in practices) practiceHost.Children.Add(PracticeRow(record));
        RenderPracticeDetail();
    }

    private UIElement PracticeRow(PracticeRecord record)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel();
        left.Children.Add(Text(String.IsNullOrEmpty(record.Topic) ? record.Question : record.Topic, 13, "Ink"));
        var meta = Text(record.Id + " · " + StudyPlan.ToLocal(record.CreatedAt).ToString("M月d日 HH:mm")
            + " · " + (String.IsNullOrEmpty(record.Mode) ? "学习" : record.Mode)
            + " · " + StudyPlan.OutcomeLabel(record.Outcome), 10.5, "Faint");
        meta.Margin = new Thickness(0, 3, 0, 0);
        left.Children.Add(meta);
        row.Children.Add(left);
        var badge = new Border
        {
            Background = Res(OutcomeBrush(record.Outcome)), CornerRadius = new CornerRadius(9),
            Padding = new Thickness(8, 2, 8, 2), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = StudyPlan.OutcomeLabel(record.Outcome), FontSize = 10.5, Foreground = Res("Ink") }
        };
        Grid.SetColumn(badge, 1);
        row.Children.Add(badge);
        var button = new Button
        {
            Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = Res("Surface"), BorderBrush = Res("LineSoft"), BorderThickness = new Thickness(1),
            Padding = new Thickness(11, 8, 11, 8), Margin = new Thickness(0, 0, 0, 5)
        };
        AutomationProperties.SetName(button, record.Id + " " + (record.Topic ?? record.Question));
        button.Click += (sender, e) =>
        {
            selectedPracticeId = record.Id;
            RenderPracticeDetail();
        };
        return button;
    }

    private static string OutcomeBrush(string outcome)
    {
        if (outcome == "PASSED") return "AccentSoft";
        if (outcome == "NEEDS_PRACTICE") return "SurfaceRaised";
        if (outcome == "REVIEW_DUE") return "AccentSoft";
        return "SurfaceRaised";
    }

    private void RenderPracticeDetail()
    {
        PracticeRecord record = learning.Practices.FirstOrDefault(item => item.Id == selectedPracticeId);
        appendArchiveButton.IsEnabled = record != null;
        practiceDetail.Visibility = record == null ? Visibility.Collapsed : Visibility.Visible;
        if (record == null) return;
        practiceDetailTitle.Text = record.Id + " · " + (String.IsNullOrEmpty(record.Topic) ? record.Subject : record.Topic);
        practiceDetailText.Text = BuildPracticeDetail(record);
    }

    private static string BuildPracticeDetail(PracticeRecord record)
    {
        var text = new StringBuilder();
        text.AppendLine("科目：" + record.Subject + "　维度：" + record.Dimension + "　模式：" + record.Mode);
        text.AppendLine("结果：" + StudyPlan.OutcomeLabel(record.Outcome) + "　提示：" + record.Hint);
        text.AppendLine();
        text.AppendLine("问题：" + record.Question);
        text.AppendLine();
        text.AppendLine("我的回答：" + (String.IsNullOrEmpty(record.Answer) ? "（未填写）" : record.Answer));
        text.AppendLine();
        text.AppendLine("参考答案 / 导师反馈：" + (String.IsNullOrEmpty(record.Reference) ? "（未填写）" : record.Reference));
        if (!String.IsNullOrEmpty(record.WeakPoints))
        {
            text.AppendLine();
            text.AppendLine("薄弱点 / 下一步：" + record.WeakPoints);
        }
        return text.ToString().TrimEnd();
    }

    private void CopyPractice()
    {
        PracticeRecord record = learning.Practices.FirstOrDefault(item => item.Id == selectedPracticeId);
        if (record == null) return;
        try
        {
            Clipboard.SetText(StudyArchive.BuildBlock(record));
            Status("已复制练习记录（Markdown），可手动追加到成长档案。");
        }
        catch (Exception)
        {
            Status("暂时无法访问剪贴板。");
        }
    }

    private void AppendPractice()
    {
        PracticeRecord record = learning.Practices.FirstOrDefault(item => item.Id == selectedPracticeId);
        if (record == null) return;
        if (String.IsNullOrEmpty(archivePath) || !File.Exists(archivePath))
        {
            Status("找不到成长档案：" + (archivePath ?? "未配置"));
            return;
        }
        string block = StudyArchive.BuildBlock(record);
        if (!ArchiveConfirmDialog.Show(window, archivePath, block)) return;
        try
        {
            string backup;
            StudyArchive.Append(archivePath, record, out backup);
            Status("已追加到成长档案；原文件备份为 " + Path.GetFileName(backup) + "。");
        }
        catch (Exception error)
        {
            Status("无法追加到成长档案：" + error.Message);
        }
    }

    private void BuildModeChips()
    {
        modeChoices.Children.Clear();
        modeChips.Clear();
        for (int i = 0; i < StudyPlan.Modes.Length; i++)
        {
            var chip = new ToggleButton
            {
                Content = StudyPlan.Modes[i], Style = (Style)window.FindResource("Chip"),
                Margin = new Thickness(0, 0, 6, 6)
            };
            int index = i;
            chip.Click += (sender, e) =>
            {
                modeIndex = index;
                for (int j = 0; j < modeChips.Count; j++) modeChips[j].IsChecked = j == index;
            };
            modeChips.Add(chip);
            modeChoices.Children.Add(chip);
        }
    }

    private void LoadProfileFields()
    {
        if (profileLoaded) return;
        profileLoaded = true;
        focusBox.Text = profile.Focus ?? "";
        goalBox.Text = profile.Goal ?? "";
        minutesBox.Text = profile.DailyMinutes.ToString(CultureInfo.InvariantCulture);
        modeIndex = Math.Max(0, Array.IndexOf(StudyPlan.Modes, StudyPlan.NormalizeMode(profile.DefaultMode)));
        for (int i = 0; i < modeChips.Count; i++) modeChips[i].IsChecked = i == modeIndex;
    }

    private void RenderSubjects()
    {
        if (subjectHost == null) return;
        subjectHost.Children.Clear();
        foreach (StudySubject subject in profile.Subjects)
        {
            var panel = new StackPanel();
            var header = new StackPanel { Orientation = Orientation.Horizontal };
            header.Children.Add(Text(subject.Name, 13, "Ink"));
            var badge = new Border
            {
                Background = Res(subject.Priority == "核心" ? "AccentSoft" : "SurfaceRaised"),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = subject.Priority ?? "次要", FontSize = 10,
                    Foreground = Res(subject.Priority == "核心" ? "Accent" : "Muted")
                }
            };
            header.Children.Add(badge);
            panel.Children.Add(header);
            var goal = Text(subject.Goal ?? "", 11.5, "Muted");
            goal.Margin = new Thickness(0, 3, 0, 0);
            panel.Children.Add(goal);
            subjectHost.Children.Add(new Border
            {
                Background = Res("Surface"), BorderBrush = Res("LineSoft"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5), Padding = new Thickness(11, 8, 11, 8), Margin = new Thickness(0, 0, 0, 6),
                Child = panel
            });
        }
    }

    private void SaveProfile()
    {
        int minutes;
        if (!Int32.TryParse(minutesBox.Text.Trim(), out minutes) || minutes < 5 || minutes > 240)
        {
            profileStatus.Text = "每日预算请填 5 到 240 分钟。";
            return;
        }
        try
        {
            profile.Focus = focusBox.Text.Trim();
            profile.Goal = goalBox.Text.Trim();
            profile.DailyMinutes = minutes;
            profile.DefaultMode = StudyPlan.Modes[Math.Max(0, Math.Min(modeIndex, StudyPlan.Modes.Length - 1))];
            agent.SaveProfile(profile);
            Reload();
            RenderAll();
            profileStatus.Text = "已保存。";
            Status("学习档案已保存。");
        }
        catch (Exception error)
        {
            profileStatus.Text = "无法保存：" + error.Message;
        }
    }

    private static string Shorten(string text, int limit)
    {
        if (String.IsNullOrEmpty(text)) return "";
        string flat = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return flat.Length <= limit ? flat : flat.Substring(0, limit) + "…";
    }
}
