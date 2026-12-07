using System.Linq;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

// Turns one AgentTurn into the visual unit of the transcript: a user bubble plus a run
// card (header, thinking, tool steps, answer, citations, actions). The same primitives
// are reused for the live run shown while the model is working.
internal sealed class AgentTranscript
{
    private readonly Window window;
    private WorkbenchSettings settings;
    private readonly KnowledgeCatalog catalog;
    private readonly Action<string> openNode;
    private readonly Action<AgentSource> openChatTurn;
    private readonly Action<string> notice;
    private readonly Action retry;
    private readonly Action<AgentTurn> recordPractice;

    public AgentTranscript(Window window, WorkbenchSettings settings, KnowledgeCatalog catalog,
        Action<string> openNode, Action<AgentSource> openChatTurn, Action<string> notice, Action retry, Action<AgentTurn> recordPractice)
    {
        this.window = window;
        this.settings = settings;
        this.catalog = catalog;
        this.openNode = openNode;
        this.openChatTurn = openChatTurn;
        this.notice = notice;
        this.retry = retry;
        this.recordPractice = recordPractice;
    }

    public UIElement RenderTurn(AgentTurn turn, bool latest)
    {
        var pair = new StackPanel { Margin = new Thickness(0, 0, 0, 8), Tag = turn };
        pair.Children.Add(UserBubble(turn));
        pair.Children.Add(RunCard(turn, latest));
        return pair;
    }

    // Optimistically rendered bubble shown while a run is in flight.
    public UIElement PendingBubble(string request)
    {
        return UserBubble(new AgentTurn { Request = request });
    }

    public void UpdateSettings(WorkbenchSettings current) { settings = current; }

    private Brush Res(string key) { return (Brush)window.FindResource(key); }

