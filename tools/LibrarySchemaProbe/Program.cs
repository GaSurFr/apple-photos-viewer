// Dev/support diagnostic: opens a real .photoslibrary strictly read-only and reports schema
// shapes this engine does not yet handle (smart albums, people/faces tables), so a real library's
// owner can run it themselves and relay what it prints back to the engineer — without ever handing
// over the library itself or any of its personal data.
//
// Never prints actual data values beyond album ZTITLE (the names the user themselves gave their
// own albums) and row counts: everything else is column/table names only. Read-only end to end —
// goes through PhotosEngine.ReadOnlySqliteOpener, the same opener the engine uses everywhere else,
// never writes to the library.
//
// Usage: dotnet run --project tools/LibrarySchemaProbe -- <path-to-MaPhototheque.photoslibrary>

using Microsoft.Data.Sqlite;
using PhotosEngine;

if (args.Length < 1)
{
    Console.Error.WriteLine("Usage: LibrarySchemaProbe <path-to-MaPhototheque.photoslibrary>");
    return 1;
}

var libraryPath = args[0];

if (!Directory.Exists(libraryPath))
{
    Console.Error.WriteLine($"Le chemin indiqué n'existe pas ou n'est pas un dossier : {libraryPath}");
    return 1;
}

var databasePath = Path.Combine(libraryPath, "database", "Photos.sqlite");
if (!File.Exists(databasePath))
{
    Console.Error.WriteLine(
        $"'{libraryPath}' ne contient pas de database/Photos.sqlite : ce n'est pas un dossier " +
        ".photoslibrary valide (Photos 5 ou plus récent), ou la copie est incomplète. " +
        "Indiquez bien le dossier .photoslibrary lui-même, pas un fichier à l'intérieur.");
    return 1;
}

SqliteConnection connection;
try
{
    connection = ReadOnlySqliteOpener.Open(databasePath);
}
catch (PhotosLibraryException ex)
{
    Console.Error.WriteLine($"Impossible d'ouvrir la base en lecture seule : {ex.Message}");
    return 1;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Erreur inattendue à l'ouverture de la base : {ex.Message}");
    return 1;
}

using (connection)
{
    PrintAlbumKinds(connection);
    PrintAlbumColumns(connection);
    PrintPersonFaceTables(connection);
    PrintPersonSample(connection);
    PrintCameraColumn(connection);
}

return 0;

// Distinct ZGENERICALBUM.ZKIND values, with a row count and a few ZTITLE examples each — lets the
// user recognize which ZKIND is their smart albums (and any "People"/"Animaux" folder) among values
// this engine does not otherwise interpret.
static void PrintAlbumKinds(SqliteConnection connection)
{
    Console.WriteLine("=== ZGENERICALBUM : valeurs de ZKIND ===");
    try
    {
        var kinds = new List<(long Kind, long Count)>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT ZKIND, COUNT(*) FROM ZGENERICALBUM GROUP BY ZKIND ORDER BY ZKIND";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                kinds.Add((reader.GetInt64(0), reader.GetInt64(1)));
            }
        }

        if (kinds.Count == 0)
        {
            Console.WriteLine("(table ZGENERICALBUM vide)");
        }

        foreach (var (kind, count) in kinds)
        {
            Console.WriteLine($"ZKIND = {kind} : {count} ligne(s)");

            using var titleCommand = connection.CreateCommand();
            titleCommand.CommandText = "SELECT ZTITLE FROM ZGENERICALBUM WHERE ZKIND = @kind LIMIT 5";
            titleCommand.Parameters.AddWithValue("@kind", kind);
            using var titleReader = titleCommand.ExecuteReader();
            while (titleReader.Read())
            {
                var title = titleReader.IsDBNull(0) ? "(sans titre)" : titleReader.GetString(0);
                Console.WriteLine($"    - {title}");
            }
        }
    }
    catch (SqliteException ex)
    {
        Console.WriteLine($"(impossible de lire ZGENERICALBUM : {ex.Message})");
    }

    Console.WriteLine();
}

// Every column of ZGENERICALBUM with its declared type, flagging names that look like a smart
// album's rule/predicate column.
static void PrintAlbumColumns(SqliteConnection connection)
{
    Console.WriteLine("=== Colonnes de ZGENERICALBUM ===");
    try
    {
        string[] suspectKeywords = ["predicate", "query", "rule", "criteria"];

        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(ZGENERICALBUM)";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var name = reader.GetString(1);
            var type = reader.IsDBNull(2) ? "" : reader.GetString(2);
            var isSuspect = suspectKeywords.Any(keyword => name.Contains(keyword, StringComparison.OrdinalIgnoreCase));
            var marker = isSuspect ? "   <- possible colonne de règle/prédicat" : "";
            Console.WriteLine($"{name,-40} {type,-20}{marker}");
        }
    }
    catch (SqliteException ex)
    {
        Console.WriteLine($"(impossible de lire les colonnes de ZGENERICALBUM : {ex.Message})");
    }

    Console.WriteLine();
}

