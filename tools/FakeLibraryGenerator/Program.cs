// Generates a *fake* .photoslibrary (fabricated SQLite rows + placeholder
// images) with the same on-disk layout as a real Photos 6+ library, so the
// PhotosEngine prototype can be developed and demonstrated without needing
// access to anyone's real photo library.
//
// This is dev tooling only — it is never part of the shipped Windows app.

using Claunia.PropertyList;
using Microsoft.Data.Sqlite;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

var outputPath = args.Length > 0 ? args[0] : Path.Combine(Directory.GetCurrentDirectory(), "TestLibrary.photoslibrary");
var count = args.Length > 1 ? int.Parse(args[1]) : 40;
// Stress-test mode (e.g. tens of thousands of items, to reproduce/verify fixes for the pagination
// bug found on a real ~1TB library): skips real HEIC conversion and per-item rendering, instead
// copying from a handful of pre-rendered placeholders, which is what makes generating that many
// items practical at all. Each asset still gets its own DB row/UUID/cache entry — only the pixel
// content is shared, which is irrelevant to what pagination/memory behavior this is meant to test.
var fastMode = args.Length > 2 && args[2] == "--fast";
var fastModeImageCache = new Dictionary<(bool isLandscape, bool isVideo), string>();

if (Directory.Exists(outputPath))
{
    Directory.Delete(outputPath, recursive: true);
}

var databaseDir = Path.Combine(outputPath, "database");
var originalsDir = Path.Combine(outputPath, "originals");
var derivativesDir = Path.Combine(outputPath, "resources", "derivatives", "masters");
Directory.CreateDirectory(databaseDir);
Directory.CreateDirectory(originalsDir);
Directory.CreateDirectory(derivativesDir);

var databasePath = Path.Combine(databaseDir, "Photos.sqlite");
using (var connection = new SqliteConnection($"Data Source={databasePath}"))
{
    connection.Open();
    CreateSchema(connection);
    InsertMetadata(connection);

    var random = new Random(Seed: 42);
    var startDate = new DateTimeOffset(2021, 3, 1, 9, 0, 0, TimeSpan.Zero);
    var uuids = new List<string>(count);

    // 3 real-world-distant clusters (each well over MainViewModel.LocationClusterRadiusKm apart) rather
    // than one single nearby offset — lets "Lieux"'s clustering/map/card grid be visually verified with
    // more than one group via HeadlessPreview.
    var locationClusters = new (double Lat, double Lng)[]
    {
        (48.8566, 2.3522),   // Paris
        (48.3904, -4.4861),  // Brest (Bretagne)
        (41.9192, 8.7386),   // Ajaccio (Corse)
    };

    for (var i = 0; i < count; i++)
    {
        var uuid = Guid.NewGuid().ToString("D").ToUpperInvariant();
        uuids.Add(uuid);
        var dateCreated = startDate.AddDays(i * 3.3).AddHours(random.Next(0, 12));
        var isVideo = i % 7 == 0;
        var isFavorite = i % 5 == 0;
        var isHeic = !isVideo && i % 4 != 0;
        var isLandscape = i % 3 != 0;
        var (width, height) = isLandscape ? (1600, 1200) : (1200, 1600);
        var extension = isVideo ? "mov" : (isHeic ? "heic" : "jpg");
        var fileName = $"IMG_{1000 + i}.{extension}";
        var directory = $"{dateCreated:yyyy}/{dateCreated:MM}";

        Directory.CreateDirectory(Path.Combine(originalsDir, directory));
        var originalPath = Path.Combine(originalsDir, directory, fileName);

        var thumbSubdir = Path.Combine(derivativesDir, uuid[..1]);
        Directory.CreateDirectory(thumbSubdir);
        var thumbPath = Path.Combine(thumbSubdir, $"{uuid}_4_5005_c.jpeg");

        if (fastMode)
        {
            var cacheKey = (isLandscape, isVideo);
            if (!fastModeImageCache.TryGetValue(cacheKey, out var templatePath))
            {
                templatePath = originalPath;
                RenderPlaceholderImage(templatePath, width, height, i, dateCreated, isVideo);
                fastModeImageCache[cacheKey] = templatePath;
            }
            else
            {
                File.Copy(templatePath, originalPath);
            }

            File.Copy(templatePath, thumbPath);
        }
        else
        {
            RenderPlaceholderImageAsFinalFormat(originalPath, width, height, i, dateCreated, isVideo, isHeic);
            RenderPlaceholderImage(thumbPath, 300, isLandscape ? 225 : 400, i, dateCreated, isVideo);
        }

        var hasGps = i % 6 == 0;
        var cameraModel = isVideo ? null : (i % 2 == 0 ? "iPhone 13 Pro back triple camera 5.7mm f/1.5" : "iPhone 13 Pro front camera 2.57mm f/2.2");
        var location = hasGps ? Jitter(locationClusters[(i / 6) % locationClusters.Length], random) : ((double, double)?)null;

        InsertAsset(connection, uuid, fileName, directory, dateCreated, isFavorite, isVideo, width, height, cameraModel, location, orientation: 1);
    }

    InsertAlbums(connection, random, uuids);
}

