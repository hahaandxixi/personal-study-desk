using System;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;

internal sealed class InstructionsDialog
{
    private readonly AssistantInstructions rules;
    private readonly Window window;
    private readonly TextBox editor;
    private readonly TextBlock status;
    private readonly Button save;
    private byte[] original;
    private string savedText;

    public InstructionsDialog(Window owner, string xaml, AssistantInstructions rules)
    {
        this.rules = rules;
        window = WorkbenchView.Load(xaml);
        window.Owner = owner;
        WindowChrome.UseDarkTitleBar(window);
        editor = (TextBox)window.FindName("RulesEditor");
        status = (TextBlock)window.FindName("RulesStatus");
        save = (Button)window.FindName("SaveRules");
        ((TextBox)window.FindName("RulesPath")).Text = rules.FilePath;
        ((Button)window.FindName("ReloadRules")).Click += (sender, e) => Reload();
        ((Button)window.FindName("OpenNotepad")).Click += (sender, e) => OpenNotepad();
        save.Click += (sender, e) => Save();
        editor.TextChanged += (sender, e) => save.IsEnabled = HasDraft;
        window.Loaded += (sender, e) => editor.Focus();
        Reload();
    }

    public void ShowDialog() { window.ShowDialog(); }

    private bool HasDraft { get { return savedText != null && editor.Text != savedText; } }

    private void Reload()
    {
        if (HasDraft && MessageBox.Show(window, "重新读取将放弃此窗口未保存的草稿。需要保留时，请先复制草稿。",
            "重新读取 AGENTS.md", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        try
        {
            byte[] snapshot = rules.ReadSnapshot();
            string text = AssistantInstructions.Decode(snapshot);
            original = snapshot;
            editor.IsUndoEnabled = false;
            editor.Text = text;
            editor.IsUndoEnabled = true;
            savedText = editor.Text;
            editor.IsReadOnly = false;
            save.IsEnabled = false;
            status.Text = "";
        }
        catch (InvalidOperationException error) { status.Text = error.Message; }
    }

    private void Save()
    {
        if (!HasDraft) return;
        try
        {
            if (!rules.TrySave(original, editor.Text))
            {
                status.Text = "磁盘上的文件已更改。草稿仍在，可先复制草稿，再点「重新读取」。";
                return;
            }
            window.DialogResult = true;
        }
        catch (AssistantInstructionsRecoveryException error) { status.Text = error.Message; }
        catch (IOException) { status.Text = "暂时无法保存 AGENTS.md，草稿仍在。请检查文件后重试。"; }
        catch (UnauthorizedAccessException) { status.Text = "当前账户无法保存 AGENTS.md，草稿仍在。"; }
        catch (System.Text.EncoderFallbackException) { status.Text = "草稿中有无法保存为 UTF-8 的字符，请修改后重试。"; }
    }

    private void OpenNotepad()
    {
        try
        {
            if (rules.CreateEmptyIfMissing() && original == null && savedText != null) original = new byte[0];
            WorkbenchView.OpenOriginal(rules.FilePath);
            status.Text = (HasDraft ? "草稿仍保留在此窗口。" : "") + "在记事本保存后，可点「重新读取」。";
        }
        catch (IOException) { status.Text = "暂时无法打开 AGENTS.md，请检查文件后重试。"; }
        catch (UnauthorizedAccessException) { status.Text = "当前账户无法打开 AGENTS.md。"; }
        catch (Win32Exception) { status.Text = "无法启动 Windows 记事本。"; }
    }
}
