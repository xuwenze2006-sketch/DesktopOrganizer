namespace DesktopOrganizer;

internal interface IStudyAssistantCredential
{
    string? Read();
    void Write(string key);
    void Delete();
}

internal sealed class MemoryStudyAssistantCredential : IStudyAssistantCredential
{
    private string? _key;
    public string? Read() => _key;
    public void Write(string key) => _key = key;
    public void Delete() => _key = null;
}

internal sealed class WindowsStudyAssistantCredential : IStudyAssistantCredential
{
    private const string Target = "DesktopOrganizer/DeepSeek";
    private const uint Generic = 1;
    private const uint LocalMachine = 2; // Persist across logons for this Windows user on this machine.
    private const int NotFound = 1168;

    public string? Read()
    {
        if (!CredReadW(Target, Generic, 0, out nint handle))
        {
            if (Marshal.GetLastPInvokeError() == NotFound) return null;
            throw new InvalidOperationException("无法读取 Windows 凭据管理器中的 DeepSeek 密钥。");
        }
        try
        {
            var credential = Marshal.PtrToStructure<Credential>(handle);
            if (credential.Blob == 0 || credential.BlobSize == 0 || credential.BlobSize > 1024 || credential.BlobSize % 2 != 0)
                throw new InvalidOperationException("保存的 DeepSeek 密钥无效，请在设置中重新填写。");
            return Marshal.PtrToStringUni(credential.Blob, (int)credential.BlobSize / 2);
        }
        finally { CredFree(handle); }
    }

    public void Write(string key)
    {
        nint secret = Marshal.StringToHGlobalUni(key);
        try
        {
            var credential = new Credential
            {
                Type = Generic, TargetName = Target, UserName = "DeepSeek",
                Blob = secret, BlobSize = (uint)key.Length * sizeof(char), Persist = LocalMachine
            };
            if (!CredWriteW(ref credential, 0))
                throw new InvalidOperationException("Windows 凭据管理器无法保存 DeepSeek 密钥。");
        }
        finally { Marshal.ZeroFreeGlobalAllocUnicode(secret); }
    }

    public void Delete()
    {
        if (!CredDeleteW(Target, Generic, 0) && Marshal.GetLastPInvokeError() != NotFound)
            throw new InvalidOperationException("Windows 凭据管理器无法移除 DeepSeek 密钥。");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags, Type;
        [MarshalAs(UnmanagedType.LPWStr)] public string? TargetName;
        public nint Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint BlobSize;
        public nint Blob;
        public uint Persist, AttributeCount;
        public nint Attributes, TargetAlias;
        [MarshalAs(UnmanagedType.LPWStr)] public string? UserName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredReadW(string target, uint type, uint flags, out nint credential);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWriteW(ref Credential credential, uint flags);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDeleteW(string target, uint type, uint flags);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern void CredFree(nint buffer);
}
