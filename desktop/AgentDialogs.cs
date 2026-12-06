using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

// Small modal prompt used for renaming a session. WPF has no built-in text prompt and
// pulling in Microsoft.VisualBasic for InputBox is not worth the dependency.
internal static class PromptDialog
{
    public static string Show(Window owner, string title, string label, string value)
    {
        string result = null;
        var window = new Window
        {
            Title = title, Width = 430, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Background = (Brush)owner.FindResource("Bg2"), Foreground = (Brush)owner.FindResource("Ink"),
            FontFamily = new FontFamily("Microsoft YaHei UI"), FontSize = 13.5
        };
        window.Resources.MergedDictionaries.Add(owner.Resources);

        var input = new TextBox { Text = value ?? "", MaxLength = 60, Margin = new Thickness(0, 6, 0, 16) };
        AutomationProperties.SetName(input, label);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "取消", MinWidth = 72, IsCancel = true, Style = (Style)owner.FindResource("GhostButton") };
        var save = new Button { Content = "保存", MinWidth = 72, IsDefault = true, Margin = new Thickness(8, 0, 0, 0), Style = (Style)owner.FindResource("PrimaryButton") };
        save.Click += (sender, e) =>
        {
            result = input.Text.Trim();
            window.Close();
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);

        var body = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
        body.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = (Brush)owner.FindResource("Muted") });
        body.Children.Add(input);
        body.Children.Add(buttons);
        window.Content = body;
        window.Loaded += (sender, e) => { input.Focus(); input.SelectAll(); };
        window.ShowDialog();
        return String.IsNullOrEmpty(result) ? null : result;
    }
}
