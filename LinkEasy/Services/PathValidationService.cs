namespace LinkEasy.Services;

public sealed class PathValidationService
{
    public string Normalize(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    public void ValidateMovePaths(string source, string destination)
    {
        var sourcePath = Normalize(source);
        var destinationPath = Normalize(destination);

        if (!Directory.Exists(sourcePath))
            throw new DirectoryNotFoundException("Choose a folder that exists.");
        if (HasReparsePointInPath(sourcePath))
            throw new IOException("The selected source is already a link. Choose the folder it points to instead.");
        if (!Directory.Exists(destinationPath))
            throw new DirectoryNotFoundException("Choose an existing destination folder.");
        if (HasReparsePointInPath(destinationPath))
            throw new IOException("Choose a destination that is not inside another folder connection.");
        if (PathsEqual(sourcePath, destinationPath))
            throw new IOException("The source and destination must be different folders.");
        var finalPath = Path.Combine(destinationPath, Path.GetFileName(sourcePath));
        if (PathsEqual(sourcePath, finalPath) ||
            IsSameOrChild(finalPath, sourcePath) || IsSameOrChild(sourcePath, finalPath))
            throw new IOException("The source and destination cannot be inside one another.");

        var leaf = Path.GetFileName(sourcePath);
        if (string.IsNullOrWhiteSpace(leaf) || Path.GetPathRoot(sourcePath)?.Equals(sourcePath, StringComparison.OrdinalIgnoreCase) == true)
            throw new IOException("A drive root cannot be moved.");

        if (EntryExists(Path.Combine(destinationPath, leaf)))
            throw new IOException("A folder or file with that name already exists at the destination.");
    }

    public void ValidateLinkPaths(string target, string linkPath, bool targetIsDirectory)
    {
        var targetPath = Normalize(target);
        var link = Normalize(linkPath);

        var targetExists = targetIsDirectory ? Directory.Exists(targetPath) : File.Exists(targetPath);
        if (!targetExists)
            throw new FileNotFoundException(targetIsDirectory
                ? "Choose a folder that exists."
                : "Choose a file that exists.", targetPath);
        if (HasReparsePointInPath(targetPath))
            throw new IOException("The selected target is itself a link. Choose its real location instead.");
        if (EntryExists(link))
            throw new IOException("Something already exists at the link location. Choose a different location.");

        var parent = Path.GetDirectoryName(link);
        if (string.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent))
            throw new DirectoryNotFoundException("Choose an existing folder for the new link.");
        if (HasReparsePointInPath(parent))
            throw new IOException("Choose a link location that is not inside another folder connection.");
        if (PathsEqual(targetPath, link) ||
            (targetIsDirectory && IsSameOrChild(parent, targetPath)))
            throw new IOException("The link cannot be created inside its own target.");
    }

    public static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
    }

    private static bool EntryExists(string path)
    {
        try
        {
            _ = File.GetAttributes(path);
            return true;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
    }

    private static bool HasReparsePointInPath(string path)
    {
        var current = Path.GetFullPath(path);
        while (true)
        {
            if (IsReparsePoint(current))
                return true;

            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrWhiteSpace(parent) || PathsEqual(parent, current))
                return false;
            current = parent;
        }
    }

    public static bool PathsEqual(string left, string right) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)),
            StringComparison.OrdinalIgnoreCase);

    private static bool IsSameOrChild(string candidate, string parent)
    {
        var parentFullPath = Path.GetFullPath(parent);
        var parentWithSeparator = Path.EndsInDirectorySeparator(parentFullPath)
            ? parentFullPath
            : parentFullPath + Path.DirectorySeparatorChar;
        var fullCandidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate));
        return fullCandidate.Equals(Path.TrimEndingDirectorySeparator(parentFullPath), StringComparison.OrdinalIgnoreCase) ||
               fullCandidate.StartsWith(parentWithSeparator, StringComparison.OrdinalIgnoreCase);
    }
}
