using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AIBotBridge;

internal readonly record struct SessionLogStamp(ulong FileId, uint Volume, long Length, long LastWrite, long ChangeTime)
{
    internal bool SameFile(SessionLogStamp other) => FileId == other.FileId && Volume == other.Volume;

    internal static SessionLogStamp Read(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandle(handle, out var info) ||
            !GetFileInformationByHandleEx(handle, 0, out var basic, (uint)Marshal.SizeOf<FileBasicInfo>()))
            throw new IOException("Cannot identify session log", new Win32Exception(Marshal.GetLastWin32Error()));
        ulong id = Join(info.IndexHigh, info.IndexLow);
        if (id == 0 || ((FileAttributes)basic.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new IOException("Session log is not an identifiable regular file");
        return new(id, info.Volume, checked((long)Join(info.SizeHigh, info.SizeLow)), basic.LastWrite, basic.Change);
    }

    internal void VerifyCurrent(SafeFileHandle handle, string path)
    {
        if (this != Read(handle)) throw new IOException("Session log changed during read");
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new IOException("Session log path is not a regular file");
        using var current = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (this != Read(current) || this != Read(handle))
            throw new IOException("Session log was replaced during read");
    }

    private static ulong Join(uint high, uint low) => ((ulong)high << 32) | low;

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct FileInformation
    {
        internal uint Attributes;
        internal long Created, LastAccess, LastWrite;
        internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileBasicInfo
    {
        internal long Creation, LastAccess, LastWrite, Change;
        internal uint Attributes;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation info);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int informationClass, out FileBasicInfo info, uint size);
}