Console.WriteLine($"Photothèque factice générée : {outputPath} ({count} éléments)");

static (double Latitude, double Longitude) Jitter((double Lat, double Lng) center, Random random) =>
    (center.Lat + ((random.NextDouble() * 0.05) - 0.025), center.Lng + ((random.NextDouble() * 0.05) - 0.025));

static void CreateSchema(SqliteConnection connection)
{
    using var command = connection.CreateCommand();
    command.CommandText = """
        CREATE TABLE Z_METADATA (Z_VERSION INTEGER, Z_PLIST BLOB);
        CREATE TABLE ZASSET (
            Z_PK INTEGER PRIMARY KEY,
            ZUUID TEXT,
            ZFILENAME TEXT,
            ZDIRECTORY TEXT,
            ZDATECREATED REAL,
            ZFAVORITE INTEGER,
            ZHIDDEN INTEGER,
            ZTRASHEDSTATE INTEGER,
            ZKIND INTEGER,
            ZWIDTH INTEGER,
            ZHEIGHT INTEGER,
            ZLATITUDE REAL,
            ZLONGITUDE REAL,
            ZORIENTATION INTEGER
        );
        CREATE TABLE ZADDITIONALASSETATTRIBUTES (
            Z_PK INTEGER PRIMARY KEY,
            ZASSET INTEGER,
            ZCAMERACAPTUREDEVICE TEXT
        );
        CREATE TABLE ZGENERICALBUM (
            Z_PK INTEGER PRIMARY KEY,
            ZUUID TEXT,
            ZTITLE TEXT,
            ZKIND INTEGER,
            ZPARENTFOLDER INTEGER,
            ZTRASHEDSTATE INTEGER
        );
        CREATE TABLE Z_28ASSETS (
            Z_3ASSETS INTEGER,
            Z_28ALBUMS INTEGER
        );
        """;
    command.ExecuteNonQuery();
}

