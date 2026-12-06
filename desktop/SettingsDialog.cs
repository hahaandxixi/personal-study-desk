using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Forms = System.Windows.Forms;

internal sealed class SettingsDialog
{
    private readonly Window window;
    private readonly SettingsStore store;
    private readonly string defaultKnowledgeDirectory;
    private WorkbenchSettings initial;
    private string selectedKnowledgeDirectory;
    private string keyOrigin;
    private bool savedKeyExists;
    private bool credentialStatusUnavailable;
    private bool forgetKey;
    private bool testingModel;
    public WorkbenchSettings SavedSettings { get; private set; }

    public SettingsDialog(Window owner, string xaml, WorkbenchSettings settings, SettingsStore store,
        string defaultKnowledgeDirectory, string indexDirectory, bool openModel = false)
    {
        this.initial = settings;
        this.store = store;
        this.defaultKnowledgeDirectory = defaultKnowledgeDirectory;
        using (var input = File.OpenRead(xaml)) window = (Window)XamlReader.Load(input);
        window.Owner = owner;
        WindowChrome.UseDarkTitleBar(window);
        window.Resources.MergedDictionaries.Add(owner.Resources);

        string startup = settings.Startup == "map" ? "StartupMap" : settings.Startup == "checkpoint" ? "StartupCheckpoint" : "StartupLast";
        string textSize = settings.LargerText >= 4 ? "TextLargest" : settings.LargerText >= 2 ? "TextLarger" : "TextNormal";
        Get<RadioButton>(startup).IsChecked = true;
        Get<RadioButton>(textSize).IsChecked = true;
        Get<CheckBox>("CollapseTree").IsChecked = settings.AutoCollapseTree;
        Get<CheckBox>("AllowOriginal").IsChecked = settings.AllowOpenOriginal;
        Get<CheckBox>("RememberNode").IsChecked = settings.RememberLastNode;
        Get<CheckBox>("EnableModel").IsChecked = settings.EnableModel;
        Get<CheckBox>("EnableGuidanceShortcuts").IsChecked = settings.EnableGuidanceShortcuts;
        Get<CheckBox>("EnableLocalTools").IsChecked = settings.EnableLocalTools;
        Get<CheckBox>("EnableReviewReminder").IsChecked = settings.EnableReviewReminder;
        Get<CheckBox>("EnableSystemReminder").IsChecked = settings.EnableSystemReminder;
        Get<TextBox>("ReminderTime").Text = settings.ReminderTime ?? "20:00";
        Get<TextBox>("ApiBase").Text = settings.ApiBase ?? "";
        Get<TextBox>("ModelName").Text = settings.ModelName ?? "";
        foreach (string level in DeepSeekThinking.Levels)
        {
            var option = new RadioButton { Content = DeepSeekThinking.Label(level), Tag = level, GroupName = "DeepSeekEffort",
                Margin = new Thickness(0, 0, 20, 0), IsChecked = level == DeepSeekThinking.Normalize(settings.DeepSeekEffort) };
            option.Checked += (sender, e) => UpdateSaveState();
            Get<WrapPanel>("DeepSeekLevels").Children.Add(option);
        }
        keyOrigin = ReadKeyOrigin();
        SetDirectory(settings.KnowledgeDirectory);
        Get<TextBox>("IndexPath").Text = indexDirectory;
        Get<Button>("OpenIndex").IsEnabled = Directory.Exists(indexDirectory);
        Get<Button>("OpenIndex").Click += (sender, e) => OpenDirectory(indexDirectory);
        Get<Button>("ChooseDirectory").Click += (sender, e) => ChooseDirectory();
        Get<Button>("DefaultDirectory").Click += (sender, e) => SetDirectory("");
        Get<Button>("EditInstructions").Click += (sender, e) =>
            new InstructionsDialog(window, Path.Combine(Path.GetDirectoryName(xaml), "Instructions.xaml"), store.Instructions).ShowDialog();
        Get<ListBox>("Sections").SelectionChanged += (sender, e) => ShowSection();
        foreach (var name in new[] { "StartupLast", "StartupCheckpoint", "StartupMap", "TextNormal", "TextLarger", "TextLargest",
            "CollapseTree", "AllowOriginal", "RememberNode", "EnableModel", "EnableGuidanceShortcuts", "EnableLocalTools", "EnableReviewReminder", "EnableSystemReminder" })
        {
            var option = Get<System.Windows.Controls.Primitives.ToggleButton>(name);
            option.Checked += (sender, e) => UpdateSaveState();
            option.Unchecked += (sender, e) => UpdateSaveState();
        }
        Get<TextBox>("ApiBase").TextChanged += (sender, e) => ModelAddressChanged();
        Get<TextBox>("ModelName").TextChanged += (sender, e) => ModelFieldsChanged();
        Get<PasswordBox>("SessionKey").PasswordChanged += (sender, e) => ModelFieldsChanged();
        Get<Button>("ForgetModelKey").Click += (sender, e) =>
        {
            forgetKey = !forgetKey;
            ModelFieldsChanged();
        };
        Get<Button>("TestModel").Click += async (sender, e) => await TestModel();
        Get<Button>("SaveSettings").Click += (sender, e) => Save();
        if (openModel) Get<ListBox>("Sections").SelectedIndex = 3;
        else ShowSection();
    }

