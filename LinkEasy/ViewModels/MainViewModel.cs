using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LinkEasy.Models;
using LinkEasy.Services;
using Microsoft.Extensions.Logging;

namespace LinkEasy.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly FolderMoveService _moveService;
    private readonly ILinkService _linkService;
    private readonly OperationHistoryService _historyService;
    private readonly DialogService _dialogs;
    private readonly ILogger<MainViewModel> _logger;
    private CancellationTokenSource? _operationCancellation;

    public MainViewModel(
        FolderMoveService moveService,
        ILinkService linkService,
        OperationHistoryService historyService,
        DialogService dialogs,
        ILogger<MainViewModel> logger)
    {
        _moveService = moveService;
        _linkService = linkService;
        _historyService = historyService;
        _dialogs = dialogs;
        _logger = logger;
        _ = LoadHistoryAsync();
    }

    [ObservableProperty]
    private string currentPage = "Home";

    [ObservableProperty]
    private string sourceFolder = string.Empty;

    [ObservableProperty]
    private string destinationFolder = string.Empty;

    [ObservableProperty]
    private string linkTarget = string.Empty;

    [ObservableProperty]
    private string linkParent = string.Empty;

    [ObservableProperty]
    private string linkScanFolder = string.Empty;

    [ObservableProperty]
    private string linkMode = "Folder";

    [ObservableProperty]
    private string selectedFolderLinkType = "Folder connection (recommended)";

    [ObservableProperty]
    private string progressMessage = string.Empty;

    [ObservableProperty]
    private double progressPercent;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private string statusMessage = "Choose an action to get started.";

    [ObservableProperty]
    private LinkInfo? selectedLink;

    public ObservableCollection<OperationRecord> RecentOperations { get; } = [];
    public ObservableCollection<LinkInfo> Links { get; } = [];
    public IReadOnlyList<string> FolderLinkTypes { get; } =
        ["Folder connection (recommended)", "Folder symbolic link (may need permission)"];

    public string LinkPreviewPath =>
        string.IsNullOrWhiteSpace(LinkTarget) || string.IsNullOrWhiteSpace(LinkParent)
            ? "Choose a target and a location to see the new link."
            : Path.Combine(LinkParent, Path.GetFileName(Path.TrimEndingDirectorySeparator(LinkTarget)));

    public bool IsFolderLink => LinkMode == "Folder";
    public bool IsFileLink => LinkMode == "File";

    [RelayCommand]
    private void Navigate(string? page)
    {
        if (!string.IsNullOrWhiteSpace(page))
            CurrentPage = page;
    }

    [RelayCommand]
    private void ChooseLinkMode(string? mode)
    {
        if (mode is not ("Folder" or "File"))
            return;

        LinkMode = mode;
        LinkTarget = string.Empty;
        OnPropertyChanged(nameof(LinkPreviewPath));
        OnPropertyChanged(nameof(IsFolderLink));
        OnPropertyChanged(nameof(IsFileLink));
    }

    [RelayCommand]
    private void BrowseSource()
    {
        if (CurrentPage == "CreateLink" && IsFileLink)
        {
            var file = _dialogs.PickFile();
            if (file is not null)
                LinkTarget = file;
            return;
        }

        var folder = _dialogs.PickFolder("Choose the folder");
        if (folder is null)
            return;

        if (CurrentPage == "MoveFolder")
            SourceFolder = folder;
        else
            LinkTarget = folder;
    }

    [RelayCommand]
    private void BrowseDestination()
    {
        var folder = _dialogs.PickFolder("Choose where the new folder should be stored");
        if (folder is null)
            return;

        if (CurrentPage == "MoveFolder")
            DestinationFolder = folder;
        else if (CurrentPage == "ManageLinks")
            LinkScanFolder = folder;
        else
            LinkParent = folder;
    }

    [RelayCommand]
    private void BrowseScanFolder()
    {
        var folder = _dialogs.PickFolder("Choose a folder to look for links inside");
        if (folder is not null)
            LinkScanFolder = folder;
    }

    [RelayCommand]
    private async Task MoveFolderAsync()
    {
        if (IsBusy)
            return;

        var finalPath = string.IsNullOrWhiteSpace(SourceFolder) || string.IsNullOrWhiteSpace(DestinationFolder)
            ? string.Empty
            : Path.Combine(DestinationFolder, Path.GetFileName(Path.TrimEndingDirectorySeparator(SourceFolder)));
        if (!_dialogs.Confirm(
                "Move folder safely",
                $"LinkEasy will copy and check your folder, connect the original location to the new copy, and only then remove the old data.{Environment.NewLine}{Environment.NewLine}" +
                $"Original: {SourceFolder}{Environment.NewLine}New location: {finalPath}{Environment.NewLine}{Environment.NewLine}Continue?"))
            return;

        IsBusy = true;
        _operationCancellation = new CancellationTokenSource();
        ProgressPercent = 0;
        var progress = new Progress<OperationProgress>(update =>
        {
            ProgressMessage = update.Stage;
            ProgressPercent = update.Percent;
        });

        OperationResult result;
        try
        {
            result = await _moveService.MoveAsync(SourceFolder, DestinationFolder, progress, _operationCancellation.Token);
        }
        finally
        {
            _operationCancellation.Dispose();
            _operationCancellation = null;
            IsBusy = false;
        }

        StatusMessage = result.Message;
        _dialogs.ShowMessage(result.Succeeded ? "Move complete" : "Could not move folder", result.Message, result.Details);
        await RecordAsync("Move folder", SourceFolder, finalPath, result);
    }

    [RelayCommand]
    private void CancelOperation() => _operationCancellation?.Cancel();

    [RelayCommand]
    private void PrepareFolderLink() => PrepareLink("Folder");

    [RelayCommand]
    private void PrepareFileLink() => PrepareLink("File");

    [RelayCommand]
    private async Task CreateLinkAsync()
    {
        if (IsBusy)
            return;

        var target = LinkTarget;
        var link = LinkPreviewPath;
        var mode = LinkMode;
        if (!_dialogs.Confirm(
                "Create this connection?",
                $"This creates a link at the chosen location. It will not move or delete the original.{Environment.NewLine}{Environment.NewLine}" +
                $"Original: {target}{Environment.NewLine}New link: {link}{Environment.NewLine}{Environment.NewLine}Continue?"))
            return;

        IsBusy = true;
        OperationResult result;
        try
        {
            await Task.Run(() =>
            {
                if (mode == "File")
                    _linkService.CreateFileLink(target, link);
                else
                    _linkService.CreateFolderLink(
                        target,
                        link,
                        SelectedFolderLinkType.StartsWith("Folder symbolic", StringComparison.Ordinal)
                            ? LinkType.FolderSymbolicLink
                            : LinkType.FolderJunction);
            });
            result = OperationResult.Success("The new connection is ready.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not create a {LinkMode} link from {Link} to {Target}", mode, link, target);
            result = OperationResult.Failure(
                ex is UnauthorizedAccessException ||
                ex is System.ComponentModel.Win32Exception { NativeErrorCode: 5 or 1314 }
                    ? "Windows did not allow this operation. You may need permission or Developer Mode."
                    : "LinkEasy could not create this connection. The original was not changed.",
                ex.Message);
        }
        finally
        {
            IsBusy = false;
        }

        StatusMessage = result.Message;
        _dialogs.ShowMessage(result.Succeeded ? "Connection created" : "Could not create connection", result.Message, result.Details);
        await RecordAsync(mode == "File" ? "Create file link" : "Create folder link", target, link, result);
    }

    [RelayCommand]
    private async Task ScanLinksAsync()
    {
        if (IsBusy)
            return;

        if (string.IsNullOrWhiteSpace(LinkScanFolder))
        {
            _dialogs.ShowMessage("Choose a folder", "Select a folder to look for existing links.");
            return;
        }

        var scanFolder = LinkScanFolder;
        IsBusy = true;
        try
        {
            var found = await Task.Run(() => _linkService.FindLinks(scanFolder));
            Links.Clear();
            foreach (var link in found)
                Links.Add(link);
            StatusMessage = found.Count == 0
                ? "No links found in that folder."
                : $"Found {found.Count} link{(found.Count == 1 ? string.Empty : "s")}.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not scan for links under {Folder}", LinkScanFolder);
            StatusMessage = "Windows could not scan that folder. Check that you have permission to access it.";
            _dialogs.ShowMessage("Could not scan folder", StatusMessage, ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenLinkTarget()
    {
        if (SelectedLink is not { } link)
            return;
        OpenPath(link.TargetPath);
    }

    [RelayCommand]
    private void OpenLinkLocation()
    {
        if (SelectedLink is not { } link)
            return;
        OpenPath(link.LinkPath);
    }

    [RelayCommand]
    private async Task RemoveLinkAsync()
    {
        if (IsBusy || SelectedLink is not { } link)
            return;
        if (!_dialogs.Confirm(
                "Remove this link?",
                $"This removes only the connection at:{Environment.NewLine}{link.LinkPath}{Environment.NewLine}{Environment.NewLine}" +
                $"The original folder or file at {link.TargetPath} will not be deleted. Continue?"))
            return;

        IsBusy = true;
        try
        {
            await Task.Run(() => _linkService.RemoveLink(link.LinkPath));
            Links.Remove(link);
            SelectedLink = null;
            StatusMessage = "The link was removed. Its target was not changed.";
            await RecordAsync(
                "Remove link",
                link.TargetPath,
                link.LinkPath,
                OperationResult.Success("The link was removed. Its target was not changed."));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not remove link at {Path}", link.LinkPath);
            var result = OperationResult.Failure(
                "Windows could not verify or remove this link. Nothing else was deleted.",
                ex.Message);
            StatusMessage = result.Message;
            _dialogs.ShowMessage("Could not remove link", result.Message, result.Details);
            await RecordAsync("Remove link", link.TargetPath, link.LinkPath, result);
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnLinkTargetChanged(string value) => OnPropertyChanged(nameof(LinkPreviewPath));
    partial void OnLinkParentChanged(string value) => OnPropertyChanged(nameof(LinkPreviewPath));
    partial void OnSelectedLinkChanged(LinkInfo? value)
    {
        OnPropertyChanged(nameof(SelectedLink));
    }

    private void PrepareLink(string mode)
    {
        LinkMode = mode;
        LinkTarget = string.Empty;
        LinkParent = string.Empty;
        CurrentPage = "CreateLink";
        OnPropertyChanged(nameof(IsFolderLink));
        OnPropertyChanged(nameof(IsFileLink));
        OnPropertyChanged(nameof(LinkPreviewPath));
    }

    private async Task LoadHistoryAsync()
    {
        foreach (var operation in await _historyService.LoadAsync())
            RecentOperations.Add(operation);
    }

    private async Task RecordAsync(string type, string source, string destination, OperationResult result)
    {
        var record = new OperationRecord(
            type,
            source,
            destination,
            DateTimeOffset.Now,
            result.Succeeded ? "Completed" : "Not completed",
            result.Details ?? result.Message);
        RecentOperations.Insert(0, record);
        while (RecentOperations.Count > 50)
            RecentOperations.RemoveAt(RecentOperations.Count - 1);

        try
        {
            await _historyService.SaveAsync(record);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not save operation history");
        }
    }

    private void OpenPath(string path)
    {
        try
        {
            if (!Directory.Exists(path) && !File.Exists(path))
            {
                _dialogs.ShowMessage("Location unavailable", "This location is no longer available.");
                return;
            }

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not open location {Path}", path);
            _dialogs.ShowMessage("Could not open location", "Windows could not open this location.", ex.Message);
        }
    }
}
