using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

internal sealed class AssistantInstructions
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    public string FilePath { get; private set; }

    public AssistantInstructions(string stateDirectory)
    {
        FilePath = Path.GetFullPath(Path.Combine(stateDirectory, "AGENTS.md"));
    }

    public byte[] ReadSnapshot()
    {
        try
        {
            return WithFileLock(() =>
            {
                using (var stream = OpenExisting(FileAccess.Read, FileShare.Read))
                    return stream == null ? null : ReadBytes(stream);
            });
        }
        catch (IOException) { throw new InvalidOperationException("暂时无法读取 AGENTS.md，请检查文件后重试。"); }
        catch (UnauthorizedAccessException) { throw new InvalidOperationException("当前账户无法读取 AGENTS.md。"); }
    }

    public static string Decode(byte[] snapshot)
    {
        if (snapshot == null) return String.Empty;
        int start = snapshot.Length >= 3 && snapshot[0] == 0xef && snapshot[1] == 0xbb && snapshot[2] == 0xbf ? 3 : 0;
        try { return Utf8.GetString(snapshot, start, snapshot.Length - start); }
        catch (DecoderFallbackException) { throw new InvalidOperationException("请用记事本将 AGENTS.md 保存为 UTF-8，再重试。"); }
    }

    public bool TrySave(byte[] original, string text)
    {
        byte[] bytes = Utf8.GetBytes(text);
        return WithFileLock(() =>
        {
            string directory = Path.GetDirectoryName(FilePath);
            if (original == null)
            {
                Directory.CreateDirectory(directory);
                if (File.Exists(FilePath)) return false;
                return Publish(directory, bytes, null);
            }

            // Deny writers on this file object while allowing ReplaceFile to rename it.
            using (var current = OpenExisting(FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                if (current == null || !Matches(current, original)) return false;
                return Publish(directory, bytes, original);
            }
        });
    }

    public bool CreateEmptyIfMissing()
    {
        if (File.Exists(FilePath)) return false;
        return WithFileLock(() =>
        {
            using (var stream = TryCreate()) return stream != null;
        });
    }

    private T WithFileLock<T>(Func<T> operation)
    {
        string name;
        using (var hash = SHA256.Create())
        {
            byte[] path = Encoding.Unicode.GetBytes(FilePath.ToUpperInvariant());
            name = @"Local\Workbench.AssistantInstructions." + Convert.ToBase64String(hash.ComputeHash(path));
        }

        using (var mutex = new Mutex(false, name))
        {
            try
            {
                if (!mutex.WaitOne(3000)) throw new IOException("等待 AGENTS.md 文件锁超时，请重试。");
            }
            catch (AbandonedMutexException) { /* Ownership was transferred. Recheck the file normally. */ }

            try { return operation(); }
            finally { mutex.ReleaseMutex(); }
        }
    }

    private bool Publish(string directory, byte[] bytes, byte[] original)
    {
        string temporaryBase = Path.Combine(directory, ".agents-save-" + Guid.NewGuid().ToString("N"));
        string stagedPath = temporaryBase + ".tmp";
        bool ownsStage = false;
        try
        {
            using (var staged = new FileStream(stagedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsStage = true;
                staged.Write(bytes, 0, bytes.Length);
                staged.Flush(true);
            }

            if (original == null)
            {
                try { File.Move(stagedPath, FilePath); }
                catch (IOException ex)
                {
                    const int fileExists = unchecked((int)0x80070050);
                    const int alreadyExists = unchecked((int)0x800700B7);
                    if (ex.HResult == fileExists || ex.HResult == alreadyExists) return false;
                    throw;
                }
                ownsStage = false;
                return true;
            }

            string backupPath = temporaryBase + ".bak";
            try { File.Replace(stagedPath, FilePath, backupPath); }
            catch (IOException ex)
            {
                const int unableToMoveReplacement2 = unchecked((int)0x80070499);
                if (ex.HResult == unableToMoveReplacement2 || File.Exists(backupPath))
                    throw new AssistantInstructionsRecoveryException("AGENTS.md 替换未能完成。请检查当前文件和恢复副本：" + backupPath, ex);
                if (ex is FileNotFoundException || ex is DirectoryNotFoundException) return false;
                throw;
            }

            ownsStage = false;
            VerifyDisplaced(backupPath, original);
            return true;
        }
        finally
        {
            if (ownsStage) DeleteTemporary(stagedPath);
        }
    }

    private static void VerifyDisplaced(string backupPath, byte[] original)
    {
        // The live path may have been rebound since preflight. Verify what ReplaceFile displaced.
        string verificationError = "AGENTS.md 已替换，但无法核对被替换的版本。恢复副本路径：" + backupPath;
        try
        {
            using (var displaced = File.Open(backupPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                if (Matches(displaced, original))
                {
                    DeleteTemporary(backupPath);
                    return;
                }
            }
        }
        catch (IOException ex) { throw new AssistantInstructionsRecoveryException(verificationError, ex); }
        catch (UnauthorizedAccessException ex) { throw new AssistantInstructionsRecoveryException(verificationError, ex); }

        throw new AssistantInstructionsRecoveryException("AGENTS.md 已替换，但被替换的版本与原始快照不同。该版本保存在：" + backupPath);
    }

    private static void DeleteTemporary(string path)
    {
        // Best effort so cleanup cannot hide a write or publish failure.
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static bool Matches(FileStream stream, byte[] original)
    {
        return stream.Length == original.Length && ReadBytes(stream).SequenceEqual(original);
    }

    private FileStream OpenExisting(FileAccess access, FileShare share)
    {
        try { return File.Open(FilePath, FileMode.Open, access, share); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private FileStream TryCreate()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
        try { return File.Open(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
        catch (IOException)
        {
            if (File.Exists(FilePath)) return null;
            throw;
        }
    }

    private static byte[] ReadBytes(Stream stream)
    {
        using (var buffer = new MemoryStream())
        {
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
    }
}

internal sealed class AssistantInstructionsRecoveryException : IOException
{
    internal AssistantInstructionsRecoveryException(string message, Exception innerException = null)
        : base(message, innerException) { }
}