    public void ShowDialog() { window.ShowDialog(); }

    private T Get<T>(string id) where T : class { return (T)window.FindName(id); }

    private void ShowSection()
    {
        var current = Get<ListBox>("Sections").SelectedIndex;
        Get<StackPanel>("GeneralSection").Visibility = current == 0 ? Visibility.Visible : Visibility.Collapsed;
        Get<StackPanel>("WorkspaceSection").Visibility = current == 1 ? Visibility.Visible : Visibility.Collapsed;
        Get<StackPanel>("AccessSection").Visibility = current == 2 ? Visibility.Visible : Visibility.Collapsed;
        Get<StackPanel>("ModelSection").Visibility = current == 3 ? Visibility.Visible : Visibility.Collapsed;
        Get<StackPanel>("ExtensionsSection").Visibility = current == 4 ? Visibility.Visible : Visibility.Collapsed;
        Get<ScrollViewer>("SettingsReader").ScrollToTop();
        if (current == 3) RefreshKeyStatus();
    }

    private WorkbenchSettings ReadControls()
    {
        return new WorkbenchSettings
        {
            Startup = Get<RadioButton>("StartupMap").IsChecked == true ? "map" : Get<RadioButton>("StartupCheckpoint").IsChecked == true ? "checkpoint" : "last",
            LargerText = Get<RadioButton>("TextLargest").IsChecked == true ? 4 : Get<RadioButton>("TextLarger").IsChecked == true ? 2 : 0,
            AutoCollapseTree = Get<CheckBox>("CollapseTree").IsChecked == true,
            KnowledgeDirectory = selectedKnowledgeDirectory,
            AllowOpenOriginal = Get<CheckBox>("AllowOriginal").IsChecked == true,
            RememberLastNode = Get<CheckBox>("RememberNode").IsChecked == true,
            EnableModel = Get<CheckBox>("EnableModel").IsChecked == true,
            ApiBase = Get<TextBox>("ApiBase").Text.Trim(),
            ModelName = Get<TextBox>("ModelName").Text.Trim(),
            DeepSeekEffort = (string)Get<WrapPanel>("DeepSeekLevels").Children.OfType<RadioButton>().First(option => option.IsChecked == true).Tag,
            EnableGuidanceShortcuts = Get<CheckBox>("EnableGuidanceShortcuts").IsChecked == true,
            EnableLocalTools = Get<CheckBox>("EnableLocalTools").IsChecked == true,
            EnableReviewReminder = Get<CheckBox>("EnableReviewReminder").IsChecked == true,
            EnableSystemReminder = Get<CheckBox>("EnableSystemReminder").IsChecked == true,
            ReminderTime = Get<TextBox>("ReminderTime").Text.Trim()
        };
    }

