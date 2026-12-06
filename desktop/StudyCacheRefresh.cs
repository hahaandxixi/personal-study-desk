using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text;
using System.Threading.Tasks;

internal static class StudyCacheRefresh
{
    private const string Python = "python.exe";
    private const long InProgress = -1;
    private static readonly long FailureCooldown = 5 * Stopwatch.Frequency;
    private static readonly Dictionary<string, long> Refreshes =
        new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

    internal static void Queue(string sourceRoot, string cacheFile)
    {
        if (String.IsNullOrWhiteSpace(sourceRoot) || String.IsNullOrWhiteSpace(cacheFile)) return;
        try
        {
            sourceRoot = Path.GetFullPath(sourceRoot);
            cacheFile = Path.GetFullPath(cacheFile);
        }
        catch (ArgumentException) { return; }
        catch (NotSupportedException) { return; }
        catch (IOException) { return; }
        catch (SecurityException) { return; }

        lock (Refreshes)
        {
            long state;
            if (Refreshes.TryGetValue(cacheFile, out state) &&
                (state == InProgress || Stopwatch.GetTimestamp() < state)) return;
            Refreshes[cacheFile] = InProgress;
        }

        Task.Run(() => Refresh(sourceRoot, cacheFile));
    }

    private static async Task Refresh(string sourceRoot, string cacheFile)
    {
        bool succeeded = false;
        try
        {
            string binaryDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string script = Path.Combine(binaryDirectory, "study_desk", "study_pages.py");
            string rootPrefix = sourceRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                Path.DirectorySeparatorChar;
            if (script.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(script)) return;

            var startInfo = new ProcessStartInfo(Python,
                "-I -B -X utf8 " + QuoteArgument(script) +
                " --root " + QuoteArgument(sourceRoot) + " --output " + QuoteArgument(cacheFile))
            {
                WorkingDirectory = binaryDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using (var child = new Process { StartInfo = startInfo })
            {
                if (!child.Start()) return;
                try
                {
                    using (StreamReader stdout = child.StandardOutput)
                    using (StreamReader stderr = child.StandardError)
                    {
                        child.StandardInput.Close();
                        await Task.WhenAll(stdout.BaseStream.CopyToAsync(Stream.Null),
                            stderr.BaseStream.CopyToAsync(Stream.Null)).ConfigureAwait(false);
                    }
                }
                finally
                {
                    child.WaitForExit();
                }
                succeeded = child.ExitCode == 0;
            }
        }
        catch (Win32Exception) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (SecurityException) { }
        catch (InvalidOperationException) { }
        finally
        {
            lock (Refreshes)
            {
                if (succeeded) Refreshes.Remove(cacheFile);
                else Refreshes[cacheFile] = Stopwatch.GetTimestamp() + FailureCooldown;
            }
        }
    }

    private static string QuoteArgument(string value)
    {
        var quoted = new StringBuilder().Append('"');
        int backslashes = 0;
        foreach (char ch in value)
        {
            if (ch == '\\')
            {
                backslashes++;
                continue;
            }

            // Backslashes before a quote must be doubled, including the closing quote below.
            if (ch == '"') backslashes = backslashes * 2 + 1;
            quoted.Append('\\', backslashes).Append(ch);
            backslashes = 0;
        }
        return quoted.Append('\\', backslashes * 2).Append('"').ToString();
    }
}
