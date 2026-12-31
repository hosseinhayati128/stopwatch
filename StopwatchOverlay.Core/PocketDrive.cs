using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StopwatchOverlay.Habitica;

namespace StopwatchOverlay;

internal sealed class PocketDrive
{
    internal const string Scope = "https://www.googleapis.com/auth/drive.appdata";
    private const string Slot = "8aa985f9-cbe9-49ee-a0ca-235974221ac7";
    private static readonly string DirectoryPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PocketTasks", "OAuth");
    private static readonly HabiticaSecretStore Store = new(DirectoryPath);
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
    private sealed record Session(string Refresh, string Account, Guid? Selected);
    internal sealed record Profile(Guid Id, string Name, string File="")
    {
        public override string ToString() => Name;
    }

    private Session? session;
    private string? access;
    private DateTimeOffset expires;
    internal string? AccountName { get; private set; }
    internal Guid? Selected => session?.Selected;
    internal bool Saved => Store.Read(Slot) != null;

    internal void Forget()
    {
        Store.Delete(Slot);
        session = null;
        access = AccountName = null;
    }

    internal void Select(Profile profile)
    {
        session = session! with { Selected = profile.Id };
        Store.Write(Slot, JsonSerializer.Serialize(session));
    }

    private static string RandomKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    internal static string Challenge(string verifier) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+','-').Replace('/','_');

    internal static string? Callback(Uri url, string state)
    {
        var query = System.Web.HttpUtility.ParseQueryString(url.Query);
        return url.AbsolutePath == "/" && query["state"] == state && query["error"] == null ? query["code"] : null;
    }

    private static async Task Authorize(Dictionary<string,string> form, CancellationToken ct)
    {
        using var listener = new HttpListener();
        string redirect;
        for (int attempt = 0; ; attempt++)
        {
            redirect = $"http://127.0.0.1:{RandomNumberGenerator.GetInt32(49152,65536)}/";
            listener.Prefixes.Clear();
            listener.Prefixes.Add(redirect);
            try { listener.Start(); break; }
            catch (HttpListenerException) when (attempt < 4) { }
        }
        string state = RandomKey(), verifier = RandomKey();
        using var query = new FormUrlEncodedContent(new Dictionary<string,string> {
            ["client_id"] = form["client_id"], ["redirect_uri"] = redirect, ["response_type"] = "code",
            ["access_type"] = "offline", ["scope"] = Scope, ["prompt"] = "select_account consent",
            ["state"] = state, ["code_challenge"] = Challenge(verifier), ["code_challenge_method"] = "S256"
        });
        Process.Start(new ProcessStartInfo("https://accounts.google.com/o/oauth2/v2/auth?" + await query.ReadAsStringAsync(ct)) { UseShellExecute = true });
        var context = await listener.GetContextAsync().WaitAsync(ct);
        using var response = context.Response;
        var code = Callback(context.Request.Url!, state);
        response.ContentType = "text/plain";
        response.Headers["Cache-Control"] = "no-store";
        response.Close(Encoding.UTF8.GetBytes(code == null ? "Sign-in cancelled." : "Return to Pocket Tasks to check sign-in."), false);
        form["code"] = code ?? throw new OperationCanceledException();
        form["grant_type"] = "authorization_code";
        form["redirect_uri"] = redirect;
        form["code_verifier"] = verifier;
    }