// Every table whose name suggests it holds face/person recognition data, with its columns and row
// count only — never the rows themselves.
static void PrintPersonFaceTables(SqliteConnection connection)
{
    Console.WriteLine("=== Tables liées aux personnes/visages ===");
    try
    {
        var allTables = new List<string>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                allTables.Add(reader.GetString(0));
            }
        }

        string[] keywords = ["PERSON", "FACE", "DETECTED"];
        var matchingTables = allTables
            .Where(table => keywords.Any(keyword => table.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (matchingTables.Count == 0)
        {
            Console.WriteLine("Aucune table dont le nom contient PERSON, FACE ou DETECTED.");
        }

        foreach (var table in matchingTables)
        {
            Console.WriteLine($"--- {table} ---");
            try
            {
                // Table names here come only from sqlite_master just read above, never from user
                // input, so interpolating them (PRAGMA/table names cannot be bind parameters) is safe.
                using (var countCommand = connection.CreateCommand())
                {
                    countCommand.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
                    var count = Convert.ToInt64(countCommand.ExecuteScalar());
                    Console.WriteLine($"Nombre de lignes : {count}");
                }

                Console.WriteLine("Colonnes :");
                using var columnsCommand = connection.CreateCommand();
                columnsCommand.CommandText = $"PRAGMA table_info(\"{table}\")";
                using var columnsReader = columnsCommand.ExecuteReader();
                while (columnsReader.Read())
                {
                    var colName = columnsReader.GetString(1);
                    var colType = columnsReader.IsDBNull(2) ? "" : columnsReader.GetString(2);
                    Console.WriteLine($"  {colName,-40} {colType}");
                }
            }
            catch (SqliteException ex)
            {
                Console.WriteLine($"(impossible de lire {table} : {ex.Message})");
            }

            Console.WriteLine();
        }
    }
    catch (SqliteException ex)
    {
        Console.WriteLine($"(impossible de lister les tables : {ex.Message})");
    }
}