static void InsertAlbums(SqliteConnection connection, Random random, IReadOnlyList<string> assetUuids)
{
    const int AlbumKind = 2;
    const int FolderKind = 4000;

    long InsertAlbum(string title, bool isFolder, long? parentPk)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ZGENERICALBUM (ZUUID, ZTITLE, ZKIND, ZPARENTFOLDER, ZTRASHEDSTATE)
            VALUES (@uuid, @title, @kind, @parentPk, 0)
            """;
        command.Parameters.AddWithValue("@uuid", Guid.NewGuid().ToString("D").ToUpperInvariant());
        command.Parameters.AddWithValue("@title", title);
        command.Parameters.AddWithValue("@kind", isFolder ? FolderKind : AlbumKind);
        command.Parameters.AddWithValue("@parentPk", (object?)parentPk ?? DBNull.Value);
        command.ExecuteNonQuery();

        using var pkCommand = connection.CreateCommand();
        pkCommand.CommandText = "SELECT last_insert_rowid()";
        return (long)pkCommand.ExecuteScalar()!;
    }

    void AddMembers(long assetPk, long albumPk)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO Z_28ASSETS (Z_3ASSETS, Z_28ALBUMS) VALUES (@assetPk, @albumPk)";
        command.Parameters.AddWithValue("@assetPk", assetPk);
        command.Parameters.AddWithValue("@albumPk", albumPk);
        command.ExecuteNonQuery();
    }

    long AssetPk(string uuid)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Z_PK FROM ZASSET WHERE ZUUID = @uuid";
        command.Parameters.AddWithValue("@uuid", uuid);
        return (long)command.ExecuteScalar()!;
    }

    void FillAlbum(string title, long? parentPk, int memberCount)
    {
        var albumPk = InsertAlbum(title, isFolder: false, parentPk);
        foreach (var uuid in assetUuids.OrderBy(_ => random.Next()).Take(memberCount))
        {
            AddMembers(AssetPk(uuid), albumPk);
        }
    }

    var voyagesFolderPk = InsertAlbum("Voyages", isFolder: true, parentPk: null);
    FillAlbum("Italie 2023", voyagesFolderPk, memberCount: 6);
    FillAlbum("Plage", voyagesFolderPk, memberCount: 4);
    FillAlbum("Famille", parentPk: null, memberCount: 8);
    FillAlbum("Anniversaires", parentPk: null, memberCount: 3);

    // The user's real vacation-folder convention (see MainViewModel.BuildNavigationItems' remarks,
    // changed on 2026-11-14 to this simpler shape): a year folder containing one album per vacation
    // directly, named after it — no vacation sub-folder, no "Toutes (<nom>)" album. These become
    // MainViewModel.VacationYearGroups' cards ("Souvenirs" in the left nav), unlike the folders above.
    var year2023Pk = InsertAlbum("2023", isFolder: true, parentPk: null);
    FillAlbum("Bretagne", year2023Pk, memberCount: 5);
    FillAlbum("Italie", year2023Pk, memberCount: 6);

    var year2021Pk = InsertAlbum("2021", isFolder: true, parentPk: null);
    FillAlbum("Corse", year2021Pk, memberCount: 4);
}

static void InsertMetadata(SqliteConnection connection)
{
    var plist = new NSDictionary { ["PLModelVersion"] = new NSNumber(17120) }; // macOS 14 (Sonoma) range
    using var memoryStream = new MemoryStream();
    BinaryPropertyListWriter.Write(memoryStream, plist);

    using var command = connection.CreateCommand();
    command.CommandText = "INSERT INTO Z_METADATA (Z_VERSION, Z_PLIST) VALUES (1, @plist)";
    command.Parameters.AddWithValue("@plist", memoryStream.ToArray());
    command.ExecuteNonQuery();
}

static void InsertAsset(
    SqliteConnection connection, string uuid, string fileName, string directory,
    DateTimeOffset dateCreated, bool isFavorite, bool isVideo, int width, int height,
    string? cameraModel, (double Latitude, double Longitude)? location, int orientation)
{
    var coreDataEpoch = new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);
    var coreDataSeconds = (dateCreated - coreDataEpoch).TotalSeconds;

    using var command = connection.CreateCommand();
    command.CommandText = """
        INSERT INTO ZASSET
            (ZUUID, ZFILENAME, ZDIRECTORY, ZDATECREATED, ZFAVORITE, ZHIDDEN, ZTRASHEDSTATE, ZKIND, ZWIDTH, ZHEIGHT, ZLATITUDE, ZLONGITUDE, ZORIENTATION)
        VALUES
            (@uuid, @fileName, @directory, @dateCreated, @favorite, 0, 0, @kind, @width, @height, @latitude, @longitude, @orientation)
        """;
    command.Parameters.AddWithValue("@uuid", uuid);
    command.Parameters.AddWithValue("@fileName", fileName);
    command.Parameters.AddWithValue("@directory", directory);
    command.Parameters.AddWithValue("@dateCreated", coreDataSeconds);
    command.Parameters.AddWithValue("@favorite", isFavorite ? 1 : 0);
    command.Parameters.AddWithValue("@kind", isVideo ? 1 : 0);
    command.Parameters.AddWithValue("@width", width);
    command.Parameters.AddWithValue("@height", height);
    command.Parameters.AddWithValue("@latitude", location?.Latitude ?? -180.0);
    command.Parameters.AddWithValue("@longitude", location?.Longitude ?? -180.0);
    command.Parameters.AddWithValue("@orientation", orientation);
    command.ExecuteNonQuery();

    if (cameraModel is not null)
    {
        using var attrCommand = connection.CreateCommand();
        attrCommand.CommandText = "INSERT INTO ZADDITIONALASSETATTRIBUTES (ZASSET, ZCAMERACAPTUREDEVICE) VALUES (last_insert_rowid(), @cameraModel)";
        attrCommand.Parameters.AddWithValue("@cameraModel", cameraModel);
        attrCommand.ExecuteNonQuery();
    }
}

/// <summary>
/// Renders the placeholder image, then — for a HEIC-named asset, on macOS —
/// re-encodes it as a genuine HEIC file via the system's `sips` tool, so the
/// real <see cref="PhotosEngine.HeicDecoder"/> has real HEIC bytes to decode
/// rather than a JPEG wearing a .heic extension. Falls back to leaving a
/// mislabeled JPEG (with a one-time warning) when `sips` isn't available
/// (any non-macOS dev machine); this generator is dev tooling only, never
/// shipped, so that degraded fallback is acceptable there.
/// </summary>
static void RenderPlaceholderImageAsFinalFormat(
    string finalPath, int width, int height, int index, DateTimeOffset date, bool isVideo, bool isHeic)
{
    if (!isHeic)
    {
        RenderPlaceholderImage(finalPath, width, height, index, date, isVideo);
        return;
    }

    var tempJpegPath = finalPath + ".tmp.jpg";
    RenderPlaceholderImage(tempJpegPath, width, height, index, date, isVideo);

    if (!OperatingSystem.IsMacOS())
    {
        Console.Error.WriteLine("Avertissement : pas sur macOS, impossible d'encoder de vrais fichiers HEIC (sips absent) ; les fichiers .heic seront en réalité des JPEG.");
        File.Move(tempJpegPath, finalPath, overwrite: true);
        return;
    }

    var psi = new System.Diagnostics.ProcessStartInfo("sips", ["-s", "format", "heic", tempJpegPath, "--out", finalPath])
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    using var process = System.Diagnostics.Process.Start(psi)!;
    process.WaitForExit();
    File.Delete(tempJpegPath);

    if (process.ExitCode != 0 || !File.Exists(finalPath))
    {
        throw new InvalidOperationException($"sips a échoué à encoder {finalPath} en HEIC (code {process.ExitCode}).");
    }
}

static void RenderPlaceholderImage(string path, int width, int height, int index, DateTimeOffset date, bool isVideo)
{
    // Stand-in for a real HEIC/JPEG/MOV poster frame: decoding real camera
    // formats is explicitly out of scope for the prototype (step 4 of the
    // project). A plain drawn JPEG is enough to prove the grid/thumbnail
    // pipeline end to end.
    var hue = (index * 47) % 360;
    var color = ColorFromHue(hue);

    using var image = new Image<Rgba32>(width, height, color.ToPixel<Rgba32>());
    var font = SystemFonts.CreateFont(SystemFonts.Families.First().Name, size: Math.Min(width, height) / 10f);
    var label = isVideo ? $"VIDEO {index}" : $"PHOTO {index}";
    var textOptions = new RichTextOptions(font) { Origin = new PointF(width * 0.08f, height * 0.08f) };

    image.Mutate(ctx => ctx.Paint(canvas =>
        canvas.DrawText(textOptions, $"{label}\n{date:yyyy-MM-dd}", Brushes.Solid(Color.White), pen: null)));

    image.SaveAsJpeg(path);
}

static Color ColorFromHue(int hue)
{
    // Simple HSV(hue, 0.55, 0.55) -> RGB, no external dependency needed.
    var c = 0.55 * 0.55;
    var x = c * (1 - Math.Abs((hue / 60.0 % 2) - 1));
    var m = 0.55 - c;
    var (r, g, b) = hue switch
    {
        < 60 => (c, x, 0.0),
        < 120 => (x, c, 0.0),
        < 180 => (0.0, c, x),
        < 240 => (0.0, x, c),
        < 300 => (x, 0.0, c),
        _ => (c, 0.0, x),
    };
    return Color.FromPixel(new Rgba32((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255)));
}
