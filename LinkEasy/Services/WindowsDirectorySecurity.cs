using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LinkEasy.Services;

internal static class WindowsDirectorySecurity
{
    private const uint DaclSecurityInformation = 0x00000004;
    private const int ErrorInsufficientBuffer = 122;

    public static void CopyAccessRules(string source, string destination)
    {
        _ = GetFileSecurity(source, DaclSecurityInformation, null, 0, out var requiredSize);
        var sizingError = Marshal.GetLastWin32Error();
        if (requiredSize == 0 || sizingError != ErrorInsufficientBuffer)
            throw new Win32Exception(sizingError, $"Windows could not read folder permissions: {source}");

        var securityDescriptor = new byte[requiredSize];
        if (!GetFileSecurity(source, DaclSecurityInformation, securityDescriptor, (uint)securityDescriptor.Length, out _))
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"Windows could not read folder permissions: {source}");
        if (!SetFileSecurity(destination, DaclSecurityInformation, securityDescriptor))
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"Windows could not preserve folder permissions: {destination}");
    }

    [DllImport("advapi32.dll", EntryPoint = "GetFileSecurityW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileSecurity(
        string fileName,
        uint requestedInformation,
        [Out] byte[]? securityDescriptor,
        uint length,
        out uint lengthNeeded);

    [DllImport("advapi32.dll", EntryPoint = "SetFileSecurityW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileSecurity(
        string fileName,
        uint securityInformation,
        byte[] securityDescriptor);
}
