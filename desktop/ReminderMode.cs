using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

// Headless mode used by the scheduled task: read the default workbench data, compute
// due review cards and show a small reminder window. It never opens the main window;
// clicking "去复习" launches the normal workbench.
internal static class ReminderMode
{
    public static int Run(string[] args)
    {
        string stateFile = Argument(args, "--state-file");
        string directory = ResolveDirectory(stateFile);
        WorkbenchSettings settings;
        try { settings = SettingsStore.Load(directory); }
        catch (Exception) { return 0; }
        if (!settings.EnableSystemReminder) return 0;

        AgentData data;
        try { data = new AgentStore(directory).Load(); }
        catch (Exception) { return 0; }
        int due = StudyPlan.DueCount(StudyPlan.Of(data.Learning), DateTime.UtcNow.Ticks);
        if (due <= 0) return 0;
        Application.Run(new ReminderForm(due));
        return 0;
    }

    private static string ResolveDirectory(string stateFile)
    {
        if (!String.IsNullOrEmpty(stateFile)) return Path.GetDirectoryName(Path.GetFullPath(stateFile));
        string profile = WorkbenchProfile.DefaultDirectory(false);
        if (profile != null && File.Exists(Path.Combine(profile, "workbench-agent.json"))) return profile;
        try { return Path.Combine(WorkbenchProfile.OriginalHome(AppDomain.CurrentDomain.BaseDirectory), "data"); }
        catch (Exception) { return AppDomain.CurrentDomain.BaseDirectory; }
    }

    private static string Argument(string[] args, string name)
    {
        for (int i = 0; i + 1 < args.Length; i++)
            if (String.Equals(args[i], name, StringComparison.Ordinal)) return args[i + 1];
        return null;
    }

    private static void OpenApp()
    {
        try
        {
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
        }
        catch (Exception) { }
    }

    private sealed class ReminderForm : Form
    {
        public ReminderForm(int due)
        {
            Text = "个人工作台 · 复习提醒";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = true;
            ClientSize = new Size(390, 156);
            BackColor = Color.FromArgb(24, 25, 27);
            ForeColor = Color.FromArgb(238, 233, 223);
            Font = new Font("Microsoft YaHei UI", 10f);
            Padding = new Padding(0);

            var title = new Label
            {
                Text = "有 " + due + " 张复习卡到期",
                Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold),
                ForeColor = Color.FromArgb(238, 233, 223),
                AutoSize = true, Location = new Point(22, 22)
            };
            var hint = new Label
            {
                Text = "先回忆，再看答案；评完分会自动安排下次复习。",
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = Color.FromArgb(168, 162, 150),
                AutoSize = true, Location = new Point(24, 62)
            };
            var go = new Button
            {
                Text = "去复习", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(52, 44, 36),
                ForeColor = Color.FromArgb(230, 174, 112), Size = new Size(92, 32), Location = new Point(196, 104)
            };
            go.FlatAppearance.BorderColor = Color.FromArgb(163, 116, 73);
            go.Click += (sender, e) => { OpenApp(); Close(); };
            var later = new Button
            {
                Text = "稍后", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(37, 38, 41),
                ForeColor = Color.FromArgb(238, 233, 223), Size = new Size(76, 32), Location = new Point(296, 104)
            };
            later.FlatAppearance.BorderColor = Color.FromArgb(52, 54, 57);
            later.Click += (sender, e) => Close();

            Controls.Add(title);
            Controls.Add(hint);
            Controls.Add(go);
            Controls.Add(later);

            var timer = new Timer { Interval = 30000 };
            timer.Tick += (sender, e) => { timer.Stop(); Close(); };
            timer.Start();
        }
    }
}
