using Microsoft.Data.Sqlite;

namespace Synvanta.Automation.TestSupport;

public sealed class TemporaryDatabase : IDisposable
{
    public TemporaryDatabase()
    {
        var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "synvanta-tests");
        Directory.CreateDirectory(directory);
        Path = System.IO.Path.Combine(directory, $"synvanta-{Guid.NewGuid():N}.db");
    }

    public string Path { get; }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try
            {
                var file = Path + suffix;
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
