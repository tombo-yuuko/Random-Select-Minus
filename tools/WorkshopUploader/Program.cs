using System.Text.Json;
using Steamworks;

// Publishes Random Select Minus to the Steam Workshop through the running Steam client.
//
//   dotnet run --project tools/WorkshopUploader -- [--visibility private|friends|unlisted|public]
//                                                  [--note "change note"] [--dry-run]
//
// First run creates the Workshop item and saves its id to workshop/published_id.txt (commit that
// file). Later runs update the same item. Title and version come from RandomSelectMinus.json, the
// description from workshop/description.txt, the thumbnail from workshop/preview.png (or .jpg).
// Visibility is only changed when --visibility is given (new items default to private).

const uint AppId = 2868840; // Slay the Spire 2
const long MaxPreviewBytes = 1024 * 1024;

string? visibilityArg = null;
string? note = null;
bool dryRun = false;
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--visibility": visibilityArg = args[++i]; break;
        case "--note": note = args[++i]; break;
        case "--dry-run": dryRun = true; break;
        default: return Fail($"Unknown argument '{args[i]}'.");
    }
}

ERemoteStoragePublishedFileVisibility? visibility = visibilityArg?.ToLowerInvariant() switch
{
    null => null,
    "private" => ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPrivate,
    "friends" => ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityFriendsOnly,
    "unlisted" => ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityUnlisted,
    "public" => ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPublic,
    _ => (ERemoteStoragePublishedFileVisibility)(-1),
};
if ((int?)visibility == -1)
{
    return Fail($"--visibility must be private, friends, unlisted or public (got '{visibilityArg}').");
}

// ---- Gather everything from the repo before touching Steam -------------------------------------

string repo = FindRepoRoot();
string workshopDir = Path.Combine(repo, "workshop");
string manifestPath = Path.Combine(repo, "RandomSelectMinus.json");
string dllPath = Path.Combine(repo, "bin", "Release", "net9.0", "RandomSelectMinus.dll");
string idPath = Path.Combine(workshopDir, "published_id.txt");
string descriptionPath = Path.Combine(workshopDir, "description.txt");

using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
string modId = manifest.RootElement.GetProperty("id").GetString()!;
string title = manifest.RootElement.GetProperty("name").GetString()!;
string version = manifest.RootElement.GetProperty("version").GetString()!;
note ??= $"Version {version}";

if (!File.Exists(dllPath))
{
    return Fail($"Build output not found: {dllPath}\nRun 'dotnet build -c Release' in the repo root first.");
}
DateTime dllTime = File.GetLastWriteTimeUtc(dllPath);
var newerSources = Directory.GetFiles(repo, "*.cs", SearchOption.TopDirectoryOnly)
    .Append(manifestPath)
    .Where(f => File.GetLastWriteTimeUtc(f) > dllTime)
    .Select(Path.GetFileName)
    .ToList();
if (newerSources.Count > 0)
{
    return Fail($"The DLL is older than: {string.Join(", ", newerSources)}.\nRun 'dotnet build -c Release' first.");
}

string? preview = new[] { "preview.png", "preview.jpg", "preview.jpeg" }
    .Select(n => Path.Combine(workshopDir, n))
    .FirstOrDefault(File.Exists);
if (preview != null && new FileInfo(preview).Length > MaxPreviewBytes)
{
    return Fail($"{preview} is {new FileInfo(preview).Length / 1024} KB; Steam's limit is 1024 KB.");
}

string? description = File.Exists(descriptionPath) ? File.ReadAllText(descriptionPath).Trim() : null;
ulong? existingId = File.Exists(idPath) && ulong.TryParse(File.ReadAllText(idPath).Trim(), out ulong parsed) ? parsed : null;
if (existingId == null && preview == null && !dryRun)
{
    return Fail($"A new Workshop item needs a thumbnail: add {Path.Combine(workshopDir, "preview.png")} (square, under 1 MB).");
}

// Stage exactly what players should receive: the DLL and the manifest, in a folder named after the
// mod. Nothing else - the game reads every .json in a mod folder as a manifest.
string staging = Path.Combine(repo, "workshop", ".staging");
string content = Path.Combine(staging, modId);
if (Directory.Exists(staging))
{
    Directory.Delete(staging, recursive: true);
}
Directory.CreateDirectory(content);
File.Copy(dllPath, Path.Combine(content, Path.GetFileName(dllPath)));
File.Copy(manifestPath, Path.Combine(content, Path.GetFileName(manifestPath)));

Console.WriteLine($"Item:        {(existingId is { } id ? id.ToString() : "(new - will be created)")}");
Console.WriteLine($"Title:       {title}");
Console.WriteLine($"Version:     {version}");
Console.WriteLine($"Content:     {content}");
Console.WriteLine($"             {string.Join(", ", Directory.GetFiles(content).Select(Path.GetFileName))}");
Console.WriteLine($"Preview:     {preview ?? "(none - existing preview kept)"}");
Console.WriteLine($"Description: {(description != null ? $"{description.Length} chars from description.txt" : "(none - existing description kept)")}");
Console.WriteLine($"Visibility:  {visibilityArg ?? (existingId == null ? "private (default for new items)" : "unchanged")}");
Console.WriteLine($"Change note: {note}");

