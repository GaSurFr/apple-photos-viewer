namespace PhotosEngine;

/// <summary>Base type for every error the engine raises about the library being read.</summary>
public class PhotosLibraryException(string message) : Exception(message);

/// <summary>
/// The folder does not look like a complete .photoslibrary (missing database
/// or originals folder). Thrown instead of silently treating a partial copy
/// as valid, per the project's "no partial copy" requirement.
/// </summary>
public sealed class IncompleteLibraryException(string message) : PhotosLibraryException(message);

/// <summary>
/// The database's PLModelVersion does not match any schema profile this
/// engine knows how to read. Thrown instead of guessing column names.
/// </summary>
public sealed class UnsupportedSchemaVersionException(string message) : PhotosLibraryException(message);
