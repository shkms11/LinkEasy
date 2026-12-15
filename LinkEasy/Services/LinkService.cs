using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using LinkEasy.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;

namespace LinkEasy.Services;

public sealed class LinkService(
    PathValidationService validation,
    ILogger<LinkService> logger) : ILinkService
{
    private const uint FsctlSetReparsePoint = 0x000900A4;
    private const uint FsctlGetReparsePoint = 0x000900A8;
    private const uint OpenExisting = 3;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint GenericWrite = 0x40000000;
    private const uint ShareReadWriteDelete = 0x00000007;
    private const uint IoReparseTagMountPoint = 0xA0000003;
    private const uint IoReparseTagSymlink = 0xA000000C;

    public void CreateFolderLink(string target, string linkPath, LinkType type)
    {
        var targetPath = validation.Normalize(target);
        var link = validation.Normalize(linkPath);
        validation.ValidateLinkPaths(targetPath, link, targetIsDirectory: true);

        if (type == LinkType.FolderJunction)
        {
            CreateJunction(targetPath, link);
            VerifyCreatedLink(link, targetPath, LinkType.FolderJunction);
            return;
        }

        if (type != LinkType.FolderSymbolicLink)
            throw new ArgumentOutOfRangeException(nameof(type), "Choose a folder link type.");

        CreateSymbolicLink(link, targetPath, directory: true);
        VerifyCreatedLink(link, targetPath, LinkType.FolderSymbolicLink);
    }

    public void CreateFileLink(string target, string linkPath)
    {
        var targetPath = validation.Normalize(target);
        var link = validation.Normalize(linkPath);
        validation.ValidateLinkPaths(targetPath, link, targetIsDirectory: false);
        CreateSymbolicLink(link, targetPath, directory: false);
        VerifyCreatedLink(link, targetPath, LinkType.FileSymbolicLink);
    }

    public LinkInfo? Inspect(string path)
    {
        var fullPath = Path.GetFullPath(path);
        try
        {
            _ = File.GetAttributes(fullPath);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }

        FileSystemInfo info = Directory.Exists(fullPath) || IsDirectoryEntry(fullPath)
            ? new DirectoryInfo(fullPath)
            : new FileInfo(fullPath);

        string? linkTarget;
        try
        {
            linkTarget = info.LinkTarget;
        }
        catch (IOException ex)
        {
            logger.LogDebug(ex, "Unable to inspect link metadata for {Path}", fullPath);
            return null;
        }

        if (linkTarget is null)
            return null;

        var targetPath = Path.IsPathFullyQualified(linkTarget)
            ? Path.GetFullPath(linkTarget)
            : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(fullPath)!, linkTarget));
        var reparseTag = GetReparseTag(fullPath);
        var isDirectory = IsDirectoryEntry(fullPath);
        var type = reparseTag switch
        {
            IoReparseTagMountPoint => LinkType.FolderJunction,
            IoReparseTagSymlink when isDirectory => LinkType.FolderSymbolicLink,
            IoReparseTagSymlink => LinkType.FileSymbolicLink,
            _ => LinkType.FileSymbolicLink
        };
        var isKnownLink = reparseTag is IoReparseTagMountPoint or IoReparseTagSymlink;
        var targetExists = Directory.Exists(targetPath) || File.Exists(targetPath);

        return new LinkInfo(
            Path.GetFileName(Path.TrimEndingDirectorySeparator(fullPath)),
            fullPath,
            targetPath,
            type,
            !isKnownLink ? LinkStatus.Invalid : targetExists ? LinkStatus.Working : LinkStatus.Broken);
    }

    public void RemoveLink(string path)
    {
        var link = Path.GetFullPath(path);
        if (!PathValidationService.IsReparsePoint(link))
            throw new IOException("This path is not a link. It was left untouched.");

        var info = Inspect(link);
        if (info is null || info.Status == LinkStatus.Invalid)
            throw new IOException("Windows could not verify this link. It was left untouched.");

        if (!PathValidationService.IsReparsePoint(link))
            throw new IOException("This path is no longer a link. It was left untouched.");

        if (info.Type == LinkType.FileSymbolicLink)
            File.Delete(link);
        else
            Directory.Delete(link);
    }

    public IReadOnlyList<LinkInfo> FindLinks(string root)
    {
        var fullRoot = validation.Normalize(root);
        if (PathValidationService.IsReparsePoint(fullRoot))
        {
            var rootLink = Inspect(fullRoot);
            return rootLink is null ? [] : [rootLink];
        }
        if (!Directory.Exists(fullRoot))
            throw new DirectoryNotFoundException("Choose a folder that exists.");

        var found = new List<LinkInfo>();
        var pending = new Stack<string>();
        pending.Push(fullRoot);
        while (pending.TryPop(out var folder))
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
            {
                if (PathValidationService.IsReparsePoint(entry))
                {
                    var link = Inspect(entry);
                    if (link is not null)
                        found.Add(link);
                }
                else if (Directory.Exists(entry))
                {
                    pending.Push(entry);
                }
            }
        }
        return found;
    }

    private static void CreateJunction(string target, string link)
    {
        if (!Path.IsPathFullyQualified(target) || target.StartsWith(@"\\", StringComparison.Ordinal))
            throw new IOException("Folder connections work with local drive folders, not network locations.");

        if (!CreateDirectoryNative(link, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "The link location is no longer available.");
        try
        {
            var substitute = @"\??\" + target;
            var printName = target;
            var substituteBytes = Encoding.Unicode.GetBytes(substitute);
            var printBytes = Encoding.Unicode.GetBytes(printName);
            var pathBytes = substituteBytes.Length + 2 + printBytes.Length + 2;
            var dataLength = 8 + pathBytes;
            var buffer = new byte[8 + dataLength];
            BitConverter.GetBytes(IoReparseTagMountPoint).CopyTo(buffer, 0);
            BitConverter.GetBytes((ushort)dataLength).CopyTo(buffer, 4);
            BitConverter.GetBytes((ushort)0).CopyTo(buffer, 6);
            BitConverter.GetBytes((ushort)0).CopyTo(buffer, 8);
            BitConverter.GetBytes((ushort)substituteBytes.Length).CopyTo(buffer, 10);
            BitConverter.GetBytes((ushort)(substituteBytes.Length + 2)).CopyTo(buffer, 12);
            BitConverter.GetBytes((ushort)printBytes.Length).CopyTo(buffer, 14);
            substituteBytes.CopyTo(buffer, 16);
            printBytes.CopyTo(buffer, 18 + substituteBytes.Length);

            using var handle = OpenReparsePoint(link, GenericWrite);
            if (!DeviceIoControl(handle, FsctlSetReparsePoint, buffer, buffer.Length, null, 0, out _, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        catch
        {
            Directory.Delete(link);
            throw;
        }
    }

    private static void CreateSymbolicLink(string link, string target, bool directory)
    {
        const uint allowUnprivilegedCreate = 0x2;
        var flags = (directory ? 0x1u : 0u) | allowUnprivilegedCreate;
        if (CreateSymbolicLinkNative(link, target, flags))
            return;

        var error = Marshal.GetLastWin32Error();
        if (error == 87 && CreateSymbolicLinkNative(link, target, directory ? 0x1u : 0u))
            return;
        throw new Win32Exception(error, "Windows could not create the link. You may need to enable Developer Mode or use an account with permission.");
    }

    private void VerifyCreatedLink(string link, string target, LinkType expectedType)
    {
        var info = Inspect(link);
        if (info is not null &&
            info.Status == LinkStatus.Working &&
            info.Type == expectedType &&
            PathValidationService.PathsEqual(info.TargetPath, target))
            return;

        var error = new IOException($"Windows could not verify the new connection at {link}. The original data was not removed.");
        if (info is not null &&
            info.Type == expectedType &&
            PathValidationService.PathsEqual(info.TargetPath, target))
        {
            try
            {
                RemoveLink(link);
            }
            catch (Exception cleanupError)
            {
                throw new IOException(
                    $"The new connection at {link} could not be verified or safely removed.",
                    new AggregateException(error, cleanupError));
            }
        }

        throw error;
    }

    private static uint GetReparseTag(string path)
    {
        using var handle = OpenReparsePoint(path, 0);
        var buffer = new byte[16 * 1024];
        return DeviceIoControl(handle, FsctlGetReparsePoint, null, 0, buffer, buffer.Length, out _, IntPtr.Zero)
            ? BitConverter.ToUInt32(buffer, 0)
            : 0;
    }

    private static SafeFileHandle OpenReparsePoint(string path, uint access) =>
        CreateFile(path, access, ShareReadWriteDelete, IntPtr.Zero, OpenExisting,
            FileFlagOpenReparsePoint | FileFlagBackupSemantics, IntPtr.Zero);

    private static bool IsDirectoryEntry(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.Directory) != 0;
        }
        catch (IOException)
        {
            return Directory.Exists(path);
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateSymbolicLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateSymbolicLinkNative(string link, string target, uint flags);

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string name, uint access, uint share, IntPtr securityAttributes,
        uint creationDisposition, uint flags, IntPtr templateFile);

    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectoryNative(string path, IntPtr securityAttributes);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device, uint controlCode, byte[]? input, int inputSize,
        byte[]? output, int outputSize, out int bytesReturned, IntPtr overlapped);
}
