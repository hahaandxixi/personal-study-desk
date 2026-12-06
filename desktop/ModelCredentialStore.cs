using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

internal sealed class ModelCredentialException : InvalidOperationException
{
    public ModelCredentialException(string message) : base(message) { }
}

internal sealed class ModelCredentialStore
{
    private const uint GenericCredential = 1;
    private const uint PersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;
    private readonly string targetPrefix;

    public ModelCredentialStore(string scopeDirectory)
    {
        string profile = Path.GetFullPath(scopeDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToUpperInvariant();
        using (var hash = SHA256.Create())
        {
            string scope = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(profile))).Replace("-", "");
            targetPrefix = "PersonalStudyDesk/ModelKey/v1/" + scope + "/";
        }
    }

    public bool Contains(string origin)
    {
        IntPtr buffer = Read(origin);
        if (buffer == IntPtr.Zero) return false;
        CredFree(buffer);
        return true;
    }

    public string ReadKey(string origin)
    {
        IntPtr buffer = Read(origin);
        if (buffer == IntPtr.Zero) return null;
        try
        {
            var credential = (Credential)Marshal.PtrToStructure(buffer, typeof(Credential));
            return Marshal.PtrToStringUni(credential.Blob, (int)credential.BlobSize / sizeof(char));
        }
        finally { CredFree(buffer); }
    }

    public void WriteKey(string origin, string key)
    {
        IntPtr blob = Marshal.StringToCoTaskMemUni(key);
        try
        {
            var credential = new Credential
            {
                Type = GenericCredential,
                TargetName = targetPrefix + origin,
                BlobSize = (uint)(key.Length * sizeof(char)),
                Blob = blob,
                Persist = PersistLocalMachine,
                UserName = "PersonalStudyDesk"
            };
            if (!CredWriteW(ref credential, 0))
                throw new ModelCredentialException("API 密钥未能保存到 Windows 凭据管理器。可取消勾选「在此电脑上记住」后重试。");
        }
        finally { Marshal.ZeroFreeCoTaskMemUnicode(blob); }
    }

    public void DeleteKey(string origin)
    {
        if (!CredDeleteW(targetPrefix + origin, GenericCredential, 0) && Marshal.GetLastWin32Error() != ErrorNotFound)
            throw new ModelCredentialException("未能从 Windows 凭据管理器移除此接口的密钥，请重试。");
    }

    private IntPtr Read(string origin)
    {
        IntPtr buffer;
        if (CredReadW(targetPrefix + origin, GenericCredential, 0, out buffer)) return buffer;
        if (Marshal.GetLastWin32Error() == ErrorNotFound) return IntPtr.Zero;
        throw new ModelCredentialException("无法读取 Windows 凭据管理器，请检查 Windows 凭据管理器是否可用。");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint BlobSize;
        public IntPtr Blob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string TargetAlias;
        public string UserName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CredReadW(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CredWriteW(ref Credential credential, uint flags);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CredDeleteW(string target, uint type, uint flags);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern void CredFree(IntPtr buffer);
}
