using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LinkEasy.Services;

internal static class WindowsFileStreams
{
    private const int FindStreamInfoStandard = 0;
    private const int ErrorInvalidFunction = 1;
    private const int ErrorHandleEof = 38;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    public static IReadOnlyList<AlternateStream> GetAlternateStreams(string path)
    {
        var streams = new List<AlternateStream>();
        var handle = FindFirstStream(path, FindStreamInfoStandard, out var data, 0);
        if (handle == InvalidHandleValue)
        {
            var error = Marshal.GetLastWin32Error();
            if (error == ErrorInvalidFunction || error == ErrorHandleEof)
                return streams;
            throw new Win32Exception(error, $"Windows could not inspect file streams: {path}");
        }

        try
        {
            AddIfAlternate(streams, data);
            while (FindNextStream(handle, out data))
                AddIfAlternate(streams, data);

            var lastError = Marshal.GetLastWin32Error();
            if (lastError != ErrorHandleEof)
                throw new Win32Exception(lastError, $"Windows could not inspect file streams: {path}");
        }
        finally
        {
            FindClose(handle);
        }

        return streams;
    }

    private static void AddIfAlternate(List<AlternateStream> streams, FindStreamData data)
    {
        if (!string.IsNullOrWhiteSpace(data.StreamName) &&
            !string.Equals(data.StreamName, "::$DATA", StringComparison.OrdinalIgnoreCase))
            streams.Add(new AlternateStream(data.StreamName, data.StreamSize));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FindStreamData
    {
        public long StreamSize;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 296)]
        public string? StreamName;
    }

    internal sealed record AlternateStream(string Name, long Length);

    [DllImport("kernel32.dll", EntryPoint = "FindFirstStreamW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstStream(string fileName, int infoLevel, out FindStreamData data, uint flags);

    [DllImport("kernel32.dll", EntryPoint = "FindNextStreamW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindNextStream(IntPtr findFile, out FindStreamData data);

    [DllImport("kernel32.dll", EntryPoint = "FindClose", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(IntPtr findFile);
}
