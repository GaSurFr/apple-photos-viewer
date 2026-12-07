using Claunia.PropertyList;
using Microsoft.Data.Sqlite;

namespace PhotosEngine;

public static class SchemaVersionDetector
{
    /// <summary>
    /// Reads Z_METADATA.Z_PLIST (a binary plist) from an already-open
    /// Photos.sqlite connection, extracts PLModelVersion, and returns the
    /// matching <see cref="SchemaProfile"/>.
    /// </summary>
    /// <exception cref="UnsupportedSchemaVersionException">
    /// No known profile covers the model version found. Thrown rather than
    /// falling back to a guess, per the brief's "tolerant to schema
    /// differences, but explicit about what it does not know" requirement.
    /// </exception>
    public static SchemaProfile Detect(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Z_PLIST FROM Z_METADATA ORDER BY Z_VERSION DESC LIMIT 1";

        object? result;
        try
        {
            result = command.ExecuteScalar();
        }
        catch (SqliteException ex)
        {
            throw new UnsupportedSchemaVersionException(
                "Table Z_METADATA not found: this file is not a recognized Photos.sqlite database (Photos 5+).")
            { Data = { ["inner"] = ex } };
        }

        if (result is not byte[] plistBytes)
        {
            throw new UnsupportedSchemaVersionException("Z_METADATA.Z_PLIST is empty or missing.");
        }

        NSObject plist;
        try
        {
            plist = PropertyListParser.Parse(plistBytes);
        }
        catch (Exception ex)
        {
            throw new UnsupportedSchemaVersionException($"Could not parse the binary plist in Z_METADATA: {ex.Message}");
        }

        if (plist is not NSDictionary dict || !dict.TryGetValue("PLModelVersion", out var modelVersionObj))
        {
            throw new UnsupportedSchemaVersionException("The Z_METADATA plist has no PLModelVersion key.");
        }

        int modelVersion = modelVersionObj switch
        {
            NSNumber n => n.ToInt(),
            _ => throw new UnsupportedSchemaVersionException("PLModelVersion is not an integer."),
        };

        var profile = SchemaProfile.Known.FirstOrDefault(p => modelVersion >= p.MinModelVersion && modelVersion <= p.MaxModelVersion);
        if (profile is null)
        {
            throw new UnsupportedSchemaVersionException(
                $"Unrecognized Photos schema version (PLModelVersion={modelVersion}). " +
                "No known profile covers it: the schema may have changed in a macOS/Photos version newer " +
                "than this engine knows about. Update SchemaProfile.");
        }

        return profile;
    }
}