    private int CountSettingsChanges(WorkbenchSettings editing)
    {
        return new[] {
            editing.Startup != initial.Startup,
            editing.LargerText != initial.LargerText,
            editing.AutoCollapseTree != initial.AutoCollapseTree,
            !String.Equals(editing.KnowledgeDirectory, initial.KnowledgeDirectory ?? "", StringComparison.OrdinalIgnoreCase),
            editing.AllowOpenOriginal != initial.AllowOpenOriginal,
            editing.RememberLastNode != initial.RememberLastNode,
            editing.EnableModel != initial.EnableModel,
            editing.ApiBase != initial.ApiBase,
            editing.ModelName != initial.ModelName,
            editing.DeepSeekEffort != DeepSeekThinking.Normalize(initial.DeepSeekEffort),
            editing.EnableGuidanceShortcuts != initial.EnableGuidanceShortcuts,
            editing.EnableLocalTools != initial.EnableLocalTools,
            editing.EnableReviewReminder != initial.EnableReviewReminder,
            editing.EnableSystemReminder != initial.EnableSystemReminder,
            !String.Equals(editing.ReminderTime, initial.ReminderTime, StringComparison.Ordinal)
        }.Count(value => value);
    }

    private void UpdateSaveState()
    {
        Get<StackPanel>("DeepSeekThinkingSection").Visibility = DeepSeekThinking.Supports(Get<TextBox>("ApiBase").Text.Trim())
            ? Visibility.Visible : Visibility.Collapsed;
        bool typed = HasTypedKey();
        int changed = CountSettingsChanges(ReadControls()) + (typed || forgetKey ? 1 : 0);
        Get<Button>("SaveSettings").IsEnabled = changed > 0 && !testingModel;
        Get<TextBlock>("SaveStatus").Text = changed > 0 ? String.Format("{0} 项更改尚未保存", changed) : "";

        bool sessionKeyExists = keyOrigin != null && store.Model.HasSessionKey(keyOrigin);
        string hint = keyOrigin == null ? "请填写有效的接口地址。" :
            credentialStatusUnavailable ? "无法确认此接口的本机密钥状态。" :
            savedKeyExists ? "此接口已在本机保存密钥。留空可保留。" : "此接口未在本机保存密钥。";
        if (sessionKeyExists) hint += "本次运行使用单独输入的密钥。";
        Get<TextBlock>("ModelKeyHint").Text = forgetKey ? "点「保存」后清除此接口的本机和本次运行密钥。" : hint;
        var forget = Get<Button>("ForgetModelKey");
        forget.Content = forgetKey ? "撤销忘记" : "忘记此接口的密钥";
        forget.IsEnabled = !testingModel && !typed && (forgetKey || savedKeyExists || sessionKeyExists || credentialStatusUnavailable);
        Get<PasswordBox>("SessionKey").IsEnabled = !testingModel && !forgetKey;
        Get<CheckBox>("RememberModelKey").IsEnabled = !testingModel && !forgetKey;
        Get<Button>("TestModel").IsEnabled = !testingModel && !forgetKey;
    }

    private bool HasTypedKey()
    {
        using (var password = Get<PasswordBox>("SessionKey").SecurePassword) return password.Length > 0;
    }

    private void ModelFieldsChanged()
    {
        Get<TextBlock>("ModelFeedback").Text = "";
        UpdateSaveState();
    }

    private string ReadKeyOrigin()
    {
        try { return ModelSession.Origin(Get<TextBox>("ApiBase").Text.Trim()); }
        catch (ArgumentException) { return null; }
    }

    private void ModelAddressChanged()
    {
        string origin = ReadKeyOrigin();
        if (origin == keyOrigin)
        {
            ModelFieldsChanged();
            return;
        }
        keyOrigin = origin;
        forgetKey = false;
        bool discardTypedKey = HasTypedKey();
        if (discardTypedKey) Get<PasswordBox>("SessionKey").Clear();
        Get<TextBlock>("ModelFeedback").Text = discardTypedKey ? "接口来源已更改，请重新输入 API 密钥。" : "";
        RefreshKeyStatus();
    }

    private void RefreshKeyStatus()
    {
        savedKeyExists = false;
        credentialStatusUnavailable = false;
        try { savedKeyExists = keyOrigin != null && store.Model.HasSavedKey(keyOrigin); }
        catch (ModelCredentialException) { credentialStatusUnavailable = true; }
        UpdateSaveState();
    }

