using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AIBotBridge;

internal static class WindowsPublisher
{
    internal static bool VerifyPublisher(string path,string publisher) {
        IntPtr file=IntPtr.Zero,filename=IntPtr.Zero;
        try {
            filename=Marshal.StringToCoTaskMemUni(path);file=Marshal.AllocCoTaskMem(Marshal.SizeOf<TrustFile>());
            Marshal.StructureToPtr(new TrustFile{Size=(uint)Marshal.SizeOf<TrustFile>(),Path=filename},file,false);
            var data=new TrustData{Size=(uint)Marshal.SizeOf<TrustData>(),Ui=2,Revocation=0,Choice=1,File=file,ProviderFlags=0x1000};
            var action=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            if(WinVerifyTrust(new IntPtr(-1),ref action,ref data)!=0)return false;
            using var cert=new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
            return cert.GetNameInfo(X509NameType.SimpleName,false)==publisher;
        }catch(Exception ex) when(ex is CryptographicException or IOException){return false;}
        finally{if(file!=IntPtr.Zero)Marshal.FreeCoTaskMem(file);if(filename!=IntPtr.Zero)Marshal.FreeCoTaskMem(filename);}
    }
    [StructLayout(LayoutKind.Sequential)]private struct TrustFile{internal uint Size;internal IntPtr Path,Handle,Subject;}
    [StructLayout(LayoutKind.Sequential)]private struct TrustData{internal uint Size;internal IntPtr Policy,Sip;internal uint Ui,Revocation,Choice;internal IntPtr File;internal uint StateAction;internal IntPtr State,Url;internal uint ProviderFlags,UiContext;internal IntPtr Signature;}
    [DllImport("wintrust.dll",ExactSpelling=true)]private static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref TrustData data);
}
