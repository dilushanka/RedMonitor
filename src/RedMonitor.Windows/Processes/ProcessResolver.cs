using System.Buffers;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using RedMonitor.Core.Models;

namespace RedMonitor.Windows.Processes;

/// <summary>
/// Resolves Windows process IDs to <see cref="ApplicationIdentity"/> metadata while
/// handling PID reuse, terminated processes, and protected system processes.
/// </summary>
public sealed class ProcessResolver
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    private readonly ConcurrentDictionary<int, ApplicationIdentity> _cache = new();

    /// <summary>
    /// Resolves metadata for <paramref name="processId"/>, validating against PID reuse when the process is still running.
    /// </summary>
    public ApplicationIdentity Resolve(int processId)
    {
        if (processId <= 0)
        {
            return new ApplicationIdentity(0, "System Idle Process", null, "Microsoft Corporation", null);
        }

        if (processId == 4)
        {
            return new ApplicationIdentity(4, "System", null, "Microsoft Corporation", null);
        }

        try
        {
            using Process process = Process.GetProcessById(processId);
            DateTimeOffset? startTime = TryGetStartTimeUtc(process);

            if (_cache.TryGetValue(processId, out ApplicationIdentity? cached) &&
                cached.ProcessStartTimeUtc == startTime &&
                startTime is not null)
            {
                return cached;
            }

            string processName = process.ProcessName;
            string? exePath = TryGetExecutablePath(processId);
            string? publisher = TryGetPublisher(exePath);

            ApplicationIdentity identity = new(processId, processName, exePath, publisher, startTime);
            _cache[processId] = identity;
            return identity;
        }
        catch (ArgumentException)
        {
            // Process has already exited; return cached identity if we saw it earlier, otherwise mark terminated.
            if (_cache.TryGetValue(processId, out ApplicationIdentity? cached))
            {
                return cached;
            }

            return new ApplicationIdentity(processId, $"Exited ({processId})", null, null, null);
        }
        catch (InvalidOperationException)
        {
            return _cache.TryGetValue(processId, out ApplicationIdentity? cached)
                ? cached
                : new ApplicationIdentity(processId, $"Exited ({processId})", null, null, null);
        }
        catch (Win32Exception)
        {
            return new ApplicationIdentity(processId, $"Protected ({processId})", null, null, null);
        }
    }

    private static DateTimeOffset? TryGetStartTimeUtc(Process process)
    {
        try
        {
            return new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    private static string? TryGetExecutablePath(int processId)
    {
        IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, inheritHandle: false, processId);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        char[] buffer = ArrayPool<char>.Shared.Rent(1024);
        try
        {
            int size = buffer.Length;
            return QueryFullProcessImageNameW(handle, 0, buffer, ref size)
                ? new string(buffer, 0, size)
                : null;
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
            CloseHandle(handle);
        }
    }

    private static string? TryGetPublisher(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
        {
            return null;
        }

        try
        {
            FileVersionInfo info = FileVersionInfo.GetVersionInfo(executablePath);
            return string.IsNullOrWhiteSpace(info.CompanyName) ? null : info.CompanyName.Trim();
        }
        catch (Exception ex) when (ex is FileNotFoundException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, [Out] char[] exeName, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
