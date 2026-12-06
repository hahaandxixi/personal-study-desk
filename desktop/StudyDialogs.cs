using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

internal sealed class DialogParts
{
    public StackPanel Panel;
    public StackPanel Footer;
}

internal sealed class ChoiceState
{
    public int Index;
    public WrapPanel Panel;
    public readonly List<ToggleButton> Buttons = new List<ToggleButton>();
}

internal static class StudyDialogUi
{
    public static Window Create(Window owner, string title, string heading, string hint)
    {
        var window = new Window
        {
            Title = title, Width = 660, Height = 780, MinWidth = 560, MinHeight = 520,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Background = (Brush)owner.FindResource("Bg2"), Foreground = (Brush)owner.FindResource("Ink"),
            FontFamily = new FontFamily("Microsoft YaHei UI"), FontSize = 13.5,
            ResizeMode = ResizeMode.CanResize
        };
        window.Resources.MergedDictionaries.Add(owner.Resources);
        WindowChrome.UseDarkTitleBar(window);

        var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 18) };
        panel.Children.Add(new TextBlock
        {
            Text = heading, FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = (Brush)owner.FindResource("Ink")
        });
        if (!String.IsNullOrEmpty(hint))
        {
            panel.Children.Add(new TextBlock
            {
                Text = hint, FontSize = 12, Foreground = (Brush)owner.FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 14)
            });
        }
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = panel
        };
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(scroll);
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var footerBorder = new Border
        {
            Background = (Brush)owner.FindResource("Bg1"), BorderBrush = (Brush)owner.FindResource("Line"),
            BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(20, 10, 20, 10), Child = footer
        };
        Grid.SetRow(footerBorder, 1);
        grid.Children.Add(footerBorder);
        window.Content = grid;
        window.Tag = new DialogParts { Panel = panel, Footer = footer };
        return window;
    }

    public static TextBlock Label(Window window, string text, Thickness margin)
    {
        return new TextBlock
        {
            Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)window.FindResource("Muted"), Margin = margin
        };
    }

    public static TextBox Field(Window window, string value, double height, bool multiline, int maxLength)
    {
        var box = new TextBox
        {
            Text = value ?? "", MaxLength = maxLength, Margin = new Thickness(0, 0, 0, 12),
            AcceptsReturn = multiline, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
            VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center
        };
        if (!multiline) box.MinHeight = 32;
        else box.Height = height > 0 ? height : Double.NaN;
        return box;
    }

    public static ChoiceState Choices(Window window, string[] items, int selected)
    {
        var state = new ChoiceState { Index = selected };
        state.Panel = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        for (int i = 0; i < items.Length; i++)
        {
            var button = new ToggleButton
            {
                Content = items[i], Style = (Style)window.FindResource("Chip"),
                Margin = new Thickness(0, 0, 6, 6), IsChecked = i == selected
            };
            AutomationProperties.SetName(button, items[i]);
            int index = i;
            button.Checked += (sender, e) =>
            {
                state.Index = index;
                for (int j = 0; j < state.Buttons.Count; j++) state.Buttons[j].IsChecked = j == index;
            };
            button.Click += (sender, e) =>
            {
                if (button.IsChecked != true) button.IsChecked = true;
            };
            state.Buttons.Add(button);
            state.Panel.Children.Add(button);
        }
        return state;
    }

    public static Button Buttons(Window window, Action save)
    {
        var parts = (DialogParts)window.Tag;
        var cancel = new Button
        {
            Content = "取消", IsCancel = true, MinWidth = 76, Style = (Style)window.FindResource("GhostButton"),
            Margin = new Thickness(0, 0, 8, 0)
        };
        var saveButton = new Button
        {
            Content = "保存", MinWidth = 76, IsDefault = true, Style = (Style)window.FindResource("PrimaryButton")
        };
        saveButton.Click += (sender, e) => save();
        parts.Footer.Children.Add(cancel);
        parts.Footer.Children.Add(saveButton);
        return saveButton;
    }
}

internal sealed class StudyCardDialog
{
    public StudyCard Card { get; private set; }
    public bool Saved { get; private set; }

    private readonly Window window;
    private readonly LearnerProfile profile;
    private readonly TextBox topic;
    private readonly TextBox question;
    private readonly TextBox reference;
    private readonly TextBox source;
    private readonly ChoiceState subject;
    private readonly ChoiceState dimension;

