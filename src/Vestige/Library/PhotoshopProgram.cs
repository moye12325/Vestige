using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Vestige.Library;

internal static class PhotoshopProgram
{
    internal static bool Matches(string publisher, string? original, string? product)
    {
        string? name = product?.Replace("®", "").Trim();
        return publisher is "Adobe Inc." or "Adobe Systems Incorporated" &&
            string.Equals(original, "Photoshop.exe", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(name, "Adobe Photoshop", StringComparison.OrdinalIgnoreCase) ||
             name?.StartsWith("Adobe Photoshop ", StringComparison.OrdinalIgnoreCase) == true);
    }

    // Read the leaf certificate from the exact chain accepted by WinVerifyTrust.
    public static bool IsTrusted(string path)
    {
        var policy = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // GENERIC_VERIFY_V2
        var file = new TrustFile { Size = Marshal.SizeOf<TrustFile>(), Path = Marshal.StringToCoTaskMemUni(path) };
        var data = new TrustData
        {
            Size = Marshal.SizeOf<TrustData>(), UI = 2, Subject = 1, StateAction = 1,
            Flags = 0x1000 // WTD_CACHE_ONLY_URL_RETRIEVAL
        };
        try
        {
            data.File = Marshal.AllocCoTaskMem(file.Size);
            Marshal.StructureToPtr(file, data.File, false);
            if (WinVerifyTrust(-1, ref policy, ref data) != 0 || data.State == 0) return false;
            var provider = WTHelperProvDataFromStateData(data.State);
            if (provider == 0) return false;
            var signer = WTHelperGetProvSignerFromChain(provider, 0, false, 0);
            if (signer == 0) return false;
            var cert = WTHelperGetProvCertFromChain(signer, 0);
            if (cert == 0) return false;
            var context = Marshal.PtrToStructure<ProviderCertHeader>(cert).Context;
            if (context == 0) return false;
            using var certificate = new X509Certificate2(context);
            var version = FileVersionInfo.GetVersionInfo(path);
            return Matches(certificate.GetNameInfo(X509NameType.SimpleName, false), version.OriginalFilename, version.ProductName);
        }
        finally
        {
            if (data.State != 0)
            {
                data.StateAction = 2; // WTD_STATEACTION_CLOSE
                WinVerifyTrust(-1, ref policy, ref data);
            }
            Marshal.FreeCoTaskMem(data.File);
            Marshal.FreeCoTaskMem(file.Path);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustFile
    {
        public int Size;
        public nint Path, Handle, KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public int Size;
        public nint PolicyData, SipData;
        public int UI, Revocation, Subject;
        public nint File;
        public int StateAction;
        public nint State, Url;
        public int Flags, UIContext;
        public nint SignatureSettings;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProviderCertHeader
    {
        public int Size;
        public nint Context;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(nint window, ref Guid action, ref TrustData data);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperProvDataFromStateData(nint state);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvSignerFromChain(nint provider, int index, bool counterSigner, int counterIndex);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvCertFromChain(nint signer, int index);
}