if (dryRun)
{
    Console.WriteLine("\nDry run: nothing sent to Steam.");
    return 0;
}

// ---- Steam ---------------------------------------------------------------------------------------

// Tell the Steam API which game we are, without needing a steam_appid.txt.
Environment.SetEnvironmentVariable("SteamAppId", AppId.ToString());
Environment.SetEnvironmentVariable("SteamGameId", AppId.ToString());
if (SteamAPI.InitEx(out string initError) != ESteamAPIInitResult.k_ESteamAPIInitResult_OK)
{
    return Fail($"Couldn't connect to Steam: {initError}\nMake sure Steam is running and signed in to the account that owns Slay the Spire 2.");
}

try
{
    Console.WriteLine($"\nSigned in to Steam as {SteamFriends.GetPersonaName()}.");
    var appId = new AppId_t(AppId);
    bool needsLegalAgreement = false;

    PublishedFileId_t fileId;
    if (existingId is { } known)
    {
        fileId = new PublishedFileId_t(known);
    }
    else
    {
        Console.WriteLine("Creating Workshop item...");
        CreateItemResult_t created = Await<CreateItemResult_t>(SteamUGC.CreateItem(appId, EWorkshopFileType.k_EWorkshopFileTypeCommunity));
        if (created.m_eResult != EResult.k_EResultOK)
        {
            return Fail($"CreateItem failed: {created.m_eResult}");
        }
        fileId = created.m_nPublishedFileId;
        needsLegalAgreement |= created.m_bUserNeedsToAcceptWorkshopLegalAgreement;
        File.WriteAllText(idPath, fileId.m_PublishedFileId + Environment.NewLine);
        Console.WriteLine($"Created item {fileId.m_PublishedFileId} (saved to workshop/published_id.txt - commit it).");
        visibility ??= ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPrivate;
    }

    UGCUpdateHandle_t update = SteamUGC.StartItemUpdate(appId, fileId);
    Check(SteamUGC.SetItemUpdateLanguage(update, "english"), "language");
    Check(SteamUGC.SetItemTitle(update, title), "title");
    Check(SteamUGC.SetItemContent(update, content), "content folder");
    if (description != null)
    {
        Check(SteamUGC.SetItemDescription(update, description), "description");
    }
    if (preview != null)
    {
        Check(SteamUGC.SetItemPreview(update, preview), "preview image");
    }
    if (visibility is { } v)
    {
        Check(SteamUGC.SetItemVisibility(update, v), "visibility");
    }

    Console.WriteLine("Uploading...");
    SubmitItemUpdateResult_t submitted = Await<SubmitItemUpdateResult_t>(SteamUGC.SubmitItemUpdate(update, note), () =>
    {
        EItemUpdateStatus status = SteamUGC.GetItemUpdateProgress(update, out ulong done, out ulong total);
        string pct = total > 0 ? $" {done * 100 / total}%" : "";
        Console.Write($"\r  {status.ToString().Replace("k_EItemUpdateStatus", "")}{pct}          ");
    });
    Console.WriteLine();
    needsLegalAgreement |= submitted.m_bUserNeedsToAcceptWorkshopLegalAgreement;

    if (submitted.m_eResult != EResult.k_EResultOK)
    {
        return Fail($"Upload failed: {submitted.m_eResult}");
    }

    string url = $"https://steamcommunity.com/sharedfiles/filedetails/?id={fileId.m_PublishedFileId}";
    Console.WriteLine($"Done. {url}");
    if (needsLegalAgreement)
    {
        Console.WriteLine("\nSteam says this account still needs to accept the Workshop legal agreement.");
        Console.WriteLine("Open the item page above and accept it; the item stays hidden until you do.");
    }
    return 0;
}
finally
{
    SteamAPI.Shutdown();
}

// ---- Helpers ------------------------------------------------------------------------------------

static T Await<T>(SteamAPICall_t call, Action? onTick = null)
{
    bool done = false;
    bool ioFailure = false;
    T result = default!;
    using var callResult = CallResult<T>.Create((r, failed) => { result = r; ioFailure = failed; done = true; });
    callResult.Set(call);
    var lastTick = DateTime.MinValue;
    while (!done)
    {
        SteamAPI.RunCallbacks();
        if (onTick != null && DateTime.UtcNow - lastTick > TimeSpan.FromMilliseconds(250))
        {
            onTick();
            lastTick = DateTime.UtcNow;
        }
        Thread.Sleep(50);
    }
    if (ioFailure)
    {
        throw new IOException($"Steam reported an I/O failure waiting for {typeof(T).Name}.");
    }
    return result;
}

static void Check(bool ok, string what)
{
    if (!ok)
    {
        throw new InvalidOperationException($"Steam rejected the {what}.");
    }
}

static string FindRepoRoot()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
    {
        if (File.Exists(Path.Combine(dir.FullName, "RandomSelectMinus.json")) &&
            File.Exists(Path.Combine(dir.FullName, "RandomSelectMinus.csproj")))
        {
            return dir.FullName;
        }
    }
    throw new DirectoryNotFoundException("Couldn't find the repo root (RandomSelectMinus.json) above the uploader.");
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}