    public StudyCardDialog(Window owner, LearnerProfile profile, StudyCard existing)
    {
        this.profile = profile;
        Card = existing ?? new StudyCard();
        window = StudyDialogUi.Create(owner, "新增复习卡", "新增复习卡",
            "卡片只保存问题与参考答案，不记录掌握状态；掌握程度由每次复习的结果推进。");
        var panel = ((DialogParts)window.Tag).Panel;
        string[] subjects = SubjectNames(profile);

        panel.Children.Add(StudyDialogUi.Label(window, "科目", new Thickness(0, 0, 0, 6)));
        subject = StudyDialogUi.Choices(window, subjects, Math.Max(0, Array.IndexOf(subjects, Card.Subject)));
        panel.Children.Add(subject.Panel);

        panel.Children.Add(StudyDialogUi.Label(window, "能力维度", new Thickness(0, 0, 0, 6)));
        dimension = StudyDialogUi.Choices(window, StudyPlan.Dimensions,
            Math.Max(0, Array.IndexOf(StudyPlan.Dimensions, Card.Dimension)));
        panel.Children.Add(dimension.Panel);

        panel.Children.Add(StudyDialogUi.Label(window, "主题", new Thickness(0, 0, 0, 6)));
        topic = StudyDialogUi.Field(window, Card.Topic, 0, false, 60);
        AutomationProperties.SetName(topic, "主题"); panel.Children.Add(topic);

        panel.Children.Add(StudyDialogUi.Label(window, "问题", new Thickness(0, 0, 0, 6)));
        question = StudyDialogUi.Field(window, Card.Question, 70, true, 600);
        AutomationProperties.SetName(question, "问题"); panel.Children.Add(question);

        panel.Children.Add(StudyDialogUi.Label(window, "参考答案", new Thickness(0, 0, 0, 6)));
        reference = StudyDialogUi.Field(window, Card.Reference, 150, true, 2000);
        AutomationProperties.SetName(reference, "参考答案"); panel.Children.Add(reference);

        panel.Children.Add(StudyDialogUi.Label(window, "出处（可留空）", new Thickness(0, 0, 0, 6)));
        source = StudyDialogUi.Field(window, Card.Source, 0, false, 300);
        AutomationProperties.SetName(source, "出处"); panel.Children.Add(source);

        StudyDialogUi.Buttons(window, Save).Content = "保存复习卡";
        window.Loaded += (sender, e) => question.Focus();
    }

    public void ShowDialog() { window.ShowDialog(); }

    private static string[] SubjectNames(LearnerProfile profile)
    {
        var names = profile.Subjects.Select(item => item.Name).ToArray();
        return names.Length > 0 ? names : new[] { "未分类" };
    }

