namespace LinkEasy.Models;

public enum LinkType
{
    FolderJunction,
    FolderSymbolicLink,
    FileSymbolicLink
}

public enum LinkStatus
{
    Working,
    Broken,
    Invalid
}

public sealed record LinkInfo(
    string Name,
    string LinkPath,
    string TargetPath,
    LinkType Type,
    LinkStatus Status)
{
    public string TypeLabel => Type switch
    {
        LinkType.FolderJunction => "Folder connection",
        LinkType.FolderSymbolicLink => "Folder symbolic link",
        LinkType.FileSymbolicLink => "File symbolic link",
        _ => "Unknown link"
    };
}
