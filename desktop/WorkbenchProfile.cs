using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

internal static class WorkbenchProfile
{
    public const string SettingsFileName = "workbench-settings.json";
    public const string LastNodeFileName = "last-viewed-node.txt";
    private const string ImportMarker = ".legacy-import-complete";
    private const int AppModelErrorNoPackage = 15700;
    private const int ErrorInsufficientBuffer = 122;
    private const uint KnownFolderCreate = 0x8000;
    private const uint KnownFolderDontVerify = 0x4000;
    private const int FileNotFoundError = unchecked((int)0x80070002);
    private const int PathNotFoundError = unchecked((int)0x80070003);
    private const uint LockFileExclusiveLock = 0x00000002;
    private const int FileExistsError = unchecked((int)0x80070050);
    private const int AlreadyExistsError = unchecked((int)0x800700B7);
    private static readonly Guid LocalAppDataLow = new Guid("A520A1A4-1780-4FF6-BD18-167343C5AF16");
    private static readonly string[] LegacyFiles = { SettingsFileName, "workbench-agent.json", LastNodeFileName, "AGENTS.md" };

    public static string OriginalHome(string binaryDirectory)
    {
        uint length = 0;
        int result = GetCurrentPackagePath(ref length, null);
        if (result == AppModelErrorNoPackage) return binaryDirectory;
        if (result != ErrorInsufficientBuffer) throw PackagePathError(result);

        var packagePath = new StringBuilder((int)length);
        result = GetCurrentPackagePath(ref length, packagePath);
        if (result != 0) throw PackagePathError(result);

        string packageRoot = packagePath.ToString().TrimEnd(Path.DirectorySeparatorChar);
        string marker = Path.Combine(packageRoot, "workbench-home.txt");
        string guidance = "请在签名 MSIX 的根目录提供 UTF-8 文件 workbench-home.txt，" +
            "仅写一行现有的本地工程绝对路径（例如 C:\\Projects\\personal-study-desk），然后重新打包并签名。\r\n" + marker;
        try
        {
            string home = new UTF8Encoding(false, true).GetString(File.ReadAllBytes(marker));
            if (home.StartsWith("\uFEFF", StringComparison.Ordinal)) home = home.Substring(1);
            if (home.EndsWith("\r\n", StringComparison.Ordinal)) home = home.Substring(0, home.Length - 2);
            else if (home.EndsWith("\n", StringComparison.Ordinal)) home = home.Substring(0, home.Length - 1);

            if (!Regex.IsMatch(home, @"\A[A-Za-z]:[\\/][^\x00-\x1f:*?""<>|\u0085\u2028\u2029]+\z"))
                throw new InvalidDataException(guidance);
            DriveType driveType = new DriveInfo(home.Substring(0, 2) + "\\").DriveType;
            if (driveType == DriveType.Network || driveType == DriveType.Unknown || driveType == DriveType.NoRootDirectory)
                throw new InvalidDataException(guidance);

            home = Path.GetFullPath(home);
            if (home.Length == Path.GetPathRoot(home).Length)
                throw new InvalidDataException(guidance);
            home = home.TrimEnd(Path.DirectorySeparatorChar);
            if (home.Equals(packageRoot, StringComparison.OrdinalIgnoreCase) ||
                home.StartsWith(packageRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                !Directory.Exists(home))
                throw new InvalidDataException(guidance);
            return home;
        }
        catch (IOException error) { throw new IOException(guidance, error); }
        catch (UnauthorizedAccessException error) { throw new IOException(guidance, error); }
        catch (ArgumentException error) { throw new IOException(guidance, error); }
    }

    private static Win32Exception PackagePathError(int result)
    {
        return new Win32Exception(result, "无法定位当前 MSIX 的安装根目录（Windows 错误 " + result + "）。");
    }

    public static string DefaultDirectory(bool createKnownFolder)
    {
        Guid folderId = LocalAppDataLow;
        IntPtr path;
        int result = SHGetKnownFolderPath(ref folderId, createKnownFolder ? KnownFolderCreate : KnownFolderDontVerify,
            IntPtr.Zero, out path);
        try
        {
            if (!createKnownFolder && (result == FileNotFoundError || result == PathNotFoundError)) return null;
            if (result != 0)
                throw new IOException(String.Format("无法定位当前 Windows 用户的 LocalLow 文件夹（0x{0:X8}）。", result));
            return Path.Combine(Marshal.PtrToStringUni(path), "PersonalStudyDesk");
        }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    public static string SettingsDirectoryForSourceCheck(string legacyDirectory, string profileDirectory)
    {
        if (profileDirectory != null && (StateFileExists(Path.Combine(profileDirectory, SettingsFileName)) ||
            StateFileExists(Path.Combine(profileDirectory, ImportMarker)))) return profileDirectory;
        return legacyDirectory;
    }

    public static void ImportLegacy(string legacyDirectory, string profileDirectory)
    {
        string marker = Path.Combine(profileDirectory, ImportMarker);
        try
        {
            if (StateFileExists(marker)) return;
            Directory.CreateDirectory(profileDirectory);
            string lockPath = Path.Combine(profileDirectory, ".legacy-import.lock");
            // Keep the same file for waiters. Windows releases its byte lock when the handle closes.
            using (var importLock = File.Open(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite))
            {
                // A synchronous handle makes this call wait until it can acquire the lock.
                var overlapped = new NativeOverlapped();
                if (!LockFileEx(importLock.SafeFileHandle, LockFileExclusiveLock, 0, 1, 0, ref overlapped))
                {
                    var error = new Win32Exception(Marshal.GetLastWin32Error());
                    throw new IOException("无法锁定迁移状态文件：" + lockPath + "\r\n" + error.Message, error);
                }

                if (StateFileExists(marker)) return;
                foreach (string name in LegacyFiles)
                    ImportFile(Path.Combine(legacyDirectory, name), Path.Combine(profileDirectory, name));
                using (File.Open(marker, FileMode.CreateNew, FileAccess.Write)) { }
            }
        }
        catch (IOException error) { throw InitializationError(profileDirectory, error); }
        catch (UnauthorizedAccessException error) { throw InitializationError(profileDirectory, error); }
    }

    private static IOException InitializationError(string profileDirectory, Exception error)
    {
        return new IOException("无法初始化个人工作台数据。请检查路径和权限后重新打开。\r\n" +
            profileDirectory + "\r\n" + error.Message, error);
    }

    private static bool StateFileExists(string path)
    {
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        if ((attributes & FileAttributes.Directory) != 0) throw new IOException("此状态路径应为文件：" + path);
        return true;
    }

    private static void ImportFile(string sourcePath, string destinationPath)
    {
        if (StateFileExists(destinationPath)) return;

        FileStream source;
        try { source = File.OpenRead(sourcePath); }
        catch (FileNotFoundException) { return; }
        catch (DirectoryNotFoundException) { return; }
        catch (IOException error) { throw new IOException("无法读取旧数据文件：" + sourcePath + "\r\n" + error.Message, error); }
        catch (UnauthorizedAccessException error) { throw new IOException("无法读取旧数据文件：" + sourcePath, error); }

        using (source)
        {
            string temporary = Path.Combine(Path.GetDirectoryName(destinationPath), Guid.NewGuid().ToString("N") + ".tmp");
            var output = File.Open(temporary, FileMode.CreateNew, FileAccess.Write);
            try
            {
                using (output)
                {
                    source.CopyTo(output);
                    output.Flush(true);
                }
                try
                {
                    // Moving within the destination directory publishes the complete file without replacing an existing one.
                    File.Move(temporary, destinationPath);
                }
                catch (IOException error)
                {
                    if ((error.HResult != FileExistsError && error.HResult != AlreadyExistsError) || !StateFileExists(destinationPath))
                        throw;
                }
            }
            catch (IOException error)
            {
                throw new IOException("无法导入旧数据文件：" + sourcePath + "\r\n" + destinationPath + "\r\n" + error.Message, error);
            }
            finally { File.Delete(temporary); }
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockFileEx(SafeFileHandle file, uint flags, uint reserved,
        uint bytesLow, uint bytesHigh, ref NativeOverlapped overlapped);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetCurrentPackagePath(ref uint pathLength, StringBuilder path);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(ref Guid folderId, uint flags, IntPtr token, out IntPtr path);
}
