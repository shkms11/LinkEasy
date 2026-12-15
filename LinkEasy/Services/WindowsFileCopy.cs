using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LinkEasy.Services;

internal static class WindowsFileCopy
{
    private const uint CopyFileFailIfExists = 0x00000001;
    private const uint ProgressCancel = 1;
    private const int ErrorRequestAborted = 1235;

    public static Task CopyAsync(
        string source,
        string destination,
        CancellationToken cancellationToken,
        Action<long> reportBytesCopied) =>
        Task.Run(() =>
        {
            var callback = new CopyProgressRoutine((_, totalTransferred, _, _, _, _, _, _, _) =>
            {
                if (cancellationToken.IsCancellationRequested)
                    return ProgressCancel;

                reportBytesCopied(totalTransferred);
                return 0;
            });
            var cancel = false;
            if (CopyFileEx(source, destination, callback, IntPtr.Zero, ref cancel, CopyFileFailIfExists))
                return;

            var error = Marshal.GetLastWin32Error();
            if (cancellationToken.IsCancellationRequested || error == ErrorRequestAborted)
                throw new OperationCanceledException(cancellationToken);
            throw new Win32Exception(error, $"Windows could not copy the file: {source}");
        }, CancellationToken.None);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint CopyProgressRoutine(
        long totalFileSize,
        long totalBytesTransferred,
        long streamSize,
        long streamBytesTransferred,
        uint streamNumber,
        uint callbackReason,
        IntPtr sourceFile,
        IntPtr destinationFile,
        IntPtr data);

    [DllImport("kernel32.dll", EntryPoint = "CopyFileExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CopyFileEx(
        string existingFileName,
        string newFileName,
        CopyProgressRoutine progressRoutine,
        IntPtr data,
        [MarshalAs(UnmanagedType.Bool)] ref bool cancel,
        uint copyFlags);
}
