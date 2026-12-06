using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string binaryDirectory = AppDomain.CurrentDomain.BaseDirectory;
        string desktop = Path.Combine(binaryDirectory, "desktop");
        bool check = args.Length == 1 && args[0] == "--check-sources";
        if (Array.IndexOf(args, "--remind") >= 0) return ReminderMode.Run(args);
        try
        {
            string home = WorkbenchProfile.OriginalHome(binaryDirectory);
            string legacyDirectory = Path.Combine(home, "data");
            var catalog = new KnowledgeCatalog(Path.GetDirectoryName(home.TrimEnd(Path.DirectorySeparatorChar)),
                Path.Combine(desktop, "knowledge-nodes.json"), Path.Combine(home, "examples", "knowledge"));
            if (check)
            {
                string settingsDirectory = WorkbenchProfile.SettingsDirectoryForSourceCheck(legacyDirectory,
                    WorkbenchProfile.DefaultDirectory(false));
                WorkbenchSettings sourceSettings = SettingsStore.Load(settingsDirectory);
                catalog.UseKnowledgeDirectory(sourceSettings.ResolveKnowledgeDirectory(catalog.DefaultKnowledgeDirectory));
                Console.WriteLine(catalog.CheckSources());
                return 0;
            }

            string state;
            string modelScopeDirectory;
            if (args.Length == 2 && args[0] == "--state-file")
            {
                state = Path.GetFullPath(args[1]);
                modelScopeDirectory = Path.GetDirectoryName(state);
            }
            else
            {
                string profileDirectory = WorkbenchProfile.DefaultDirectory(true);
                WorkbenchProfile.ImportLegacy(legacyDirectory, profileDirectory);
                state = Path.Combine(profileDirectory, WorkbenchProfile.LastNodeFileName);
                // Default launches keep the existing vault target. Explicit profiles use their own directory.
                modelScopeDirectory = legacyDirectory;
            }
            string stateDirectory = Path.GetDirectoryName(state);
            var store = new SettingsStore(stateDirectory, modelScopeDirectory);
            WorkbenchSettings settings = SettingsStore.Load(stateDirectory);
            catalog.UseKnowledgeDirectory(settings.ResolveKnowledgeDirectory(catalog.DefaultKnowledgeDirectory));
            var app = new Application();
            string index = Path.Combine(legacyDirectory, "学习资料索引");
            var library = new LocalLibrary(catalog, Path.Combine(index, "检索索引.sqlite3"));
            var agent = new LocalAgent(new AgentStore(stateDirectory), catalog, library, store.Instructions);
            var conversation = new ConversationWindow(desktop, state, index, catalog, store, settings, agent);
            return app.Run(conversation.Window);
        }
        catch (Exception failure)
        {
            if (check) Console.Error.WriteLine(failure.Message);
            else
            {
                LogStartupFailure(failure);
                MessageBox.Show("暂时无法打开个人工作台。\r\n" + failure.Message, "个人工作台");
            }
            return 1;
        }
    }

    private static void LogStartupFailure(Exception failure)
    {
        // Keep a local trace for support; the package directory itself may be read-only.
        try
        {
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "PersonalWorkbench-error.log"), failure.ToString(), Encoding.UTF8);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

[DataContract]
internal sealed class KnowledgeNode
{
    [DataMember(Name = "id")] public string Id { get; set; }
    [DataMember(Name = "parent")] public string Parent { get; set; }
    [DataMember(Name = "title")] public string Title { get; set; }
    [DataMember(Name = "summary")] public string Summary { get; set; }
    [DataMember(Name = "source")] public NodeSource Source { get; set; }
    [DataMember(Name = "related")] public string[] Related { get; set; }
    [DataMember(Name = "courseFiles")] public string[] CourseFiles { get; set; }
    [DataMember(Name = "keywords")] public string[] Keywords { get; set; }
}

