using System.Runtime.InteropServices;

namespace ZedCopy.Services;

public static class Win32Interop
{
    private const uint CF_HDROP = 15;

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessIoCounters(IntPtr hProcess, out IO_COUNTERS lpIoCounters);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFileW(IntPtr hDrop, uint iFile, char[]? lpszFile, uint cch);

    public static long? QueryProcessWriteBytes(IntPtr processHandle)
    {
        if (processHandle == IntPtr.Zero)
            return null;

        try
        {
            if (GetProcessIoCounters(processHandle, out var counters))
                return (long)Math.Min(counters.WriteTransferCount, long.MaxValue);
        }
        catch
        {
            // Ignore closed/exited handle races
        }

        return null;
    }

    public static List<string> ReadClipboardFilePaths()
    {
        var paths = new List<string>();
        try
        {
            if (!OpenClipboard(IntPtr.Zero))
                return paths;

            try
            {
                var hDrop = GetClipboardData(CF_HDROP);
                if (hDrop != IntPtr.Zero)
                {
                    var count = DragQueryFileW(hDrop, uint.MaxValue, null, 0);
                    for (uint i = 0; i < count; i++)
                    {
                        var len = DragQueryFileW(hDrop, i, null, 0);
                        if (len > 0)
                        {
                            var buf = new char[len + 1];
                            var written = DragQueryFileW(hDrop, i, buf, len + 1);
                            if (written > 0)
                            {
                                var s = new string(buf, 0, (int)written);
                                if (!string.IsNullOrWhiteSpace(s))
                                    paths.Add(s);
                            }
                        }
                    }
                }
            }
            finally
            {
                CloseClipboard();
            }
        }
        catch
        {
            // Ignore clipboard errors
        }

        return paths;
    }
}
