using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

internal sealed class LocalToolsDialog
{
    private readonly Window window;
    private readonly LocalAgent agent;
    private readonly Func<Window, AgentSource, UIElement> sourceView;
    private readonly TextBox query;
    private readonly TextBox todoInput;
    private readonly Border draft;
    private readonly ListBox todos;
    private readonly ListBox filter;
    private bool searching;

    public LocalToolsDialog(Window owner, string xaml, LocalAgent agent, Func<Window, AgentSource, UIElement> sourceView)
    {
        this.agent = agent;
        this.sourceView = sourceView;
        window = WorkbenchView.Load(xaml);
        window.Owner = owner;
        WindowChrome.UseDarkTitleBar(window);
        query = Get<TextBox>("SearchInput");
        todoInput = Get<TextBox>("TodoInput");
        draft = Get<Border>("DraftPanel");
        todos = Get<ListBox>("TodoList");
        filter = Get<ListBox>("TodoFilter");

        Get<ListBox>("Sections").SelectionChanged += (sender, e) => ShowSection();
        Get<Button>("SearchButton").Click += async (sender, e) => await Search();
        query.PreviewKeyDown += async (sender, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (!e.IsRepeat) await Search();
        };
        Get<Button>("DraftButton").Click += (sender, e) => PrepareDraft();
        Get<Button>("DiscardTodoButton").Click += (sender, e) => CloseDraft();
        Get<Button>("SaveTodoButton").Click += (sender, e) => SaveDraft();
        Get<Button>("ToggleTodoButton").Click += (sender, e) => ChangeTodo();
        filter.SelectionChanged += (sender, e) => LoadTodos();
        todos.SelectionChanged += (sender, e) =>
            Get<Button>("ToggleTodoButton").IsEnabled = todos.SelectedItem != null;
        window.Loaded += (sender, e) => query.Focus();
    }

    public void ShowDialog() { window.ShowDialog(); }

    private T Get<T>(string name) where T : class { return (T)window.FindName(name); }

    private void ShowSection()
    {
        bool showSearch = Get<ListBox>("Sections").SelectedIndex == 0;
        Get<DockPanel>("SearchSection").Visibility = showSearch ? Visibility.Visible : Visibility.Collapsed;
        Get<DockPanel>("TodoSection").Visibility = showSearch ? Visibility.Collapsed : Visibility.Visible;
        if (!showSearch) LoadTodos();
    }

    private async Task Search()
    {
        if (searching) return;
        var status = Get<TextBlock>("SearchStatus");
        string keywords = query.Text.Trim();
        if (keywords.Length == 0) { status.Text = "输入要查的关键词或文件名。"; return; }
        var results = Get<StackPanel>("SearchResults");
        results.Children.Clear();
        searching = true;
        Get<Button>("SearchButton").IsEnabled = false;
        query.IsReadOnly = true;
        status.Text = "正在查找本机资料…";
        try
        {
            var sources = await Task.Run(() => agent.SearchMaterials(keywords));
            if (!window.IsVisible) return;
            foreach (AgentSource source in sources) results.Children.Add(sourceView(window, source));
            status.Text = sources.Length == 0 ? "没有找到匹配的出处。可以换个关键词或输入完整文件名。" : "找到 " + sources.Length + " 条出处。";
            Get<ScrollViewer>("SearchScroll").ScrollToTop();
        }
        catch (IOException error) { status.Text = error.Message; }
        catch (UnauthorizedAccessException error) { status.Text = error.Message; }
        finally
        {
            searching = false;
            query.IsReadOnly = false;
            Get<Button>("SearchButton").IsEnabled = true;
        }
    }

    private void PrepareDraft()
    {
        var status = Get<TextBlock>("TodoStatus");
        if (String.IsNullOrWhiteSpace(todoInput.Text)) { status.Text = "先写下要记的事。"; return; }
        LocalTodo entry = LocalAgent.DraftTodo(todoInput.Text);
        if (entry.Text.Length == 0) { status.Text = "请补上要做的事。"; return; }
        draft.Visibility = Visibility.Visible;
        todoInput.IsReadOnly = true;
        Get<Button>("DraftButton").IsEnabled = false;
        Get<TextBox>("DraftTitle").Text = entry.Text;
        Get<TextBox>("DraftDue").Text = entry.Due;
        status.Text = "";
        Get<TextBox>("DraftTitle").Focus();
    }

    private void CloseDraft()
    {
        draft.Visibility = Visibility.Collapsed;
        todoInput.IsReadOnly = false;
        Get<Button>("DraftButton").IsEnabled = true;
        Get<TextBlock>("TodoStatus").Text = "";
        todoInput.Focus();
    }

    private void SaveDraft()
    {
        string title = Get<TextBox>("DraftTitle").Text.Trim();
        if (title.Length == 0) { Get<TextBlock>("TodoStatus").Text = "请填写待办标题。"; return; }
        string due = Get<TextBox>("DraftDue").Text.Trim();
        var status = Get<TextBlock>("TodoStatus");
        try
        {
            var saved = agent.SaveTodo(title, due);
            CloseDraft();
            todoInput.Clear();
            string today = LocalAgent.Today;
            int target = due.Length > 0 && String.CompareOrdinal(due, today) <= 0 ? 0 : 1;
            if (filter.SelectedIndex == target) RenderTodos(saved);
            else filter.SelectedIndex = target;
            status.Text = "已保存待办。";
        }
        catch (ArgumentException error) { status.Text = error.Message; }
        catch (IOException error) { status.Text = error.Message; }
        catch (UnauthorizedAccessException error) { status.Text = error.Message; }
    }

    private void ChangeTodo()
    {
        var entry = (LocalTodo)todos.SelectedItem;
        var status = Get<TextBlock>("TodoStatus");
        try
        {
            RenderTodos(agent.SetTodoDone(entry.Id, !entry.Done));
            status.Text = entry.Done ? "已恢复为待完成。" : "已标为完成。";
        }
        catch (InvalidOperationException error) { status.Text = error.Message; }
        catch (IOException error) { status.Text = error.Message; }
        catch (UnauthorizedAccessException error) { status.Text = error.Message; }
    }

    private void LoadTodos()
    {
        try { RenderTodos(agent.Load()); }
        catch (IOException error) { Get<TextBlock>("TodoStatus").Text = error.Message; }
        catch (UnauthorizedAccessException error) { Get<TextBlock>("TodoStatus").Text = error.Message; }
    }

    private void RenderTodos(AgentData data)
    {
        int selection = filter.SelectedIndex;
        bool completed = selection == 2;
        string today = LocalAgent.Today;
        var items = data.Todos.Where(todo => todo.Done == completed && (selection != 0 ||
            (!String.IsNullOrEmpty(todo.Due) && String.CompareOrdinal(todo.Due, today) <= 0)))
            .OrderBy(todo => String.IsNullOrEmpty(todo.Due) ? "9999" : todo.Due, StringComparer.Ordinal)
            .ThenBy(todo => todo.Id).ToArray();
        todos.ItemsSource = items;
        var empty = Get<TextBlock>("TodoEmpty");
        empty.Text = selection == 0 ? "今天没有待办，也没有逾期项。" : completed ? "还没有已完成的待办。" : "还没有待完成的事项。";
        empty.Visibility = items.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Get<Button>("ToggleTodoButton").Content = completed ? "恢复待办" : "标为完成";
    }
}