[DataContract]
internal sealed class NodeSource
{
    [DataMember(Name = "path")] public string Path { get; set; }
    [DataMember(Name = "anchor")] public string Anchor { get; set; }
}

internal sealed class Excerpt
{
    public string FilePath;
    public string Location;
    public string Text = "";
    public string Issue = "";
    public bool CanOpen;
}

internal sealed class KnowledgeCatalog
{
    private readonly string workspace;
    private const string KnowledgePrefix = "个人/";
    private string knowledgeDirectory;
    private readonly List<KnowledgeNode> nodes;
    public readonly Dictionary<string, KnowledgeNode> ById;
    private readonly ILookup<string, KnowledgeNode> byParent;
    private readonly ILookup<string, KnowledgeNode> linkedFrom;

    public KnowledgeCatalog(string workspace, string manifest, string defaultKnowledgeDirectory)
    {
        this.workspace = Path.GetFullPath(workspace).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        DefaultKnowledgeDirectory = defaultKnowledgeDirectory;
        UseKnowledgeDirectory(DefaultKnowledgeDirectory);
        using (var input = File.OpenRead(manifest))
            nodes = (List<KnowledgeNode>)new DataContractJsonSerializer(typeof(List<KnowledgeNode>)).ReadObject(input);
        ById = nodes.ToDictionary(node => node.Id, StringComparer.Ordinal);
        byParent = nodes.ToLookup(node => node.Parent ?? "", StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            Ancestors(node).Count();
            foreach (var related in node.Related ?? new string[0])
                if (!ById.ContainsKey(related)) throw new InvalidDataException("未知的关联节点 " + related);
        }
        linkedFrom = nodes.SelectMany(node => (node.Related ?? new string[0]).Select(id => new { id, node }))
            .ToLookup(link => link.id, link => link.node, StringComparer.Ordinal);
    }

    public IEnumerable<KnowledgeNode> Children(string id) { return byParent[id]; }

    public IEnumerable<KnowledgeNode> RelatedTo(KnowledgeNode node)
    {
        return (node.Related ?? new string[0]).Select(id => ById[id]).Concat(linkedFrom[node.Id])
            .Where(other => other.Id != node.Id).Distinct();
    }

    public string DefaultKnowledgeDirectory { get; private set; }
    public string CurrentKnowledgeDirectory { get { return knowledgeDirectory; } }

    public bool UsesDefaultKnowledgeDirectory
    {
        get { return knowledgeDirectory.Equals(DefaultKnowledgeDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase); }
    }

    public void UseKnowledgeDirectory(string directory)
    {
        knowledgeDirectory = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    }

