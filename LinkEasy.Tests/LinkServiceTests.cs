using LinkEasy.Models;
using LinkEasy.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinkEasy.Tests;

public sealed class LinkServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"LinkEasyTests-{Guid.NewGuid():N}");
    private readonly PathValidationService _validation = new();
    private readonly LinkService _links;

    public LinkServiceTests() =>
        _links = new LinkService(_validation, NullLogger<LinkService>.Instance);

    [Fact]
    public void CreateFolderLink_CreatesWorkingJunction()
    {
        var target = MakeFolder("target");
        var parent = MakeFolder("links");
        var link = Path.Combine(parent, "folder");

        _links.CreateFolderLink(target, link, LinkType.FolderJunction);

        var info = Assert.IsType<LinkInfo>(_links.Inspect(link));
        Assert.Equal(LinkType.FolderJunction, info.Type);
        Assert.Equal(LinkStatus.Working, info.Status);
        Assert.True(PathValidationService.PathsEqual(target, info.TargetPath));
        _links.RemoveLink(link);
        Assert.True(Directory.Exists(target));
    }

    [Fact]
    public void CreateFileLink_CreatesWorkingSymbolicLink()
    {
        var target = MakeFile("target.txt", "valuable data");
        var parent = MakeFolder("links");
        var link = Path.Combine(parent, "shortcut.txt");

        _links.CreateFileLink(target, link);

        var info = Assert.IsType<LinkInfo>(_links.Inspect(link));
        Assert.Equal(LinkType.FileSymbolicLink, info.Type);
        Assert.Equal(LinkStatus.Working, info.Status);
        Assert.Equal("valuable data", File.ReadAllText(link));
    }

    [Fact]
    public void Inspect_DetectsBrokenFileSymbolicLink()
    {
        var target = MakeFile("temporary.txt", "temporary");
        var link = Path.Combine(MakeFolder("links"), "shortcut.txt");
        _links.CreateFileLink(target, link);
        File.Delete(target);

        var info = Assert.IsType<LinkInfo>(_links.Inspect(link));

        Assert.Equal(LinkStatus.Broken, info.Status);
    }

    [Fact]
    public void RemoveLink_RemovesConnectionWithoutDeletingTarget()
    {
        var target = MakeFolder("keep");
        File.WriteAllText(Path.Combine(target, "keep.txt"), "keep me");
        var link = Path.Combine(MakeFolder("links"), "folder");
        _links.CreateFolderLink(target, link, LinkType.FolderJunction);

        _links.RemoveLink(link);

        Assert.False(PathValidationService.IsReparsePoint(link));
        Assert.Equal("keep me", File.ReadAllText(Path.Combine(target, "keep.txt")));
    }

    [Fact]
    public void FindLinks_DetectsLinksWithoutFollowingThem()
    {
        var root = MakeFolder("scan");
        var target = MakeFolder("outside");
        var linkedFolder = Path.Combine(root, "linked");
        _links.CreateFolderLink(target, linkedFolder, LinkType.FolderJunction);

        var found = _links.FindLinks(root);

        Assert.Single(found);
        Assert.Equal(linkedFolder, found[0].LinkPath);
    }

    [Fact]
    public void ValidateMovePaths_RejectsMissingSource()
    {
        var destination = MakeFolder("destination");

        Assert.Throws<DirectoryNotFoundException>(() =>
            _validation.ValidateMovePaths(Path.Combine(_root, "missing"), destination));
    }

    [Fact]
    public void ValidateMovePaths_RejectsNestedDestination()
    {
        var source = MakeFolder("source");
        var nested = Directory.CreateDirectory(Path.Combine(source, "nested")).FullName;

        Assert.Throws<IOException>(() => _validation.ValidateMovePaths(source, nested));
    }

    [Fact]
    public void ValidateMovePaths_RejectsExistingDestination()
    {
        var source = MakeFolder("source");
        var destination = MakeFolder("destination");
        Directory.CreateDirectory(Path.Combine(destination, "source"));

        Assert.Throws<IOException>(() => _validation.ValidateMovePaths(source, destination));
    }

    [Fact]
    public void ValidateMovePaths_RejectsBrokenLinkAtDestination()
    {
        var source = MakeFolder("broken-link-source");
        var destination = MakeFolder("broken-link-destination");
        var target = MakeFolder("deleted-target");
        var occupiedPath = Path.Combine(destination, "broken-link-source");
        _links.CreateFolderLink(target, occupiedPath, LinkType.FolderJunction);
        Directory.Delete(target, recursive: true);

        Assert.Equal(LinkStatus.Broken, _links.Inspect(occupiedPath)?.Status);
        Assert.Throws<IOException>(() => _validation.ValidateMovePaths(source, destination));
    }

    [Fact]
    public void ValidateLinkPaths_RejectsMissingDestinationParent()
    {
        var target = MakeFolder("target");
        var missingLink = Path.Combine(_root, "missing-parent", "link");

        Assert.Throws<DirectoryNotFoundException>(() =>
            _validation.ValidateLinkPaths(target, missingLink, targetIsDirectory: true));
    }

    [Fact]
    public async Task MoveAsync_VerifiesCopyAndLeavesWorkingLinkAtOriginalPath()
    {
        var source = MakeFolder("move-source");
        var sourceFile = Path.Combine(source, "data.txt");
        File.WriteAllText(sourceFile, "verified content");
        File.WriteAllText(sourceFile + ":Zone.Identifier:$DATA", "[ZoneTransfer]");
        var lastWrite = DateTime.UtcNow.AddDays(-3);
        File.SetLastWriteTimeUtc(sourceFile, lastWrite);
        File.SetAttributes(sourceFile, FileAttributes.ReadOnly | FileAttributes.Archive);
        var destination = MakeFolder("move-destination");
        var service = new FolderMoveService(_validation, _links, NullLogger<FolderMoveService>.Instance);

        var result = await service.MoveAsync(source, destination);

        Assert.True(result.Succeeded, result.Message + Environment.NewLine + result.Details);
        var newLocation = Path.Combine(destination, "move-source");
        var copiedFile = Path.Combine(newLocation, "data.txt");
        Assert.Equal("verified content", File.ReadAllText(copiedFile));
        Assert.Equal("[ZoneTransfer]", File.ReadAllText(copiedFile + ":Zone.Identifier:$DATA"));
        Assert.True(File.GetAttributes(copiedFile).HasFlag(FileAttributes.ReadOnly));
        Assert.Equal(lastWrite, File.GetLastWriteTimeUtc(copiedFile));
        var link = Assert.IsType<LinkInfo>(_links.Inspect(source));
        Assert.Equal(LinkStatus.Working, link.Status);
        Assert.Equal(LinkType.FolderJunction, link.Type);
        _links.RemoveLink(source);
    }

    [Fact]
    public async Task MoveAsync_RejectsLinksInSourceAndPreservesOriginal()
    {
        var source = MakeFolder("source-with-link");
        var target = MakeFolder("linked-target");
        _links.CreateFolderLink(target, Path.Combine(source, "nested-link"), LinkType.FolderJunction);
        var destination = MakeFolder("destination");
        var service = new FolderMoveService(_validation, _links, NullLogger<FolderMoveService>.Instance);

        var result = await service.MoveAsync(source, destination);

        Assert.False(result.Succeeded);
        Assert.True(Directory.Exists(source));
        Assert.True(Directory.Exists(target));
        Assert.False(Directory.Exists(Path.Combine(destination, "source-with-link")));
        _links.RemoveLink(Path.Combine(source, "nested-link"));
    }

    [Fact]
    public async Task MoveAsync_RestoresOriginalWhenConnectionCreationFails()
    {
        var source = MakeFolder("rollback-source");
        File.WriteAllText(Path.Combine(source, "data.txt"), "original data");
        var destination = MakeFolder("rollback-destination");
        var failingLinks = new FailingFolderLinkService(_links);
        var service = new FolderMoveService(_validation, failingLinks, NullLogger<FolderMoveService>.Instance);

        var result = await service.MoveAsync(source, destination);

        Assert.False(result.Succeeded);
        Assert.Equal("original data", File.ReadAllText(Path.Combine(source, "data.txt")));
        Assert.True(Directory.Exists(Path.Combine(destination, "rollback-source")));
        Assert.Contains("verified copy remains", result.Details, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            Directory.EnumerateDirectories(_root),
            path => Path.GetFileName(path).StartsWith(".LinkEasy-backup-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MoveAsync_CancellationKeepsOriginalAndDoesNotCommitDestination()
    {
        var source = MakeFolder("cancel-source");
        File.WriteAllText(Path.Combine(source, "data.txt"), new string('x', 1024 * 1024));
        var destination = MakeFolder("cancel-destination");
        using var cancellation = new CancellationTokenSource();
        var progress = new InlineProgress(_ =>
        {
            if (_.Stage == "Copying your folder...")
                cancellation.Cancel();
        });
        var service = new FolderMoveService(_validation, _links, NullLogger<FolderMoveService>.Instance);

        var result = await service.MoveAsync(source, destination, progress, cancellation.Token);

        Assert.False(result.Succeeded);
        Assert.Contains("cancelled", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(Path.Combine(source, "data.txt")));
        Assert.False(Directory.Exists(Path.Combine(destination, "cancel-source")));
    }

    [Fact]
    public async Task MoveAsync_LockedFileFailurePreservesSource()
    {
        var source = MakeFolder("locked-source");
        var file = Path.Combine(source, "locked.txt");
        File.WriteAllText(file, "keep this file");
        var destination = MakeFolder("locked-destination");
        using var lockHandle = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
        var service = new FolderMoveService(_validation, _links, NullLogger<FolderMoveService>.Instance);

        var result = await service.MoveAsync(source, destination);

        Assert.False(result.Succeeded);
        Assert.True(Directory.Exists(source));
        Assert.False(Directory.Exists(Path.Combine(destination, "locked-source")));
    }

    private string MakeFolder(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    private string MakeFile(string name, string content)
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, content);
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            foreach (var link in _links.FindLinks(_root))
            {
                try
                {
                    _links.RemoveLink(link.LinkPath);
                }
                catch (IOException)
                {
                }
            }
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            foreach (var directory in Directory.EnumerateDirectories(_root, "*", SearchOption.AllDirectories))
                File.SetAttributes(directory, FileAttributes.Directory);
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class FailingFolderLinkService(ILinkService inner) : ILinkService
    {
        public void CreateFolderLink(string target, string linkPath, LinkType type) =>
            throw new IOException("Simulated connection failure.");

        public void CreateFileLink(string target, string linkPath) => inner.CreateFileLink(target, linkPath);
        public LinkInfo? Inspect(string path) => inner.Inspect(path);
        public void RemoveLink(string path) => inner.RemoveLink(path);
        public IReadOnlyList<LinkInfo> FindLinks(string root) => inner.FindLinks(root);
    }

    private sealed class InlineProgress(Action<OperationProgress> report) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => report(value);
    }
}
