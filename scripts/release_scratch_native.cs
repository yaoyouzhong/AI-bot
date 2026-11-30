using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

public static class AIBotReleaseScratchNative
{
    private const int FileIdInfo = 18;
    private const int FileDispositionInfo = 4;
    private const uint ReadAttributes = 0x80;
    private const uint DeleteAccess = 0x10000;
    private const uint ShareReadWrite = 3;
    private const uint OpenExisting = 3;
    private const uint OpenDirectoryWithoutFollowingLink = 0x02200000;
    private const uint JobAssignProcess = 1;
    private const uint JobQuery = 4;
    private const int JobBasicAccountingInformation = 1;
    private const int FileNotFound = 2;
    private const int AlreadyExists = 183;

    [StructLayout(LayoutKind.Sequential)]
    private struct DirectoryId
    {
        internal ulong Volume;
        internal ulong Low;
        internal ulong High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobAccounting
    {
        internal long TotalUserTime;
        internal long TotalKernelTime;
        internal long ThisPeriodTotalUserTime;
        internal long ThisPeriodTotalKernelTime;
        internal uint TotalPageFaultCount;
        internal uint TotalProcesses;
        internal uint ActiveProcesses;
        internal uint TotalTerminatedProcesses;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share,
        IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass,
        out DirectoryId info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int infoClass,
        ref byte info, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObject(IntPtr security, string name);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle OpenJobObject(uint access, bool inherit, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryInformationJobObject(SafeFileHandle job, int infoClass,
        out JobAccounting info, uint size, IntPtr returnLength);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    public static SafeFileHandle OpenDirectory(string path, bool delete)
    {
        // Refuse delete sharing so the checked directory cannot be renamed
        // or replaced between the identity comparison and removing its contents.
        var directory = CreateFile(path, ReadAttributes | (delete ? DeleteAccess : 0),
            ShareReadWrite, IntPtr.Zero, OpenExisting, OpenDirectoryWithoutFollowingLink, IntPtr.Zero);
        if (directory.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return directory;
    }

    public static string Identity(SafeFileHandle directory)
    {
        DirectoryId id;
        if (!GetFileInformationByHandleEx(directory, FileIdInfo, out id, (uint)Marshal.SizeOf(typeof(DirectoryId))))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return string.Format("{0:x16}:{1:x16}{2:x16}", id.Volume, id.Low, id.High);
    }

    public static void DeleteEmptyDirectory(SafeFileHandle directory)
    {
        byte remove = 1;
        if (!SetFileInformationByHandle(directory, FileDispositionInfo, ref remove, 1))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public static SafeFileHandle CreateWorkerGroup(string name)
    {
        var job = CreateJobObject(IntPtr.Zero, name);
        int error = Marshal.GetLastWin32Error();
        if (job.IsInvalid || error == AlreadyExists)
        {
            job.Dispose();
            throw new Win32Exception(error);
        }
        return job;
    }

    public static void EnterWorkerGroup(string name)
    {
        using (var job = OpenJobObject(JobAssignProcess, false, name))
        {
            if (job.IsInvalid || !AssignProcessToJobObject(job, GetCurrentProcess()))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    public static SafeFileHandle HoldWorkerGroup(string name)
    {
        var job = OpenJobObject(JobQuery, false, name);
        if (job.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return job;
    }

    public static uint ActiveWorkers(SafeFileHandle job)
    {
        JobAccounting info;
        if (!QueryInformationJobObject(job, JobBasicAccountingInformation,
            out info, (uint)Marshal.SizeOf(typeof(JobAccounting)), IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return info.ActiveProcesses;
    }

    public static bool WorkerGroupExists(string name)
    {
        using (var job = OpenJobObject(JobQuery, false, name))
        {
            if (!job.IsInvalid)
                return true;
            int error = Marshal.GetLastWin32Error();
            if (error != FileNotFound)
                throw new Win32Exception(error);
            return false;
        }
    }
}