    internal async Task Connect(bool interactive, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (!interactive && access != null && expires > DateTimeOffset.UtcNow) return;
        var config = JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(Path.Combine(DirectoryPath,"windows.json"),ct)).GetProperty("installed");
        var form = new Dictionary<string,string> {
            ["client_id"] = config.GetProperty("client_id").GetString()!,
            ["client_secret"] = config.GetProperty("client_secret").GetString()!
        };
        var prior = Store.Read(Slot) is string saved ? JsonSerializer.Deserialize<Session>(saved) : null;
        if (interactive) await Authorize(form, ct);
        else
        {
            form["grant_type"] = "refresh_token";
            form["refresh_token"] = prior?.Refresh ?? throw new InvalidOperationException();
        }
        using var content = new FormUrlEncodedContent(form);
        using var result = await Client.PostAsync("https://oauth2.googleapis.com/token", content, ct);
        result.EnsureSuccessStatusCode();
        var token = await result.Content.ReadFromJsonAsync<JsonElement>(ct);
        var bearer = token.GetProperty("access_token").GetString()!;
        var refresh = interactive ? token.GetProperty("refresh_token").GetString()! : prior!.Refresh;
        var about = await Send(bearer, "about?fields=user(permissionId,emailAddress)", null, ct);
        var user = about.GetProperty("user");
        string account = user.GetProperty("permissionId").GetString() ?? throw new InvalidDataException();
        if (!interactive && prior!.Account != account) throw new InvalidDataException();
        AccountName = user.GetProperty("emailAddress").GetString();
        session = new(refresh, account, prior?.Account == account ? prior.Selected : null);
        if (interactive) Store.Write(Slot, JsonSerializer.Serialize(session));
        access = bearer;
        expires = DateTimeOffset.UtcNow.AddSeconds(token.GetProperty("expires_in").GetInt32() - 90);
    }

    private static async Task<JsonElement> Send(string bearer, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, "https://www.googleapis.com/drive/v3/" + path);
        request.Headers.Authorization = new("Bearer", bearer);
        if (body != null) request.Content = JsonContent.Create(body);
        using var response = await Client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    internal static string Validate(string input, IEnumerable<Profile> profiles)
    {
        string name = input.Trim().Normalize();
        if (name.Length is < 1 or > 40 || name.Any(char.IsControl))
            throw new ArgumentException("Use 1–40 characters.");
        if (profiles.Any(p => name.Equals(p.Name.Normalize(), StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("That profile name is already in use.");
        return name;
    }

    internal async Task<List<Profile>> Profiles(string? create, CancellationToken ct)
    {
        await Connect(false, ct);
        List<Profile> profiles = [];
        string? page = null;
        do
        {
            var result = await Send(access!, "files?spaces=appDataFolder&fields=nextPageToken,files(id,name,appProperties)&q=" +
                Uri.EscapeDataString("trashed = false and appProperties has { key='kind' and value='pocket-profile-v1' }") +
                (page == null ? "" : "&pageToken=" + Uri.EscapeDataString(page)), null, ct);
            foreach (var file in result.GetProperty("files").EnumerateArray())
                profiles.Add(new(file.GetProperty("appProperties").GetProperty("profileId").GetGuid(), file.GetProperty("name").GetString()!,file.GetProperty("id").GetString()!));
            page = result.TryGetProperty("nextPageToken", out var next) ? next.GetString() : null;
        } while (page != null);
        if (create != null)
        {
            var profile = new Profile(Guid.NewGuid(), Validate(create, profiles));
            var created=await Send(access!, "files?fields=id", new { name = profile.Name, parents = new[]{"appDataFolder"},
                appProperties = new { kind = "pocket-profile-v1", profileId = profile.Id } }, ct);
            profile=profile with {File=created.GetProperty("id").GetString()!};
            profiles.Add(profile);
            Select(profile);
        }
        return profiles.OrderBy(p => p.Name).ToList();
    }
    internal sealed record Plan(PocketSync Sync, Profile Profile, string Tag, PocketList Remote, PocketList Merged)
    {
        public string Summary => $"{Profile.Name} · Windows {Sync.Local.tasks.Count} · Drive {Remote.tasks.Count} · Result {Merged.tasks.Count}. " +
            $"Removed from Windows {Sync.Local.tasks.Keys.Except(Merged.tasks.Keys).Count()}, from Drive {Remote.tasks.Keys.Except(Merged.tasks.Keys).Count()}." +
            (Sync.First ? " First sync keeps distinct tasks even when names match." : "");
    }

    private async Task<HttpResponseMessage> Request(string file,string query,CancellationToken ct,Plan? plan=null)
    {
        await Connect(false,ct);
        string url="https://www.googleapis.com/"+(plan==null ? "" : "upload/")+"drive/v2/files/"+Uri.EscapeDataString(file)+"?"+query;
        using var req=new HttpRequestMessage(plan==null ? HttpMethod.Get : HttpMethod.Put,url);
        req.Headers.Authorization=new("Bearer",access);
        if(plan!=null)
        {
            req.Headers.IfMatch.ParseAdd(plan.Tag);
            req.Content=JsonContent.Create(plan.Merged);
        }
        var response=await Client.SendAsync(req,ct);
        if(response.StatusCode==HttpStatusCode.PreconditionFailed) { response.Dispose(); throw new SyncConflict("Drive changed. Preview again."); }
        return response.EnsureSuccessStatusCode();
    }

    private async Task<(string Tag,long Size)> Metadata(Profile profile,CancellationToken ct)
    {
        using var response=await Request(profile.File,"fields=etag,fileSize,labels(trashed)",ct);
        var info=await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if(info.GetProperty("labels").GetProperty("trashed").GetBoolean()) throw new InvalidDataException();
        return (info.GetProperty("etag").GetString()!,long.Parse(info.GetProperty("fileSize").GetString()!));
    }

    internal static string StatePath(string folder)
    {
        string name=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).ToUpperInvariant())));
        return Path.Combine(DirectoryPath,name+".sync");
    }

    private string? lastTag;
    internal async Task Automatic(Profile profile,string folder,CancellationToken ct)
    {
        await Connect(false,ct);
        var sync=new PocketSync(folder,StatePath(folder),session!.Account,profile.Id);
        if(sync.First || profile.Id!=Selected) throw new SyncConflict("Preview and confirm the first sync.");
        var meta=await Metadata(profile,ct);
        if(meta.Size==0) throw new SyncConflict("Drive snapshot is missing. Sync paused.");
        if(lastTag==meta.Tag && sync.Base.Same(sync.Local)) return;
        var plan=await Prepare(profile,sync,meta.Tag,meta.Size,ct,true);
        ct.ThrowIfCancellationRequested();
        if(!sync.Base.Same(plan.Merged) || !sync.Local.Same(plan.Merged) || !plan.Remote.Same(plan.Merged))
            await Commit(plan,ct);
        lastTag=plan.Remote.Same(plan.Merged) ? meta.Tag : null;
    }

    internal async Task<Plan> Preview(Profile profile,string folder,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder)) throw new SyncConflict("Select a local notes folder first.");
        var (tag,size)=await Metadata(profile,ct);
        var sync=new PocketSync(folder,StatePath(folder),session!.Account,profile.Id);
        return await Prepare(profile,sync,tag,size,ct,false);
    }

    private async Task<Plan> Prepare(Profile profile,PocketSync sync,string tag,long size,CancellationToken ct,bool automatic)
    {
        var remote=PocketList.Empty(profile.Id);
        if(size>0)
        {
            using var response=await Request(profile.File,"alt=media",ct);
            remote=await response.Content.ReadFromJsonAsync<PocketList>(ct) ?? throw new InvalidDataException();
        }
        else if(!sync.First) throw new SyncConflict("Drive snapshot is missing. Sync paused.");
        var merged=PocketList.Merge(sync.Base,sync.Local,remote);
        if(automatic && sync.Base.tasks.Count>0 && (remote.tasks.Count==0 || merged.tasks.Count==0))
            throw new SyncConflict("An empty list requires manual review.");
        if(!automatic || !sync.Base.Same(merged) || !sync.Local.Same(merged) || !remote.Same(merged))
            await Task.Run(()=>sync.Stage(merged),ct);
        return new(sync,profile,tag,remote,merged);
    }

    internal async Task Commit(Plan plan,CancellationToken ct)
    {
        plan.Sync.Check();
        if(!plan.Remote.Same(plan.Merged) || plan.Sync.First && plan.Remote.tasks.Count==0)
        {
            using var response=await Request(plan.Profile.File,"uploadType=media&fields=id",ct,plan);
        }
        else if((await Metadata(plan.Profile,ct)).Tag!=plan.Tag) throw new SyncConflict("Drive changed. Preview again.");
        ct.ThrowIfCancellationRequested();
        plan.Sync.Apply();
    }
}