    private void Save()
    {
        if (String.IsNullOrWhiteSpace(question.Text))
        {
            MessageBox.Show(window, "请写下复习卡的问题。", "新增复习卡", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Card.Subject = SubjectNames(profile)[subject.Index];
        Card.Dimension = StudyPlan.Dimensions[dimension.Index];
        Card.Topic = topic.Text.Trim();
        Card.Question = question.Text.Trim();
        Card.Reference = reference.Text.Trim();
        Card.Source = source.Text.Trim();
        Saved = true;
        window.Close();
    }
}

internal sealed class PracticeDialog
{
    public PracticeRecord Practice { get; private set; }
    public bool CreateCard { get; private set; }
    public bool Saved { get; private set; }

    private readonly Window window;
    private readonly LearnerProfile profile;
    private readonly TextBox topic;
    private readonly TextBox question;
    private readonly TextBox answer;
    private readonly TextBox reference;
    private readonly TextBox notes;
    private readonly TextBox source;
    private readonly ChoiceState subject;
    private readonly ChoiceState dimension;
    private readonly ChoiceState outcome;
    private readonly ChoiceState hint;
    private readonly CheckBox createCard;

    public PracticeDialog(Window owner, LearnerProfile profile, PracticeRecord draft)
    {
        this.profile = profile;
        Practice = draft;
        window = StudyDialogUi.Create(owner, "记录练习", "记录这次练习",
            "对齐成长档案：一次只记一个主要目标；结果只用未评估、需练习、通过、待复习四种状态。");
        var panel = ((DialogParts)window.Tag).Panel;
        string[] subjects = SubjectNames(profile);
        int subjectIndex = Array.IndexOf(subjects, draft.Subject);
        int dimensionIndex = Array.IndexOf(StudyPlan.Dimensions, draft.Dimension);
        int outcomeIndex = Array.IndexOf(StudyPlan.OutcomeValues, draft.Outcome);
        int hintIndex = Array.IndexOf(StudyPlan.HintLevels, draft.Hint);

        panel.Children.Add(StudyDialogUi.Label(window, "科目", new Thickness(0, 0, 0, 6)));
        subject = StudyDialogUi.Choices(window, subjects, Math.Max(0, subjectIndex));
        panel.Children.Add(subject.Panel);

        panel.Children.Add(StudyDialogUi.Label(window, "能力维度", new Thickness(0, 0, 0, 6)));
        dimension = StudyDialogUi.Choices(window, StudyPlan.Dimensions, Math.Max(0, dimensionIndex));
        panel.Children.Add(dimension.Panel);

        panel.Children.Add(StudyDialogUi.Label(window, "结果", new Thickness(0, 0, 0, 6)));
        outcome = StudyDialogUi.Choices(window, StudyPlan.OutcomeLabels, Math.Max(0, outcomeIndex));
        panel.Children.Add(outcome.Panel);

        panel.Children.Add(StudyDialogUi.Label(window, "提示程度", new Thickness(0, 0, 0, 6)));
        hint = StudyDialogUi.Choices(window, StudyPlan.HintLevels, Math.Max(0, hintIndex));
        panel.Children.Add(hint.Panel);

        panel.Children.Add(StudyDialogUi.Label(window, "主题", new Thickness(0, 0, 0, 6)));
        topic = StudyDialogUi.Field(window, draft.Topic, 0, false, 80);
        AutomationProperties.SetName(topic, "主题"); panel.Children.Add(topic);

        panel.Children.Add(StudyDialogUi.Label(window, "问题", new Thickness(0, 0, 0, 6)));
        question = StudyDialogUi.Field(window, draft.Question, 62, true, 600);
        AutomationProperties.SetName(question, "问题"); panel.Children.Add(question);

        panel.Children.Add(StudyDialogUi.Label(window, "我的回答（原话，不修改）", new Thickness(0, 0, 0, 6)));
        answer = StudyDialogUi.Field(window, draft.Answer, 90, true, 2000);
        AutomationProperties.SetName(answer, "我的回答"); panel.Children.Add(answer);

        panel.Children.Add(StudyDialogUi.Label(window, "导师反馈 / 参考答案", new Thickness(0, 0, 0, 6)));
        reference = StudyDialogUi.Field(window, draft.Reference, 120, true, 3000);
        AutomationProperties.SetName(reference, "参考答案"); panel.Children.Add(reference);

        panel.Children.Add(StudyDialogUi.Label(window, "薄弱点 / 下一步", new Thickness(0, 0, 0, 6)));
        notes = StudyDialogUi.Field(window, draft.WeakPoints, 60, true, 600);
        AutomationProperties.SetName(notes, "薄弱点"); panel.Children.Add(notes);

        panel.Children.Add(StudyDialogUi.Label(window, "出处（可留空）", new Thickness(0, 0, 0, 6)));
        source = StudyDialogUi.Field(window, draft.Source, 0, false, 300);
        AutomationProperties.SetName(source, "出处"); panel.Children.Add(source);

        createCard = new CheckBox
        {
            Content = "同时加入复习卡（按结果安排下次复习）", IsChecked = draft.Outcome != "NOT_ASSESSED",
            Foreground = (Brush)owner.FindResource("Ink"), Margin = new Thickness(0, 2, 0, 10)
        };
        AutomationProperties.SetName(createCard, "同时加入复习卡");
        panel.Children.Add(createCard);
        foreach (ToggleButton chip in outcome.Buttons)
        {
            chip.Checked += (sender, e) =>
            {
                if (outcome.Index != 0) createCard.IsChecked = true;
            };
        }

        StudyDialogUi.Buttons(window, Save).Content = "保存练习";
        window.Loaded += (sender, e) => question.Focus();
    }

    public void ShowDialog() { window.ShowDialog(); }

    private static string[] SubjectNames(LearnerProfile profile)
    {
        var names = profile.Subjects.Select(item => item.Name).ToArray();
        return names.Length > 0 ? names : new[] { "未分类" };
    }

    private void Save()
    {
        if (String.IsNullOrWhiteSpace(question.Text))
        {
            MessageBox.Show(window, "请写下这次练习的问题。", "记录练习", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Practice.Subject = SubjectNames(profile)[subject.Index];
        Practice.Dimension = StudyPlan.Dimensions[dimension.Index];
        Practice.Outcome = StudyPlan.OutcomeValues[outcome.Index];
        Practice.Hint = StudyPlan.HintLevels[hint.Index];
        Practice.Topic = topic.Text.Trim();
        Practice.Question = question.Text.Trim();
        Practice.Answer = answer.Text.Trim();
        Practice.Reference = reference.Text.Trim();
        Practice.WeakPoints = notes.Text.Trim();
        Practice.Source = source.Text.Trim();
        CreateCard = createCard.IsChecked == true;
        Saved = true;
        window.Close();
    }
}

internal static class ArchiveConfirmDialog
{
    public static bool Show(Window owner, string path, string block)
    {
        var window = StudyDialogUi.Create(owner, "追加到成长档案", "追加到成长档案",
            "会先备份原文件，再在末尾追加；不会改写上面的既有内容。");
        var panel = ((DialogParts)window.Tag).Panel;
        panel.Children.Add(StudyDialogUi.Label(window, "目标文件", new Thickness(0, 0, 0, 6)));
        var pathBox = new TextBox
        {
            Text = path, IsReadOnly = true, MaxLength = 500, Margin = new Thickness(0, 0, 0, 12)
        };
        AutomationProperties.SetName(pathBox, "目标文件");
        panel.Children.Add(pathBox);
        panel.Children.Add(StudyDialogUi.Label(window, "将追加的内容", new Thickness(0, 0, 0, 6)));
        var preview = new TextBox
        {
            Text = block, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            Height = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI"), FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        };
        AutomationProperties.SetName(preview, "追加内容预览");
        panel.Children.Add(preview);
        bool confirmed = false;
        var save = StudyDialogUi.Buttons(window, () => { confirmed = true; window.Close(); });
        save.Content = "追加";
        window.ShowDialog();
        return confirmed;
    }
}