    public IEnumerable<KnowledgeNode> Ancestors(KnowledgeNode node)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal) { node.Id };
        while (!String.IsNullOrEmpty(node.Parent))
        {
            if (!visited.Add(node.Parent) || !ById.TryGetValue(node.Parent, out node))
                throw new InvalidDataException("知识树的父节点设置有误。");
            yield return node;
        }
    }

    public Excerpt ReadSource(NodeSource source)
    {
        string relative = source.Path.Replace('\\', '/');
        bool inKnowledge = relative.StartsWith(KnowledgePrefix, StringComparison.Ordinal);
        string root = inKnowledge ? knowledgeDirectory : workspace;
        string file = Path.GetFullPath(Path.Combine(root, inKnowledge ? relative.Substring(KnowledgePrefix.Length) : relative));
        if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("出处不在工作区内。");
        bool changedRoot = inKnowledge && !UsesDefaultKnowledgeDirectory;
        var excerpt = new Excerpt { FilePath = file, Location = changedRoot ? file : source.Path };
        string[] lines;
        bool docx = file.EndsWith(".docx", StringComparison.OrdinalIgnoreCase);
        try
        {
            if (!StudyPaths.NoReparsePoints(file))
            {
                excerpt.Issue = "原文位于重定向路径。";
                return excerpt;
            }
            excerpt.CanOpen = true;
            lines = docx ? StudyDocument.ReadDocxLines(file) : File.ReadAllLines(file, Encoding.UTF8);
        }
        catch (FileNotFoundException) { excerpt.CanOpen = false; excerpt.Issue = "本机找不到这份原文。"; return excerpt; }
        catch (DirectoryNotFoundException) { excerpt.CanOpen = false; excerpt.Issue = "本机找不到这份原文。"; return excerpt; }
        catch (IOException) { excerpt.Issue = "暂时无法读取原文。"; return excerpt; }
        catch (UnauthorizedAccessException) { excerpt.Issue = "当前账户无法读取原文。"; return excerpt; }
        catch (InvalidDataException) { lines = null; }
        catch (XmlException) { lines = null; }
        if (docx && (lines == null || String.IsNullOrEmpty(source.Anchor)))
        {
            excerpt.Location = "资料目录";
            excerpt.Text = "资料目录 · " + relative;
            return excerpt;
        }
        int start = Array.FindIndex(lines, line => line.StartsWith(source.Anchor, StringComparison.Ordinal));
        if (start < 0)
        {
            excerpt.Issue = "原文章节的位置已变化，可以打开文件查看。";
            return excerpt;
        }

        bool markdown = file.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
        int end = Math.Min(lines.Length - 1, start + (markdown ? 23 : 13));
        if (markdown)
        {
            int level = Regex.Match(lines[start], @"^(#{1,6})\s").Groups[1].Length;
            string boundary = level > 0 ? "^#{1," + level + @"}\s" : @"^(?:#{1,6}\s|\*\*[^*]+\*\*)";
            for (int i = start + 1; i <= end; i++)
            {
                if (Regex.IsMatch(lines[i], boundary)) { end = i - 1; break; }
            }
        }
        while (end > start && String.IsNullOrWhiteSpace(lines[end])) end--;
        excerpt.Location = String.Format("{0}  ·  第 {1}–{2} 行", excerpt.Location, start + 1, end + 1);
        if (docx) excerpt.Location += "（DOCX 提取文本）";
        excerpt.Text = String.Join(Environment.NewLine, Enumerable.Range(start, end - start + 1)
            .Select(index => String.Format("{0,4}  {1}", index + 1, lines[index])));
        return excerpt;
    }

    public string CheckSources()
    {
        int count = 0;
        foreach (var node in nodes.Where(node => node.Source != null))
        {
            var excerpt = ReadSource(node.Source);
            if (excerpt.Issue.Length > 0) throw new InvalidDataException(node.Id + " · " + excerpt.Location);
            count++;
        }
        return String.Format("Validated {0} nodes and {1} local sources.", nodes.Count, count);
    }
}

internal sealed class KnowledgeBrowser
{
    public Window Window { get; private set; }
    public WorkbenchSettings Settings { get { return settings; } }
    private readonly KnowledgeCatalog catalog;
    private readonly string stateFile;
    private readonly SettingsStore settingsStore;
    private WorkbenchSettings settings;
    private readonly string indexDirectory;
    private readonly string settingsView;
    private readonly Dictionary<string, TreeViewItem> treeItems = new Dictionary<string, TreeViewItem>();
    private readonly TreeView tree;
    private readonly TextBox search;
    private readonly Button treeButton;
    private readonly KnowledgeMap map;
    private string activeNode = "checkpoint";
    private Excerpt activeSource;
    private bool rebuilding;
    private bool compact;
    private bool treeVisible;
    private bool detailOpen;
    private bool showGraph;
    private bool wholeLibrary;