    private TextBlock Label(string text, double size, string brushKey)
    {
        return new TextBlock
        {
            Text = text, FontSize = size, Foreground = Res(brushKey), TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    private UIElement UserBubble(AgentTurn turn)
    {
        string request = turn.Request ?? "";
        var body = AgentMarkdown.Body(request, 14 + settings.LargerText, Res("Ink"), Res("Accent"), 23 + settings.LargerText);
        var bubble = new Border
        {
            Background = Res("SurfaceRaised"), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(13, 9, 13, 9), MaxWidth = 620,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(64, 0, 0, 12),
            Child = body
        };
        var menu = new ContextMenu();
        var copy = new MenuItem { Header = "复制" };
        copy.Click += (sender, e) => Copy(request);
        menu.Items.Add(copy);
        bubble.ContextMenu = menu;
        AutomationProperties.SetName(bubble, "我的消息");
        return bubble;
    }

    private UIElement RunCard(AgentTurn turn, bool latest)
    {
        var content = new StackPanel();
        content.Children.Add(RunHeader(turn));
        if (!String.IsNullOrEmpty(turn.Thinking)) content.Children.Add(Thinking(turn));
        if (turn.Steps != null && turn.Steps.Length > 0)
        {
            var steps = new StackPanel { Margin = new Thickness(0, 1, 0, 9) };
            foreach (AgentStep step in turn.Steps) steps.Children.Add(new StepView(this, step).Element);
            bool failed = turn.Steps.Any(step => step.Status == "failed");
            content.Children.Add(Disclosure("查阅过程", turn.Steps.Length + " 步" + (failed ? " · 有未完成步骤" : ""),
                steps, false, new Thickness(0, 0, 0, 6)));
        }
        content.Children.Add(Answer(turn));
        if (turn.Sources != null && turn.Sources.Length > 0) content.Children.Add(Sources(turn.Sources, "出处"));
        else if (turn.GuidedMaterials != null && turn.GuidedMaterials.Length > 0)
            content.Children.Add(Sources(turn.GuidedMaterials, "本轮资料"));
        content.Children.Add(Actions(turn, latest));

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(Avatar());
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);
        return grid;
    }

    private UIElement Avatar()
    {
        return new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Res("AccentSoft"),
            BorderBrush = Res("Line"), BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 8, 0),
            Child = new TextBlock
            {
                Text = "助", FontSize = 10.5, Foreground = Res("Accent"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
    }

    private UIElement RunHeader(AgentTurn turn)
    {
        var header = new Grid { Margin = new Thickness(0, 3, 0, 5) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        string model = ShortModel(turn.ModelTarget);
        TextBlock name = Label(model.Length > 0 ? model : (turn.Action ?? "回复"), 12.5, "InkSoft");
        name.FontWeight = FontWeights.SemiBold;
        left.Children.Add(name);
        if (turn.Action == "学习指导")
        {
            left.Children.Add(Chip("学习指导", "AccentSoft", "Accent"));
        }
        if (turn.GuidedTopic != null && turn.GuidedTopic.Length > 0)
            left.Children.Add(Chip("主题 · " + Shorten(turn.GuidedTopic, 18), null, "Muted"));
        if (turn.Stopped)
            left.Children.Add(Chip("已停止", null, "Danger"));
        if (turn.DurationMs > 0)
        {
            var duration = Label(FormatDuration(turn.DurationMs), 11.5, "Faint");
            duration.Margin = new Thickness(8, 0, 0, 0);
            left.Children.Add(duration);
        }
        header.Children.Add(left);

        string stamp = Stamp(turn.CreatedAt);
        if (stamp.Length > 0)
        {
            var time = Label(stamp, 11, "Faint");
            time.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(time, 1);
            header.Children.Add(time);
        }
        return header;
    }

    private UIElement Chip(string text, string backgroundKey, string foregroundKey)
    {
        return new Border
        {
            Background = backgroundKey == null ? Brushes.Transparent : Res(backgroundKey),
            BorderBrush = Res("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9),
            Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(7, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = text, FontSize = 10.5, Foreground = Res(foregroundKey) }
        };
    }

    private UIElement Thinking(AgentTurn turn)
    {
        var body = new TextBlock
        {
            Text = turn.Thinking, FontSize = 12.5 + settings.LargerText, Foreground = Res("Muted"),
            TextWrapping = TextWrapping.Wrap, LineHeight = 19 + settings.LargerText, FontStyle = FontStyles.Italic,
            Margin = new Thickness(0, 2, 0, 6)
        };
        string meta = turn.Thinking.Length > 40 ? "已折叠 · " + turn.Thinking.Length + " 字" : "";
        return Disclosure("思考", meta, body, false, new Thickness(0, 0, 0, 4));
    }

    private UIElement Answer(AgentTurn turn)
    {
        string reply = turn.Reply ?? "";
        if (String.IsNullOrWhiteSpace(reply)) reply = turn.Stopped ? "已停止本轮生成。" : "（没有可显示的正文）";
        var host = new Border { Child = AgentMarkdown.Render(reply, 14 + settings.LargerText, Res("Ink"), Res("Muted"),
            Res("Accent"), Res("Line"), Res("Bg0")) };
        return host;
    }

    private UIElement Sources(AgentSource[] sources, string label)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var items = new StackPanel();
        foreach (AgentSource source in sources)
        {
            var card = SourceCard(source, window);
            items.Children.Add(Disclosure(
                Shorten(source.Title ?? "出处", 42), source.Location ?? "", card, false, new Thickness(0, 4, 0, 0)));
        }
        if (sources.Length > 3)
        {
            panel.Children.Add(Disclosure(label + " · " + sources.Length, "", items, false, new Thickness(0, 2, 0, 0)));
        }
        else
        {
            var title = Label(label + " · " + sources.Length, 11.5, "Muted");
            title.FontWeight = FontWeights.SemiBold;
            panel.Children.Add(title);
            panel.Children.Add(items);
        }
        return panel;
    }

    private UIElement Actions(AgentTurn turn, bool latest)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var copy = new Button { Content = "复制", Style = (Style)window.FindResource("GhostButton"), FontSize = 11.5 };
        copy.Click += (sender, e) => Copy(turn.Reply);
        AutomationProperties.SetName(copy, "复制这条回复");
        row.Children.Add(copy);
        if (latest && retry != null)
        {
            var again = new Button { Content = "重试", Style = (Style)window.FindResource("GhostButton"), FontSize = 11.5, Margin = new Thickness(4, 0, 0, 0) };
            again.Click += (sender, e) => retry();
            AutomationProperties.SetName(again, "重新发送这条问题");
            row.Children.Add(again);
        }
        if (recordPractice != null && turn.Action == "学习指导")
        {
            var record = new Button
            {
                Content = "记录练习", Style = (Style)window.FindResource("GhostButton"), FontSize = 11.5,
                Margin = new Thickness(4, 0, 0, 0), ToolTip = "把这次作答存进学习记录，并可加入复习卡"
            };
            record.Click += (sender, e) => recordPractice(turn);
            AutomationProperties.SetName(record, "记录这次练习");
            row.Children.Add(record);
        }
        return row;
    }

    // A collapsible row used by thinking blocks and citation cards.
    private UIElement Disclosure(string title, string meta, UIElement body, bool expanded, Thickness margin)
    {
        var panel = new StackPanel { Margin = margin };
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var chevron = new TextBlock
        {
            Text = expanded ? "▾" : "▸", FontSize = 10.5, Foreground = Res("Faint"),
            Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center
        };
        header.Children.Add(chevron);
        var titleText = Label(title, 11.5, "Muted");
        titleText.FontWeight = FontWeights.SemiBold;
        titleText.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(titleText, 1);
        header.Children.Add(titleText);
        if (!String.IsNullOrEmpty(meta))
        {
            var metaText = Label(meta, 11, "Faint");
            metaText.Margin = new Thickness(8, 0, 0, 0);
            metaText.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(metaText, 2);
            header.Children.Add(metaText);
        }
        var toggle = new Button
        {
            Content = header, Style = (Style)window.FindResource("GhostButton"),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0, 2, 6, 2),
            MinHeight = 22, Background = Brushes.Transparent
        };
        AutomationProperties.SetName(toggle, title);
        var host = new Border
        {
            Child = body, Margin = new Thickness(16, 3, 0, 2),
            Visibility = expanded ? Visibility.Visible : Visibility.Collapsed
        };
        toggle.Click += (sender, e) =>
        {
            bool open = host.Visibility != Visibility.Visible;
            host.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            chevron.Text = open ? "▾" : "▸";
        };
        panel.Children.Add(toggle);
        panel.Children.Add(host);
        return panel;
    }

    // Citation card shared with the local tools dialog (which passes expanded: true).
    public UIElement SourceCard(AgentSource source, Window owner)
    {
        var body = new StackPanel();
        var location = Label(source.Location ?? "", 11, "Muted");
        body.Children.Add(location);
        if (!String.IsNullOrEmpty(source.Preview))
        {
            string preview = source.Url == null || source.Preview.Length <= 900 ? source.Preview : source.Preview.Substring(0, 900) + "…";
            var quote = AgentMarkdown.Body(preview, 12.5 + settings.LargerText, Res("InkSoft"), Res("Accent"), 20);
            quote.Margin = new Thickness(0, 6, 0, 6);
            body.Children.Add(quote);
        }
        var links = new WrapPanel();
        if (source.ChatId != null)
        {
            var original = new Button { Content = "回到这一轮", Style = (Style)window.FindResource("GhostButton") };
            original.Click += (sender, e) => openChatTurn(source);
            links.Children.Add(original);
        }
        if (source.NodeId != null && catalog.ById.ContainsKey(source.NodeId))
        {
            var node = new Button { Content = "在知识树查看", Style = (Style)window.FindResource("GhostButton"), FontSize = 11.5, Margin = new Thickness(0, 2, 6, 0) };
            node.Click += (sender, e) => openNode(source.NodeId);
            links.Children.Add(node);
        }
        bool web = AgentSource.PublicLink(source.Url);
        if (web || settings.AllowOpenOriginal && source.CanOpen)
        {
            var open = new Button { Content = web ? "打开网页" : "打开原文", Style = (Style)window.FindResource("GhostButton"), FontSize = 11.5, Margin = new Thickness(0, 2, 6, 0) };
            open.Click += (sender, e) =>
            {
                try
                {
                    if (web) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(source.Url) { UseShellExecute = true });
                    else WorkbenchView.OpenOriginal(source.Path);
                }
                catch (Exception failure)
                {
                    MessageBox.Show(owner ?? window, failure.Message, "无法打开原文", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };
            links.Children.Add(open);
        }
        if (links.Children.Count > 0) body.Children.Add(links);
        return new Border
        {
            Background = Res("Surface"), BorderBrush = Res("LineSoft"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 2, 0, 2), Child = body
        };
    }

    private void Copy(string text)
    {
        if (String.IsNullOrEmpty(text)) return;
        try
        {
            Clipboard.SetText(text);
            if (notice != null) notice("已复制到剪贴板。");
        }
        catch (Exception)
        {
            if (notice != null) notice("暂时无法访问剪贴板。");
        }
    }

    public static string ShortModel(string target)
    {
        if (String.IsNullOrEmpty(target)) return "";
        int space = target.LastIndexOf(' ');
        return space >= 0 ? target.Substring(space + 1) : target;
    }

    private static string Shorten(string text, int limit)
    {
        if (String.IsNullOrEmpty(text)) return "";
        string flat = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return flat.Length <= limit ? flat : flat.Substring(0, limit) + "…";
    }

    public static string Stamp(long ticks)
    {
        if (ticks <= 0) return "";
        DateTime time = new DateTime(ticks).ToLocalTime();
        return time.Date == DateTime.Today ? time.ToString("HH:mm") : time.ToString("M月d日 HH:mm");
    }

    public static string FormatDuration(int milliseconds)
    {
        if (milliseconds <= 0) return "";
        if (milliseconds < 1000) return milliseconds + " ms";
        return (milliseconds / 1000.0).ToString("0.0") + " s";
    }

    public LiveRun BeginRun(string label)
    {
        return new LiveRun(this, label);
    }

    internal sealed class LiveRun
    {
        private readonly AgentTranscript owner;
        private readonly StackPanel steps = new StackPanel { Margin = new Thickness(0, 1, 0, 6) };
        private readonly TextBlock status;
        private readonly TextBlock liveThinking;
        private readonly ScrollViewer thinkingScroll;
        private readonly Dictionary<int, StepView> rows = new Dictionary<int, StepView>();

        public UIElement Element { get; private set; }

        public LiveRun(AgentTranscript owner, string label)
        {
            this.owner = owner;
            var content = new StackPanel();
            var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 5) };
            var name = owner.Label(label, 12.5, "InkSoft");
            name.FontWeight = FontWeights.SemiBold;
            header.Children.Add(name);
            status = owner.Label("正在思考…", 11, "Accent");
            status.Margin = new Thickness(9, 0, 0, 0);
            header.Children.Add(status);
            content.Children.Add(header);
            liveThinking = owner.Label("", 12.5 + owner.settings.LargerText, "Muted");
            AutomationProperties.SetAutomationId(liveThinking, "LiveThinking");
            thinkingScroll = new ScrollViewer { Content = liveThinking, MaxHeight = 120,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 2, 0, 6) };
            content.Children.Add(thinkingScroll);
            content.Children.Add(steps);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(owner.Avatar());
            Grid.SetColumn(content, 1);
            grid.Children.Add(content);
            Element = grid;
        }

