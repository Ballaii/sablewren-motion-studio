using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Sablewren.Core.Worker;

// CREATE_SUSPENDED closes the Process.Start -> AssignProcessToJobObject race.
internal sealed class JobObject : IDisposable
{
    private readonly SafeFileHandle job;
    private readonly SafeFileHandle process;
    public StreamWriter Input { get; }
    public StreamReader Output { get; }
    public StreamReader Error { get; }
    private JobObject(SafeFileHandle job, SafeFileHandle process, StreamWriter input, StreamReader output, StreamReader error)
        => (this.job, this.process, Input, Output, Error) = (job, process, input, output, error);

    public static JobObject Start(WorkerCommand command)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Worker hosting requires Windows Job Objects.");
        var job = CreateJobObjectW(IntPtr.Zero, null);
        if (job.IsInvalid) throw new Win32Exception();
        var limits = new ExtendedLimits { Basic = new BasicLimits { LimitFlags = 0x2000 } };
        if (!SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf<ExtendedLimits>()))
        { job.Dispose(); throw new Win32Exception(); }
        var attributes = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), Inherit = 1 };
        SafeFileHandle? inputRead = null, inputWrite = null, outputRead = null, outputWrite = null, errorRead = null, errorWrite = null;
        SafeFileHandle? process = null;
        SafeFileHandle? thread = null;
        try
        {
            Check(CreatePipe(out inputRead, out inputWrite, ref attributes, 0));
            Check(CreatePipe(out outputRead, out outputWrite, ref attributes, 0));
            Check(CreatePipe(out errorRead, out errorWrite, ref attributes, 0));
            Check(SetHandleInformation(inputWrite, 1, 0));
            Check(SetHandleInformation(outputRead, 1, 0));
            Check(SetHandleInformation(errorRead, 1, 0));
            var startup = new StartupInfo
            {
                Size = Marshal.SizeOf<StartupInfo>(), Flags = 0x100,
                Input = inputRead.DangerousGetHandle(), Output = outputWrite.DangerousGetHandle(), Error = errorWrite.DangerousGetHandle()
            };
            var executable = ResolveExecutable(command.FileName);
            var line = new StringBuilder(string.Join(" ", new[] { executable }.Concat(command.Arguments).Select(Quote)));
            Check(CreateProcessW(executable, line, IntPtr.Zero, IntPtr.Zero, true, 0x4 | 0x08000000,
                IntPtr.Zero, command.WorkingDirectory, ref startup, out var info));
            process = new(info.Process, true);
            thread = new(info.Thread, true);
            Check(AssignProcessToJobObject(job, process));
            if (ResumeThread(thread) == uint.MaxValue) throw new Win32Exception();
            inputRead.Dispose(); outputWrite.Dispose(); errorWrite.Dispose(); thread.Dispose();
            return new(job, process,
                new StreamWriter(new FileStream(inputWrite, FileAccess.Write), new UTF8Encoding(false)) { AutoFlush = true },
                new StreamReader(new FileStream(outputRead, FileAccess.Read), Encoding.UTF8),
                new StreamReader(new FileStream(errorRead, FileAccess.Read), Encoding.UTF8));
        }
        catch
        {
            if (process is not null && !process.IsInvalid) TerminateProcess(process, 1);
            foreach (var handle in new[] { inputRead, inputWrite, outputRead, outputWrite, errorRead, errorWrite, process, thread }) handle?.Dispose();
            job.Dispose();
            throw;
        }
    }
    private static void Check(bool success) { if (!success) throw new Win32Exception(Marshal.GetLastWin32Error()); }
    private static string ResolveExecutable(string name)
    {
        if (Path.IsPathFullyQualified(name)) return name;
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            foreach (var suffix in new[] { "", ".exe" })
            {
                var path = Path.Combine(directory, name + suffix);
                if (File.Exists(path)) return Path.GetFullPath(path);
            }
        throw new FileNotFoundException("Worker executable not found on PATH.", name);
    }
    // Windows CRT command-line quoting, including trailing slashes before closing quotes.
    private static string Quote(string value)
    {
        var result = new StringBuilder("\"");
        var slashes = 0;
        foreach (var c in value)
        {
            if (c == '\\') { slashes++; continue; }
            result.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }
        return result.Append('\\', slashes * 2).Append('"').ToString();
    }
    public Task<int> WaitAsync() => Task.Run(() =>
    {
        if (WaitForSingleObject(process, uint.MaxValue) != 0) throw new Win32Exception();
        Check(GetExitCodeProcess(process, out var code));
        return unchecked((int)code);
    });
    public void Kill() => Check(TerminateJobObject(job, 1));
    public void Dispose() { job.Dispose(); Input.Dispose(); Output.Dispose(); Error.Dispose(); process.Dispose(); }

    [StructLayout(LayoutKind.Sequential)] private struct SecurityAttributes { public int Length; public IntPtr Descriptor; public int Inherit; }
    [StructLayout(LayoutKind.Sequential)] private struct BasicLimits
    {
        public long ProcessTime, JobTime; public uint LimitFlags; public UIntPtr MinWorking, MaxWorking;
        public uint ActiveProcesses; public UIntPtr Affinity; public uint Priority, Scheduling;
    }
    [StructLayout(LayoutKind.Sequential)] private struct IoCounters { public ulong A, B, C, D, E, F; }
    [StructLayout(LayoutKind.Sequential)] private struct ExtendedLimits
    {
        public BasicLimits Basic; public IoCounters Io; public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct StartupInfo
    {
        public int Size; public string? Reserved, Desktop, Title; public uint X, Y, XSize, YSize, XCount, YCount, Fill, Flags;
        public ushort ShowWindow, ReservedSize; public IntPtr ReservedPointer, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)] private struct ProcessInfo { public IntPtr Process, Thread; public uint ProcessId, ThreadId; }
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(SafeFileHandle job, int type, ref ExtendedLimits limits, uint length);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeFileHandle process);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, ref SecurityAttributes attributes, uint size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool CreateProcessW(string application, StringBuilder command, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr environment, string directory, ref StartupInfo startup, out ProcessInfo info);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint ResumeThread(SafeFileHandle thread);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool TerminateProcess(SafeFileHandle process, uint exitCode);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint WaitForSingleObject(SafeFileHandle handle, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(SafeFileHandle process, out uint exitCode);
}
