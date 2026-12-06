using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

// Manages one Windows Scheduled Task that runs the workbench with --remind once a day.
// The task launches the stable source executable (not the versioned WindowsApps path),
// so updating the MSIX does not break the reminder.
internal static class SystemReminder
{
    public const string TaskName = "PersonalStudyDesk Review Reminder";

    public static string ExecutablePath()
    {
        try
        {
            string home = WorkbenchProfile.OriginalHome(AppDomain.CurrentDomain.BaseDirectory);
            string candidate = Path.Combine(home, "PersonalWorkbench.exe");
            if (File.Exists(candidate)) return candidate;
        }
        catch (Exception) { }
        try { return Process.GetCurrentProcess().MainModule.FileName; }
        catch (Exception) { return null; }
    }

    public static bool IsValidTime(string time)
    {
        DateTime parsed;
        return DateTime.TryParseExact((time ?? "").Trim(), "HH:mm", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out parsed);
    }

    public static bool Exists()
    {
        string ignored;
        return Run("/Query /TN \"" + TaskName + "\"", out ignored);
    }

    public static bool Apply(bool enabled, string time, out string message)
    {
        message = "";
        if (!enabled)
        {
            if (!Exists()) return true;
            return Delete(out message);
        }
        if (!IsValidTime(time))
        {
            message = "提醒时间请用 HH:mm（例如 20:00）。";
            return false;
        }
        string exe = ExecutablePath();
        if (String.IsNullOrEmpty(exe) || !File.Exists(exe))
        {
            message = "找不到工作台可执行文件，无法创建系统提醒。";
            return false;
        }
        string target = exe.IndexOf(' ') >= 0 ? "\"" + exe + "\" --remind" : exe + " --remind";
        string arguments = String.Format(CultureInfo.InvariantCulture,
            "/Create /TN \"{0}\" /SC DAILY /ST {1} /TR \"{2}\" /IT /F", TaskName, time.Trim(), target);
        return Run(arguments, out message);
    }

    public static bool Delete(out string message)
    {
        return Run("/Delete /TN \"" + TaskName + "\" /F", out message);
    }

    private static bool Run(string arguments, out string message)
    {
        message = "";
        try
        {
            var info = new ProcessStartInfo("schtasks.exe", arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var process = Process.Start(info))
            {
                string output = process.StandardOutput.ReadToEnd();
                string error = process.StandardError.ReadToEnd();
                if (!process.WaitForExit(15000))
                {
                    try { process.Kill(); }
                    catch (Exception) { }
                    message = "schtasks 超时。";
                    return false;
                }
                message = (output + " " + error).Trim();
                return process.ExitCode == 0;
            }
        }
        catch (Exception exception)
        {
            message = exception.Message;
            return false;
        }
    }
}