        public void SetStatus(string text)
        {
            status.Text = text;
        }

        public void UpdateThinking(string text)
        {
            if (text.Length == 0) return;
            bool follow = thinkingScroll.ScrollableHeight - thinkingScroll.VerticalOffset < 2;
            thinkingScroll.Visibility = Visibility.Visible;
            liveThinking.Text = text;
            status.Text = "正在思考…";
            if (follow) thinkingScroll.ScrollToEnd();
        }

        public void AddStep(AgentStep step)
        {
            StepView view;
            if (step.Status == "running")
            {
                view = new StepView(owner, step);
                rows[step.Seq] = view;
                steps.Children.Add(view.Element);
            }
            else if (rows.TryGetValue(step.Seq, out view))
            {
                view.Update(step);
            }
            else
            {
                view = new StepView(owner, step);
                rows[step.Seq] = view;
                steps.Children.Add(view.Element);
            }
            status.Text = step.Status == "running" ? (step.Kind == "note" ? step.Name + "…" : "正在调用本机工具…") : "正在整理回答…";
        }

    }

    internal sealed class StepView
    {
        public UIElement Element { get; private set; }
        private readonly AgentTranscript owner;
        private readonly Ellipse dot;
        private readonly TextBlock status;
        private readonly TextBlock result;
        private readonly Border host;
        private readonly TextBlock chevron;
        private readonly TextBlock detail;

        public StepView(AgentTranscript owner, AgentStep step)
        {
            this.owner = owner;
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(15) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            dot = new Ellipse
            {
                Width = 6, Height = 6, Fill = DotBrush(step.Status),
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(1, 8, 0, 0)
            };
            row.Children.Add(dot);

            var content = new StackPanel();
            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            chevron = new TextBlock
            {
                Text = "▸", FontSize = 10, Foreground = owner.Res("Faint"), Margin = new Thickness(0, 1, 5, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            left.Children.Add(chevron);
            var name = owner.Label(step.Name ?? "步骤", 12, "InkSoft");
            left.Children.Add(name);
            detail = owner.Label(step.Detail ?? "", 11.5, "Muted");
            detail.Margin = new Thickness(7, 0, 0, 0);
            detail.TextTrimming = TextTrimming.CharacterEllipsis;
            left.Children.Add(detail);
            header.Children.Add(left);
            status = owner.Label("", 11, "Faint");
            status.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(status, 1);
            header.Children.Add(status);
            content.Children.Add(header);

            result = new TextBlock
            {
                Text = "", FontSize = 11.5, Foreground = owner.Res("InkSoft"), TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI"), Margin = new Thickness(16, 5, 0, 3)
            };
            host = new Border { Child = result, Visibility = Visibility.Collapsed };
            content.Children.Add(host);

            var button = new Button
            {
                Content = content, Style = (Style)owner.window.FindResource("GhostButton"),
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(2, 2, 4, 2),
                MinHeight = 24, Background = Brushes.Transparent
            };
            AutomationProperties.SetName(button, (step.Name ?? "步骤") + " " + (step.Status ?? ""));
            button.Click += (sender, e) =>
            {
                bool open = host.Visibility != Visibility.Visible;
                host.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                chevron.Text = open ? "▾" : "▸";
            };
            Grid.SetColumn(button, 1);
            row.Children.Add(button);
            Element = row;
            Update(step);
        }

        public void Update(AgentStep step)
        {
            dot.Fill = DotBrush(step.Status);
            string state = step.Status == "running" ? "进行中" : step.Status == "failed" ? "失败" : step.Status == "stopped" ? "已停止" : "完成";
            status.Text = state + (step.DurationMs > 0 ? " · " + AgentTranscript.FormatDuration(step.DurationMs) : "");
            status.Foreground = step.Status == "failed" ? owner.Res("Danger")
                : step.Status == "running" ? owner.Res("Accent") : owner.Res("Faint");
            if (step.Detail != null) detail.Text = step.Detail;
            if (!String.IsNullOrEmpty(step.Result))
            {
                result.Text = step.Result;
                chevron.Text = host.Visibility == Visibility.Visible ? "▾" : "▸";
            }
            else
            {
                chevron.Text = " ";
            }
        }

        private Brush DotBrush(string status)
        {
            if (status == "failed") return owner.Res("Danger");
            if (status == "running") return owner.Res("Accent");
            if (status == "note") return owner.Res("Muted");
            return owner.Res("Success");
        }
    }
}