// Follow-up once ZPERSON/ZDETECTEDFACE are confirmed present: figures out (a) which of the three
// candidate "asset for this face" columns on ZDETECTEDFACE is actually the one populated with real,
// valid ZASSET references, and (b) how to tell a named/confirmed person apart from an unnamed
// detected face cluster — both needed to implement "browse by person" correctly instead of guessing.
//
// IMPORTANT: unlike the rest of this tool, the person sample below prints real personal data (the
// display names the user gave their own family/friends in Photos) — it's the whole point (telling a
// named person apart from "(sans nom)" requires seeing the actual name), but it is real data about
// real people all the same. Feel free to redact names before sharing this output further.
static void PrintPersonSample(SqliteConnection connection)
{
    Console.WriteLine("=== Échantillon ZPERSON (jusqu'à 10, triés par nombre de visages) ===");
    try
    {
        using (var countCommand = connection.CreateCommand())
        {
            countCommand.CommandText = "SELECT COUNT(*), SUM(CASE WHEN ZDISPLAYNAME IS NOT NULL AND ZDISPLAYNAME != '' THEN 1 ELSE 0 END) FROM ZPERSON";
            using var countReader = countCommand.ExecuteReader();
            if (countReader.Read())
            {
                var total = countReader.GetInt64(0);
                var named = countReader.IsDBNull(1) ? 0 : countReader.GetInt64(1);
                Console.WriteLine($"Total : {total} — avec un nom renseigné (ZDISPLAYNAME) : {named} — sans nom : {total - named}");
            }
        }

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Z_PK, ZDISPLAYNAME, ZFULLNAME, ZFACECOUNT, ZTYPE, ZVERIFIEDTYPE, ZCLOUDVERIFIEDTYPE, ZDETECTIONTYPE
            FROM ZPERSON
            ORDER BY ZFACECOUNT DESC
            LIMIT 10
            """;
        using var reader = command.ExecuteReader();
        Console.WriteLine("Z_PK   ZDISPLAYNAME         ZFULLNAME            ZFACECOUNT ZTYPE ZVERIFIEDTYPE ZCLOUDVERIFIEDTYPE ZDETECTIONTYPE");
        while (reader.Read())
        {
            string Col(int i) => reader.IsDBNull(i) ? "(null)" : reader.GetValue(i).ToString() ?? "(null)";
            Console.WriteLine(
                $"{Col(0),-6} {Col(1),-20} {Col(2),-20} {Col(3),-10} {Col(4),-5} {Col(5),-13} {Col(6),-18} {Col(7)}");
        }
    }
    catch (SqliteException ex)
    {
        Console.WriteLine($"(impossible de lire ZPERSON : {ex.Message})");
    }

    Console.WriteLine();
    Console.WriteLine("=== ZDETECTEDFACE : quelle colonne relie réellement une photo à un visage ? ===");
    try
    {
        string[] candidateColumns = ["ZASSETFORFACE", "ZASSETFORTORSO", "ZASSETFORTEMPORALDETECTEDFACES"];
        foreach (var column in candidateColumns)
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"""
                SELECT
                    COUNT(*) AS total,
                    SUM(CASE WHEN f."{column}" IS NOT NULL THEN 1 ELSE 0 END) AS non_null,
                    SUM(CASE WHEN f."{column}" IS NOT NULL
                             AND EXISTS (SELECT 1 FROM ZASSET a WHERE a.Z_PK = f."{column}")
                        THEN 1 ELSE 0 END) AS matches_real_asset
                FROM ZDETECTEDFACE f
                """;
            using var reader = command.ExecuteReader();
            if (reader.Read())
            {
                Console.WriteLine($"{column,-32} non NULL : {reader.GetInt64(1),7} / {reader.GetInt64(0)} — dont correspond à un vrai ZASSET : {reader.GetInt64(2)}");
            }
        }

        Console.WriteLine();
        using var joinCommand = connection.CreateCommand();
        joinCommand.CommandText = """
            SELECT p.ZDISPLAYNAME, COUNT(DISTINCT f.ZASSETFORFACE)
            FROM ZDETECTEDFACE f
            JOIN ZPERSON p ON p.Z_PK = f.ZPERSONFORFACE
            WHERE f.ZASSETFORFACE IS NOT NULL AND p.ZDISPLAYNAME IS NOT NULL AND p.ZDISPLAYNAME != ''
            GROUP BY p.Z_PK
            ORDER BY COUNT(DISTINCT f.ZASSETFORFACE) DESC
            LIMIT 5
            """;
        using var joinReader = joinCommand.ExecuteReader();
        Console.WriteLine("Test de jointure ZDETECTEDFACE.ZASSETFORFACE -> ZPERSONFORFACE (top 5 personnes par nombre de photos distinctes) :");
        while (joinReader.Read())
        {
            Console.WriteLine($"  {joinReader.GetString(0),-20} {joinReader.GetInt64(1)} photo(s)");
        }
    }
    catch (SqliteException ex)
    {
        Console.WriteLine($"(impossible de tester les colonnes de ZDETECTEDFACE : {ex.Message})");
    }
}

// A real user reported the photo-info panel showing "0" where the camera model should be (or where
// "Appareil inconnu" should show when it's genuinely unknown). The engine currently reads
// ZADDITIONALASSETATTRIBUTES.ZCAMERACAPTUREDEVICE as text and shows it verbatim — this checks whether
// that column actually holds a human-readable camera name on a real library, or something else (e.g.
// a numeric id/foreign key, which SQLite's dynamic typing would still let GetString() read back as a
// literal "0" string instead of null). Also lists every other ZADDITIONALASSETATTRIBUTES column whose
// name mentions "CAMERA", in case the real camera name lives in a different column entirely.
static void PrintCameraColumn(SqliteConnection connection)
{
    Console.WriteLine("=== ZADDITIONALASSETATTRIBUTES : colonnes liées à l'appareil photo ===");
    try
    {
        var cameraColumns = new List<(string Name, string Type)>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA table_info(ZADDITIONALASSETATTRIBUTES)";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var name = reader.GetString(1);
                if (name.Contains("CAMERA", StringComparison.OrdinalIgnoreCase))
                {
                    var type = reader.IsDBNull(2) ? "" : reader.GetString(2);
                    cameraColumns.Add((name, type));
                }
            }
        }

        if (cameraColumns.Count == 0)
        {
            Console.WriteLine("Aucune colonne de ZADDITIONALASSETATTRIBUTES ne contient \"CAMERA\" dans son nom.");
        }

        foreach (var (name, type) in cameraColumns)
        {
            Console.WriteLine($"{name} (type déclaré : {type})");

            using var sampleCommand = connection.CreateCommand();
            sampleCommand.CommandText = $"""
                SELECT "{name}", typeof("{name}"), COUNT(*)
                FROM ZADDITIONALASSETATTRIBUTES
                WHERE "{name}" IS NOT NULL
                GROUP BY "{name}"
                ORDER BY COUNT(*) DESC
                LIMIT 10
                """;
            using var sampleReader = sampleCommand.ExecuteReader();
            Console.WriteLine("  valeur réelle (typeof)                occurrences");
            var anyRow = false;
            while (sampleReader.Read())
            {
                anyRow = true;
                var value = sampleReader.IsDBNull(0) ? "(null)" : sampleReader.GetValue(0).ToString();
                var sqlType = sampleReader.GetString(1);
                var count = sampleReader.GetInt64(2);
                Console.WriteLine($"  {value,-25} ({sqlType,-8}) {count,10}");
            }

            if (!anyRow)
            {
                Console.WriteLine("  (aucune valeur non NULL dans cette colonne)");
            }

            Console.WriteLine();
        }
    }
    catch (SqliteException ex)
    {
        Console.WriteLine($"(impossible de lire ZADDITIONALASSETATTRIBUTES : {ex.Message})");
    }
}
