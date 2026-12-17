using System.Text.Json;
using LinkEasy.Models;
using Microsoft.Extensions.Logging;

namespace LinkEasy.Services;

public sealed class OperationHistoryService(ILogger<OperationHistoryService> logger)
{
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private readonly string _historyPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LinkEasy",
        "operations.json");

    public async Task<IReadOnlyList<OperationRecord>> LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (!File.Exists(_historyPath))
                return [];
            await using var stream = File.OpenRead(_historyPath);
            return await JsonSerializer.DeserializeAsync<List<OperationRecord>>(stream, cancellationToken: cancellationToken) ?? [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not read the LinkEasy operation history");
            return [];
        }
    }

    public async Task SaveAsync(OperationRecord record, CancellationToken cancellationToken = default)
    {
        await _saveLock.WaitAsync(cancellationToken);
        try
        {
            var records = (await LoadAsync(cancellationToken)).Prepend(record).Take(50).ToList();
            var directory = Path.GetDirectoryName(_historyPath)!;
            Directory.CreateDirectory(directory);
            var temporaryPath = Path.Combine(directory, $".operations-{Guid.NewGuid():N}.tmp");
            try
            {
                await using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, true))
                    await JsonSerializer.SerializeAsync(stream, records, cancellationToken: cancellationToken);
                File.Move(temporaryPath, _historyPath, overwrite: true);
            }
            catch
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
                throw;
            }
        }
        finally
        {
            _saveLock.Release();
        }
    }
}
