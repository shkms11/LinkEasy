using LinkEasy.Models;

namespace LinkEasy.Services;

public interface ILinkService
{
    void CreateFolderLink(string target, string linkPath, LinkType type);
    void CreateFileLink(string target, string linkPath);
    LinkInfo? Inspect(string path);
    void RemoveLink(string path);
    IReadOnlyList<LinkInfo> FindLinks(string root);
}