    private async Task TestModel()
    {
        if (testingModel || forgetKey) return;
        var feedback = Get<TextBlock>("ModelFeedback");
        ModelConnection connection;
        try { connection = store.Model.Connect(ReadControls(), Get<PasswordBox>("SessionKey").Password); }
        catch (ArgumentException error) { feedback.Text = error.Message; return; }
        catch (InvalidOperationException error) { feedback.Text = error.Message; return; }
        testingModel = true;
        Get<TextBox>("ApiBase").IsReadOnly = true;
        Get<TextBox>("ModelName").IsReadOnly = true;
        UpdateSaveState();
        feedback.Text = "正在发送一条测试消息…";
        string result;
        try { await Task.Run(() => connection.Test()).ConfigureAwait(false); result = "连接成功，已收到模型回复。"; }
        catch (InvalidOperationException error) { result = error.Message; }
        catch (Exception) { result = "测试未完成，请核对接口配置和网络状态。"; }
        if (window.Dispatcher.HasShutdownStarted) return;
        await window.Dispatcher.InvokeAsync(() =>
        {
            if (!window.IsVisible) return;
            testingModel = false;
            feedback.Text = result;
            Get<TextBox>("ApiBase").IsReadOnly = false;
            Get<TextBox>("ModelName").IsReadOnly = false;
            UpdateSaveState();
        }).Task.ConfigureAwait(false);
    }

    private void ChooseDirectory()
    {
        using (var picker = new Forms.FolderBrowserDialog())
        {
            picker.Description = "选择个人知识库的根文件夹";
            picker.SelectedPath = Get<TextBox>("KnowledgePath").Text;
            picker.ShowNewFolderButton = false;
            if (picker.ShowDialog() == Forms.DialogResult.OK) SetDirectory(picker.SelectedPath);
        }
    }

    private void SetDirectory(string path)
    {
        string selected = String.IsNullOrWhiteSpace(path) ? "" : Path.GetFullPath(path);
        selectedKnowledgeDirectory = String.Equals(selected.TrimEnd(Path.DirectorySeparatorChar), defaultKnowledgeDirectory,
            StringComparison.OrdinalIgnoreCase) ? "" : selected;
        Get<TextBox>("KnowledgePath").Text = selectedKnowledgeDirectory.Length == 0 ? defaultKnowledgeDirectory : selectedKnowledgeDirectory;
        Get<Button>("DefaultDirectory").IsEnabled = selectedKnowledgeDirectory.Length > 0;
        UpdateSaveState();
    }

    private void OpenDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            Get<TextBlock>("SaveStatus").Text = "本机找不到资料索引文件夹。";
            return;
        }
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Process.Start(new ProcessStartInfo(explorer, "\"" + path + "\"") { UseShellExecute = true });
    }

    private void Save()
    {
        if (testingModel) return;
        WorkbenchSettings editing = ReadControls();
        if (editing.EnableSystemReminder && !SystemReminder.IsValidTime(editing.ReminderTime))
        {
            Get<TextBlock>("SaveStatus").Text = "提醒时间请用 HH:mm（例如 20:00）。";
            return;
        }
        if (!Directory.Exists(editing.ResolveKnowledgeDirectory(defaultKnowledgeDirectory)))
        {
            Get<TextBlock>("SaveStatus").Text = "知识库文件夹不存在，请重新选择。";
            return;
        }
        string key = Get<PasswordBox>("SessionKey").Password;
        bool settingsChanged = CountSettingsChanges(editing) > 0;
        try
        {
            if (editing.EnableModel || key.Length > 0) ModelSession.Endpoint(editing);
            ModelSession.ValidateKey(key);
            if (settingsChanged)
            {
                store.Save(editing);
                initial = editing;
                SavedSettings = editing;
            }
            if (forgetKey) store.Model.ForgetKey(keyOrigin);
            else if (key.Length > 0)
                store.Model.SaveManualKey(keyOrigin, key, Get<CheckBox>("RememberModelKey").IsChecked == true);
        }
        catch (ArgumentException error) { Get<TextBlock>("SaveStatus").Text = error.Message; return; }
        catch (IOException) { Get<TextBlock>("SaveStatus").Text = "暂时无法保存设置，请检查文件后重试。\r\n" + store.FilePath; return; }
        catch (UnauthorizedAccessException) { Get<TextBlock>("SaveStatus").Text = "当前账户无法保存设置文件。\r\n" + store.FilePath; return; }
        catch (ModelCredentialException error)
        {
            RefreshKeyStatus();
            Get<TextBlock>("SaveStatus").Text = (settingsChanged ? "其他设置已保存。" : "") + error.Message;
            return;
        }
        SavedSettings = editing;
        window.DialogResult = true;
    }
}
