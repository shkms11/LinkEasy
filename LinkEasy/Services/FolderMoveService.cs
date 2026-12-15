using System.Security.Cryptography;
using LinkEasy.Models;
using Microsoft.Extensions.Logging;

namespace LinkEasy.Services;

public sealed class FolderMoveService(
    PathValidationService validation,
    ILinkService links,
    ILogger<FolderMoveService> logger)
{
    public async Task<OperationResult> MoveAsync(
        string source,
        string destinationParent,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        string? stagingPath = null;
        string? backupPath = null;
        var verifiedCopyCommitted = false;
        var sourcePath = string.Empty;
        var destinationPath = string.Empty;

        try
        {
            sourcePath = validation.Normalize(source);
            var parentPath = validation.Normalize(destinationParent);
            validation.ValidateMovePaths(sourcePath, parentPath);
            destinationPath = Path.Combine(parentPath, Path.GetFileName(sourcePath));

            if (!IsLocalDrivePath(sourcePath) || !IsLocalDrivePath(destinationPath))
                return OperationResult.Failure("Moving folders requires local drive locations. Network locations are not supported for this operation.");

            var size = await GetTreeSizeAsync(sourcePath, cancellationToken);
            var drive = new DriveInfo(Path.GetPathRoot(destinationPath)!);
            if (drive.AvailableFreeSpace < size)
                return OperationResult.Failure("There is not enough free space at the destination.",
                    $"Required: {size:N0} bytes. Available: {drive.AvailableFreeSpace:N0} bytes.");

            stagingPath = Path.Combine(parentPath, $".LinkEasy-staging-{Guid.NewGuid():N}");
            Directory.CreateDirectory(stagingPath);
            progress?.Report(new OperationProgress("Copying your folder...", 5));
            await CopyTreeAsync(sourcePath, stagingPath, size, progress, cancellationToken);

            progress?.Report(new OperationProgress("Checking the copied files...", 80));
            await VerifyTreesAsync(sourcePath, stagingPath, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            Directory.Move(stagingPath, destinationPath);
            stagingPath = null;
            verifiedCopyCommitted = true;

            backupPath = Path.Combine(Path.GetDirectoryName(sourcePath)!, $".LinkEasy-backup-{Guid.NewGuid():N}");
            progress?.Report(new OperationProgress("Checking your original folder...", 85));
            Directory.Move(sourcePath, backupPath);

            try
            {
                await VerifyTreesAsync(backupPath, destinationPath, CancellationToken.None);
                progress?.Report(new OperationProgress("Connecting the original location...", 92));
                links.CreateFolderLink(destinationPath, sourcePath, LinkType.FolderJunction);
                var createdLink = links.Inspect(sourcePath);
                if (createdLink is null || createdLink.Type != LinkType.FolderJunction ||
                    createdLink.Status != LinkStatus.Working ||
                    !PathValidationService.PathsEqual(createdLink.TargetPath, destinationPath))
                    throw new IOException("Windows did not verify the new folder connection.");
            }
            catch (Exception linkException)
            {
                try
                {
                    RestoreOriginal(sourcePath, backupPath, destinationPath);
                }
                catch (Exception rollbackException)
                {
                    logger.LogError(linkException, "Could not create the folder connection at {OriginalPath}", sourcePath);
                    logger.LogError(rollbackException, "Could not restore the original folder from {Backup}", backupPath);
                    return OperationResult.Failure(
                        "Windows could not create the connection. Your original data is safe in the recovery folder shown below.",
                        $"Recovery folder: {backupPath}{Environment.NewLine}New verified copy: {destinationPath}{Environment.NewLine}{rollbackException.Message}");
                }
                backupPath = null;
                throw;
            }

            try
            {
                await DeleteTreeSafelyAsync(backupPath, cancellationToken: CancellationToken.None);
                backupPath = null;
                progress?.Report(new OperationProgress("Done", 100));
                return OperationResult.Success("Your folder is now connected to the new location.");
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "The folder moved successfully, but its old copy could not be removed from {Backup}", backupPath);
                progress?.Report(new OperationProgress("Done with a note", 100));
                return OperationResult.Success(
                    "Your folder is connected to the new location, but Windows could not remove the old copy.",
                    $"The old copy is safe here: {backupPath}{Environment.NewLine}{ex.Message}");
            }
        }
        catch (OperationCanceledException)
        {
            var cleanupDetails = await TryCleanStagingAsync(stagingPath);
            stagingPath = null;
            return OperationResult.Failure(
                "The operation was cancelled. Your original folder was not removed.",
                cleanupDetails);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not move folder from {Source} to {Destination}", sourcePath, destinationPath);
            var details = verifiedCopyCommitted
                ? $"{ex.Message}{Environment.NewLine}The verified copy remains at: {destinationPath}"
                : ex.Message;
            var cleanupDetails = await TryCleanStagingAsync(stagingPath);
            stagingPath = null;
            if (cleanupDetails is not null)
                details = $"{details}{Environment.NewLine}{cleanupDetails}";
            return OperationResult.Failure(ToFriendlyMessage(ex), details);
        }
        finally
        {
            if (stagingPath is not null && Directory.Exists(stagingPath))
            {
                try
                {
                    await DeleteTreeSafelyAsync(stagingPath, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Could not remove temporary copy at {StagingPath}", stagingPath);
                }
            }
        }
    }

    private async Task<string?> TryCleanStagingAsync(string? stagingPath)
    {
        if (stagingPath is null || !Directory.Exists(stagingPath))
            return null;

        try
        {
            await DeleteTreeSafelyAsync(stagingPath, CancellationToken.None);
            return null;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not remove temporary copy at {StagingPath}", stagingPath);
            return $"Temporary files may remain here: {stagingPath}{Environment.NewLine}{ex.Message}";
        }
    }

    private static async Task<long> GetTreeSizeAsync(string directory, CancellationToken cancellationToken)
    {
        long total = 0;
        foreach (var path in Directory.EnumerateFileSystemEntries(directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (PathValidationService.IsReparsePoint(path))
                throw new IOException($"The source contains a link or special file, which LinkEasy will not copy: {path}");
            if (Directory.Exists(path))
                total = checked(total + await GetTreeSizeAsync(path, cancellationToken));
            else
            {
                total = checked(total + new FileInfo(path).Length);
                foreach (var stream in WindowsFileStreams.GetAlternateStreams(path))
                    total = checked(total + stream.Length);
            }
        }
        return total;
    }

    private static async Task CopyTreeAsync(
        string source,
        string destination,
        long totalBytes,
        IProgress<OperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        var state = new CopyProgressState(totalBytes, progress);
        await CopyDirectoryAsync(source, destination, state, cancellationToken);
        if (totalBytes == 0)
            progress?.Report(new OperationProgress("Copying your folder...", 75));
    }

    private static async Task CopyDirectoryAsync(
        string source,
        string destination,
        CopyProgressState state,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(destination);
        WindowsDirectorySecurity.CopyAccessRules(source, destination);
        var metadata = CaptureMetadata(source);
        foreach (var entry in Directory.EnumerateFileSystemEntries(source))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (PathValidationService.IsReparsePoint(entry))
                throw new IOException($"The source contains a link or special file, which LinkEasy will not copy: {entry}");

            var child = Path.Combine(destination, Path.GetFileName(entry));
            if (Directory.Exists(entry))
            {
                await CopyDirectoryAsync(entry, child, state, cancellationToken);
            }
            else
            {
                await CopyFileAsync(entry, child, state, cancellationToken);
            }
        }
        ApplyMetadata(destination, metadata);
    }

    private static async Task CopyFileAsync(
        string source,
        string destination,
        CopyProgressState state,
        CancellationToken cancellationToken)
    {
        var fileSize = new FileInfo(source).Length +
                       WindowsFileStreams.GetAlternateStreams(source).Sum(stream => stream.Length);
        var completedBytes = state.CompletedBytes;
        await WindowsFileCopy.CopyAsync(
            source,
            destination,
            cancellationToken,
            transferred => state.ReportBytesCopied(completedBytes + transferred));
        state.CompleteFile(fileSize);
    }

    private static async Task VerifyTreesAsync(string source, string copy, CancellationToken cancellationToken)
    {
        var sourceDirectories = EnumerateDirectories(source)
            .Select(path => Path.GetRelativePath(source, path))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var copyDirectories = EnumerateDirectories(copy)
            .Select(path => Path.GetRelativePath(copy, path))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!sourceDirectories.SetEquals(copyDirectories))
            throw new IOException("The copied folder does not contain the same folders as the original.");

        var sourceFiles = EnumerateFiles(source).ToDictionary(p => Path.GetRelativePath(source, p), StringComparer.OrdinalIgnoreCase);
        var copyFiles = EnumerateFiles(copy).ToDictionary(p => Path.GetRelativePath(copy, p), StringComparer.OrdinalIgnoreCase);
        if (sourceFiles.Count != copyFiles.Count || sourceFiles.Keys.Any(path => !copyFiles.ContainsKey(path)))
            throw new IOException("The copied folder does not contain the same files as the original.");

        foreach (var (relativePath, originalFile) in sourceFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var copiedFile = copyFiles[relativePath];
            if (new FileInfo(originalFile).Length != new FileInfo(copiedFile).Length)
                throw new IOException($"A copied file did not match the original: {relativePath}");

            var originalHash = await HashFileAsync(originalFile, cancellationToken);
            var copiedHash = await HashFileAsync(copiedFile, cancellationToken);
            if (!CryptographicOperations.FixedTimeEquals(originalHash, copiedHash))
                throw new IOException($"A copied file did not match the original: {relativePath}");

            var originalStreams = WindowsFileStreams.GetAlternateStreams(originalFile)
                .ToDictionary(stream => stream.Name, StringComparer.OrdinalIgnoreCase);
            var copiedStreams = WindowsFileStreams.GetAlternateStreams(copiedFile)
                .ToDictionary(stream => stream.Name, StringComparer.OrdinalIgnoreCase);
            if (originalStreams.Count != copiedStreams.Count ||
                originalStreams.Keys.Any(name => !copiedStreams.ContainsKey(name)))
                throw new IOException($"A copied file has different data streams: {relativePath}");

            foreach (var (streamName, originalStream) in originalStreams)
            {
                var copiedStream = copiedStreams[streamName];
                if (originalStream.Length != copiedStream.Length)
                    throw new IOException($"A copied file stream did not match the original: {relativePath}");

                var originalStreamHash = await HashFileAsync(originalFile + streamName, cancellationToken);
                var copiedStreamHash = await HashFileAsync(copiedFile + streamName, cancellationToken);
                if (!CryptographicOperations.FixedTimeEquals(originalStreamHash, copiedStreamHash))
                    throw new IOException($"A copied file stream did not match the original: {relativePath}");
            }
        }
    }

    private static IEnumerable<string> EnumerateDirectories(string root)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(root))
        {
            if (PathValidationService.IsReparsePoint(entry))
                throw new IOException($"A link appeared during the copy and was not followed: {entry}");
            if (Directory.Exists(entry))
            {
                yield return entry;
                foreach (var nested in EnumerateDirectories(entry))
                    yield return nested;
            }
        }
    }

    private static async Task<byte[]> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        return await SHA256.HashDataAsync(stream, cancellationToken);
    }

    private sealed class CopyProgressState(long totalBytes, IProgress<OperationProgress>? progress)
    {
        private long _copiedBytes;

        public long CompletedBytes { get; private set; }

        public void ReportBytesCopied(long bytes)
        {
            _copiedBytes = Math.Max(_copiedBytes, bytes);
            if (totalBytes > 0)
                progress?.Report(new OperationProgress("Copying your folder...", 5 + 70d * _copiedBytes / totalBytes));
        }

        public void CompleteFile(long fileSize)
        {
            CompletedBytes = checked(CompletedBytes + fileSize);
            ReportBytesCopied(CompletedBytes);
        }
    }

    private static IEnumerable<string> EnumerateFiles(string root)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(root))
        {
            if (PathValidationService.IsReparsePoint(entry))
                throw new IOException($"A link appeared during the copy and was not followed: {entry}");
            if (Directory.Exists(entry))
            {
                foreach (var nested in EnumerateFiles(entry))
                    yield return nested;
            }
            else
            {
                yield return entry;
            }
        }
    }

    private static async Task DeleteTreeSafelyAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (PathValidationService.IsReparsePoint(path))
            throw new IOException($"Refusing to delete a link during cleanup: {path}");

        foreach (var entry in Directory.EnumerateFileSystemEntries(path))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (PathValidationService.IsReparsePoint(entry))
                throw new IOException($"Refusing to follow a link during cleanup: {entry}");
            if (Directory.Exists(entry))
                await DeleteTreeSafelyAsync(entry, cancellationToken);
            else
                DeleteFileSafely(entry);
        }
        DeleteDirectorySafely(path);
    }

    private void RestoreOriginal(string source, string backup, string destination)
    {
        if (Directory.Exists(source) || File.Exists(source))
        {
            var possibleLink = links.Inspect(source);
            if (possibleLink is null ||
                possibleLink.Type != LinkType.FolderJunction ||
                !PathValidationService.PathsEqual(possibleLink.TargetPath, destination))
                throw new IOException("The original location is occupied by something other than the expected connection.");
            links.RemoveLink(source);
        }

        if (!Directory.Exists(backup))
            throw new DirectoryNotFoundException($"The recovery folder is missing: {backup}");

        Directory.Move(backup, source);
    }

    private static FileMetadata CaptureMetadata(string path) => new(
        File.GetCreationTimeUtc(path),
        File.GetLastWriteTimeUtc(path),
        File.GetLastAccessTimeUtc(path),
        File.GetAttributes(path));

    private static void ApplyMetadata(string path, FileMetadata metadata)
    {
        var isDirectory = metadata.Attributes.HasFlag(FileAttributes.Directory);
        if (isDirectory)
        {
            Directory.SetCreationTimeUtc(path, metadata.CreationTimeUtc);
            Directory.SetLastWriteTimeUtc(path, metadata.LastWriteTimeUtc);
            Directory.SetLastAccessTimeUtc(path, metadata.LastAccessTimeUtc);
        }
        else
        {
            File.SetCreationTimeUtc(path, metadata.CreationTimeUtc);
            File.SetLastWriteTimeUtc(path, metadata.LastWriteTimeUtc);
            File.SetLastAccessTimeUtc(path, metadata.LastAccessTimeUtc);
        }
        var preservedAttributes = metadata.Attributes &
                                 (FileAttributes.Directory | FileAttributes.ReadOnly | FileAttributes.Hidden |
                                  FileAttributes.System | FileAttributes.Archive | FileAttributes.NotContentIndexed);
        File.SetAttributes(path, preservedAttributes == 0 ? FileAttributes.Normal : preservedAttributes);
    }

    private static void DeleteFileSafely(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReadOnly) != 0)
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        try
        {
            File.Delete(path);
        }
        catch
        {
            if (File.Exists(path))
                File.SetAttributes(path, attributes);
            throw;
        }
    }

    private static void DeleteDirectorySafely(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReadOnly) != 0)
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        try
        {
            Directory.Delete(path);
        }
        catch
        {
            if (Directory.Exists(path))
                File.SetAttributes(path, attributes);
            throw;
        }
    }

    private sealed record FileMetadata(
        DateTime CreationTimeUtc,
        DateTime LastWriteTimeUtc,
        DateTime LastAccessTimeUtc,
        FileAttributes Attributes);

    private static string ToFriendlyMessage(Exception exception)
    {
        if (exception is UnauthorizedAccessException ||
            exception is System.ComponentModel.Win32Exception { NativeErrorCode: 5 or 1314 })
            return "Windows did not allow this operation. You may need administrator permission.";
        if (exception is System.ComponentModel.Win32Exception { NativeErrorCode: 39 or 112 })
            return "There is not enough free space at the destination.";
        if (exception is DirectoryNotFoundException or FileNotFoundException)
            return "A folder could not be found. Check the selected locations and try again.";
        if (exception is IOException)
            return "LinkEasy could not safely complete this operation. Your original folder has been preserved.";
        return "Something went wrong. Your original folder has been preserved.";
    }

    private static bool IsLocalDrivePath(string path)
    {
        var root = Path.GetPathRoot(path);
        if (root is not { Length: 3 } ||
            !char.IsAsciiLetter(root[0]) ||
            root[1] != ':' ||
            Path.DirectorySeparatorChar != root[2])
            return false;

        return new DriveInfo(root).DriveType != DriveType.Network;
    }
}
