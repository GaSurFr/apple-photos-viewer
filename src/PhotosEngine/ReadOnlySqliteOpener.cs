using Microsoft.Data.Sqlite;

namespace PhotosEngine;

/// <summary>
/// Opens a Photos.sqlite file strictly read-only, never writing to the
/// library. Mirrors the fallback osxphotos uses
/// (sqlite_open_ro_with_temp_copy in sqlite_utils.py): if the database
/// cannot be opened read-only as-is (e.g. a stale -wal/-shm file left behind
/// needs replaying, which SQLite may refuse to do on a read-only open), the
/// db file and any -wal/-shm siblings are copied to a temp folder outside
/// the library and opened from there instead. The original library is never
/// touched.
/// </summary>
public static class ReadOnlySqliteOpener
{
    public static SqliteConnection Open(string databasePath)
    {
        var connection = TryOpen(databasePath);
        if (connection is not null)
        {
            return connection;
        }

        var tempDir = Directory.CreateTempSubdirectory("apple-photos-viewer-db-");
        var tempDbPath = Path.Combine(tempDir.FullName, Path.GetFileName(databasePath));
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var src = databasePath + suffix;
            if (File.Exists(src))
            {
                File.Copy(src, tempDbPath + suffix, overwrite: true);
            }
        }

        return TryOpen(tempDbPath)
            ?? throw new PhotosLibraryException(
                $"Could not open the database, even after a temporary copy: {databasePath}");
    }

    private static SqliteConnection? TryOpen(string databasePath)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
        };

        var connection = new SqliteConnection(builder.ConnectionString);
        try
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            command.ExecuteScalar();
            return connection;
        }
        catch (SqliteException)
        {
            connection.Dispose();
            return null;
        }
    }
}