    public KnowledgeBrowser(Window window, KnowledgeCatalog catalog, string stateFile, SettingsStore settingsStore,
        WorkbenchSettings settings, string indexDirectory, string settingsView, string initialNode = null)
    {
        Window = window;
        WindowChrome.UseDarkTitleBar(Window);
        this.catalog = catalog;
        this.stateFile = Path.GetFullPath(stateFile);
        this.settingsStore = settingsStore;
        this.settings = settings;
        this.indexDirectory = indexDirectory;
        this.settingsView = settingsView;
        if (settings.Startup == "map") activeNode = "knowledge-map";
        if (settings.Startup == "last" && settings.RememberLastNode && File.Exists(this.stateFile))
        {
            string previous = File.ReadAllText(this.stateFile).Trim();
            if (catalog.ById.ContainsKey(previous)) activeNode = previous;
        }
        if (initialNode != null && catalog.ById.ContainsKey(initialNode)) activeNode = initialNode;
        tree = View<TreeView>("NodeTree");
        search = View<TextBox>("Search");
        treeButton = View<Button>("ToggleTree");
        wholeLibrary = initialNode == null && settings.Startup != "checkpoint";
        map = new KnowledgeMap(catalog, View<Canvas>("MapCanvas"), View<ScrollViewer>("MapViewport"), SelectNode);
        View<Label>("SearchLabel").Target = search;
        tree.SelectedItemChanged += (sender, e) =>
        {
            var item = e.NewValue as TreeViewItem;
            if (!rebuilding && item != null) ShowNode((KnowledgeNode)item.Tag, true);
        };
        search.TextChanged += (sender, e) => RefreshTree();
        treeButton.Click += (sender, e) => SetTreeVisible(!treeVisible);
        var back = View<Button>("BackToConversation");
        back.Visibility = window.Owner == null ? Visibility.Collapsed : Visibility.Visible;
        back.Click += (sender, e) => window.Close();
        View<Button>("TreeMode").Click += (sender, e) => SetMapView(false, wholeLibrary);
        View<Button>("GraphMode").Click += (sender, e) => SetMapView(true, wholeLibrary);
        View<Button>("ScopeAll").Click += (sender, e) => SetMapView(showGraph, true);
        View<Button>("ScopeBranch").Click += (sender, e) => SetMapView(showGraph, false);
        View<Button>("ZoomIn").Click += (sender, e) => map.Zoom(1.2);
        View<Button>("ZoomOut").Click += (sender, e) => map.Zoom(1 / 1.2);
        View<Button>("ZoomFit").Click += (sender, e) => map.Fit();
        View<Button>("ToggleDetails").Click += (sender, e) =>
        {
            detailOpen = !detailOpen;
            UpdateDetailLayout();
        };
        window.SizeChanged += (sender, e) => UpdateDetailLayout();
        window.PreviewKeyDown += (sender, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (e.IsRepeat) return;
                if (treeVisible)
                {
                    SetTreeVisible(false);
                    treeButton.Focus();
                }
                else window.Close();
                return;
            }
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            if (e.Key == Key.OemComma)
            {
                OpenSettings();
                e.Handled = true;
                return;
            }
            if (e.Key != Key.K) return;
            SetTreeVisible(true);
            e.Handled = true;
        };
        View<Button>("OpenSource").Click += (sender, e) => OpenSource();
        View<Button>("SettingsButton").Click += (sender, e) => OpenSettings();
        RefreshTree();
        ApplyReaderSettings();
        ShowNode(catalog.ById[activeNode], false);
    }

    private T View<T>(string name) where T : class { return (T)Window.FindName(name); }

    private void OpenSettings()
    {
        var form = new SettingsDialog(Window, settingsView, settings, settingsStore, catalog.DefaultKnowledgeDirectory, indexDirectory);
        form.ShowDialog();
        if (form.SavedSettings == null) return;
        settings = form.SavedSettings;
        catalog.UseKnowledgeDirectory(settings.ResolveKnowledgeDirectory(catalog.DefaultKnowledgeDirectory));
        ApplyReaderSettings();
        ShowNode(catalog.ById[activeNode], false);
    }

    private void ApplyReaderSettings()
    {
        var summary = View<TextBlock>("NodeSummary");
        summary.FontSize = 15 + settings.LargerText;
        summary.LineHeight = 23 + settings.LargerText;
        View<TextBox>("SourceText").FontSize = 14 + settings.LargerText;
        UpdateDetailLayout();
    }

    private void UpdateDetailLayout()
    {
        double width = Window.ActualWidth > 0 ? Window.ActualWidth : Window.Width;
        bool narrow = width < 960;
        if (narrow && !compact && settings.AutoCollapseTree) SetTreeVisible(false);
        compact = narrow;
        var details = View<Border>("Details");
        Grid.SetColumn(details, compact ? 0 : 1);
        Grid.SetRow(details, compact ? 1 : 0);
        details.BorderThickness = compact ? new Thickness(0, 1, 0, 0) : new Thickness(1, 0, 0, 0);
        View<ColumnDefinition>("DetailColumn").Width = compact ? new GridLength(0) : new GridLength(42, GridUnitType.Star);
        View<RowDefinition>("DetailRow").Height = compact ? new GridLength(detailOpen ? 212 : 41) : new GridLength(0);
        var toggle = View<Button>("ToggleDetails");
        toggle.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        toggle.Content = detailOpen ? "收起节点详情" : "节点详情 · " + catalog.ById[activeNode].Title;
        View<ScrollViewer>("Reader").Visibility = compact && !detailOpen ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SetTreeVisible(bool visible)
    {
        treeVisible = visible;
        View<Border>("Navigation").Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        treeButton.Content = visible ? "收起查找" : "查找节点";
        if (visible)
        {
            search.Focus();
            search.SelectAll();
        }
    }

    private void SetMapView(bool graph, bool all)
    {
        if (graph == showGraph && all == wholeLibrary) return;
        showGraph = graph;
        wholeLibrary = all;
        RefreshMap(catalog.ById[activeNode]);
    }

    private void RefreshMap(KnowledgeNode node)
    {
        SetMapButton("TreeMode", !showGraph);
        SetMapButton("GraphMode", showGraph);
        SetMapButton("ScopeAll", wholeLibrary);
        SetMapButton("ScopeBranch", !wholeLibrary);
        View<Button>("ScopeBranch").Content = showGraph ? "当前节点" : "当前分支";
        View<Border>("GraphLegend").Visibility = showGraph ? Visibility.Visible : Visibility.Collapsed;
        map.Show(node, showGraph, wholeLibrary);
    }

    private void SetMapButton(string name, bool selected)
    {
        var button = View<Button>(name);
        if (selected)
        {
            button.Background = (Brush)Window.FindResource("MapSelected");
            button.BorderBrush = (Brush)Window.FindResource("Accent");
        }
        else
        {
            button.ClearValue(Control.BackgroundProperty);
            button.ClearValue(Control.BorderBrushProperty);
        }
    }

    private void RefreshTree()
    {
        string query = search.Text.Trim();
        rebuilding = true;
        try
        {
            tree.Items.Clear();
            treeItems.Clear();
            foreach (var node in catalog.Children(""))
            {
                var item = CreateTreeItem(node, query, false);
                if (item != null) tree.Items.Add(item);
            }
            if (treeItems.ContainsKey(activeNode)) SelectNode(activeNode);
            var notice = View<TextBlock>("SearchNotice");
            notice.Text = "没有找到对应的知识节点。";
            notice.Visibility = tree.Items.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        finally { rebuilding = false; }
    }

    private TreeViewItem CreateTreeItem(KnowledgeNode node, string query, bool ancestorMatched)
    {
        string key = node.Title + " " + (node.Source == null ? "" : node.Source.Path) + " " + String.Join(" ", node.Keywords ?? new string[0]);
        bool matches = ancestorMatched || key.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        var children = catalog.Children(node.Id).Select(child => CreateTreeItem(child, query, matches)).Where(item => item != null).ToList();
        if (!matches && children.Count == 0) return null;

        var itemView = new TreeViewItem
        {
            Tag = node,
            Header = new TextBlock
            {
                Text = node.Title,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = node.Source == null ? FontWeights.SemiBold : FontWeights.Normal
            },
            IsExpanded = query.Length > 0 && children.Count > 0
        };
        AutomationProperties.SetName(itemView, node.Title);
        foreach (var child in children) itemView.Items.Add(child);
        treeItems.Add(node.Id, itemView);
        return itemView;
    }

    private void SelectNode(string id)
    {
        if (!treeItems.ContainsKey(id)) search.Clear();
        TreeViewItem item;
        if (!treeItems.TryGetValue(id, out item)) return;
        foreach (var parent in catalog.Ancestors((KnowledgeNode)item.Tag)) treeItems[parent.Id].IsExpanded = true;
        item.IsSelected = true;
        item.BringIntoView();
    }

    private void ShowNode(KnowledgeNode node, bool remember)
    {
        activeNode = node.Id;
        RefreshMap(node);
        UpdateDetailLayout();
        var trail = View<TextBlock>("Trail");
        trail.Text = String.Join("  /  ", catalog.Ancestors(node).Reverse().Select(parent => parent.Title));
        trail.Visibility = trail.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        View<TextBlock>("NodeTitle").Text = node.Title;
        View<TextBlock>("NodeSummary").Text = node.Summary;

        var links = View<WrapPanel>("ConnectionLinks");
        links.Children.Clear();
        var neighbors = catalog.RelatedTo(node).ToArray();
        View<TextBlock>("ConnectionTitle").Text = neighbors.Length == 0 ? "下级节点" : "关联节点";
        foreach (var neighbor in catalog.Children(node.Id).Concat(neighbors).Distinct())
        {
            var button = new Button { Content = neighbor.Title, Margin = new Thickness(0, 0, 8, 6), Tag = neighbor.Id };
            button.Click += (sender, e) => SelectNode((string)((Button)sender).Tag);
            links.Children.Add(button);
        }
        View<StackPanel>("NodeConnections").Visibility = links.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        activeSource = node.Source == null ? null : catalog.ReadSource(node.Source);
        View<Border>("SourceSection").Visibility = activeSource == null ? Visibility.Collapsed : Visibility.Visible;
        if (activeSource != null)
        {
            View<TextBlock>("SourceLocation").Text = activeSource.Location;
            var sourceText = View<TextBox>("SourceText");
            sourceText.Text = activeSource.Text;
            sourceText.Visibility = activeSource.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            View<Button>("OpenSource").Visibility = settings.AllowOpenOriginal && activeSource.CanOpen ? Visibility.Visible : Visibility.Collapsed;
            SetSourceStatus(activeSource.Issue);
        }
        if (remember && settings.RememberLastNode) SaveNode(node.Id);
        View<ScrollViewer>("Reader").ScrollToTop();
    }

    private void SetSourceStatus(string issue)
    {
        var status = View<TextBlock>("SourceStatus");
        status.Text = issue;
        status.Visibility = issue.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SaveNode(string id)
    {
        try
        {
            SettingsStore.WriteLocalState(stateFile, stream =>
            {
                byte[] value = Encoding.UTF8.GetBytes(id);
                stream.Write(value, 0, value.Length);
            });
        }
        catch (IOException) { SetSourceStatus("暂时无法保存上次浏览的位置。"); }
        catch (UnauthorizedAccessException) { SetSourceStatus("当前账户无法保存上次浏览的位置。"); }
    }

    private void OpenSource()
    {
        if (!settings.AllowOpenOriginal || activeSource == null || !activeSource.CanOpen) return;
        if (!File.Exists(activeSource.FilePath))
        {
            SetSourceStatus("本机找不到这份原文。");
            return;
        }
        WorkbenchView.OpenOriginal(activeSource.FilePath);
    }
}
