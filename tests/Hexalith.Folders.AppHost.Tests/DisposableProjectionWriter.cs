using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

using Microsoft.IdentityModel.JsonWebTokens;

namespace Hexalith.Folders.AppHost.Tests;

/// <summary>One-way maintenance for a newly allocated, empty fixture store before tenant startup.</summary>
internal sealed class DisposableProjectionWriter
{
    private const string Marker = "projection-delivery-writer-protocol";
    private readonly string _container;
    private readonly string _backup;
    private readonly string _reference;
    private readonly string _commit;

    private DisposableProjectionWriter(string container, string backup, string reference, string commit)
        => (_container, _backup, _reference, _commit) = (container, backup, reference, commit);

    /// <summary>Runs before building the AppHost. Existing stores and unversioned writers are ineligible.</summary>
    internal static async Task<DisposableProjectionWriter> PrepareAsync(string container, string directory, CancellationToken token)
    {
        string? commit = Environment.GetEnvironmentVariable("HEXALITH_FOLDERS_DISPOSABLE_WRITER_COMMIT");
        if (commit is not { Length: 40 } || !commit.All(char.IsAsciiHexDigitLower))
            throw new InvalidOperationException("The disposable writer requires the exact approved EventStore commit.");
        string owner = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../references/Hexalith.EventStore"));
        if (await FolderDurabilityProcess.RunAsync("git", "-C", owner, "rev-parse", "HEAD").ConfigureAwait(false) != commit
            || await FolderDurabilityProcess.RunAsync("git", "-C", owner, "status", "--porcelain", "--", "src").ConfigureAwait(false) != string.Empty)
            throw new InvalidOperationException("The selected EventStore source must match the clean approved revision.");
        string server = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../src/Hexalith.Folders.EventStore/bin/Debug/net11.0/Hexalith.EventStore.Server.dll"));
        if (FileVersionInfo.GetVersionInfo(server).ProductVersion?.Split('+').Last() != commit)
            throw new InvalidOperationException("The running configuration does not match the approved writer revision.");

        string version = await FolderDurabilityProcess.RunAsync("docker", "exec", container, "redis-server", "--version").ConfigureAwait(false);
        string provider = version.Split(' ').Single(part => part.StartsWith("v=", StringComparison.Ordinal))[2..];
        if (!Version.TryParse(provider, out Version? redis) || redis.Major != 7
            || await RedisAsync(container, "DBSIZE").ConfigureAwait(false) != "0"
            || await RedisAsync(container, "SAVE").ConfigureAwait(false) != "OK")
            throw new InvalidOperationException("A fresh empty Redis store is required before starting any writer.");
        string backup = Path.Combine(directory, "before-writer.rdb");
        _ = await FolderDurabilityProcess.RunAsync("docker", "cp", container + ":/data/dump.rdb", backup).ConfigureAwait(false);
        File.SetAttributes(backup, FileAttributes.ReadOnly);
        string reference = await ReferenceAsync(backup, token).ConfigureAwait(false);
        string image = await FolderDurabilityProcess.RunAsync("docker", "inspect", "--format", "{{.Image}}", container).ConfigureAwait(false);
        string check = await FolderDurabilityProcess.RunAsync("docker", "run", "--rm", "--network", "none",
            "--mount", "type=bind,src=" + backup + ",dst=/backup.rdb,readonly", image, "redis-check-rdb", "/backup.rdb").ConfigureAwait(false);
        if (!check.Contains("RDB looks OK", StringComparison.Ordinal) || !check.Split('\n').Any(static line =>
            line.TrimEnd().EndsWith(" 0 keys read", StringComparison.Ordinal)))
            throw new InvalidOperationException("The isolated pre-cutover RDB verification failed.");
        Console.WriteLine($"WRITER_CHECK commit={commit} provider=state.redis/v1 redis={redis} backup={reference} keys=0");
        return new(container, backup, reference, commit);
    }

    /// <summary>Requires the actual pre-cutover refusal and a quiescent store before the single administrator POST.</summary>
    internal async Task ActivateAsync(HttpClient gateway, string administrator, Func<string, Task<string>> readMarker, CancellationToken token)
    {
        if (gateway.BaseAddress?.IsLoopback != true || new JsonWebToken(administrator).Subject != "admin-user")
            throw new InvalidOperationException("Disposable cutover requires the designated human administrator on loopback.");
        Console.WriteLine("WRITER_CHECK administrator=identified");
        using HttpResponseMessage before = await gateway.GetAsync("/ready", token).ConfigureAwait(false);
        Console.WriteLine($"WRITER_CHECK before={(int)before.StatusCode}");
        await VerifyReadinessAsync(before, active: false, token).ConfigureAwait(false);
        if (await ReferenceAsync(_backup, token).ConfigureAwait(false) != _reference)
            throw new InvalidOperationException("The pre-cutover backup changed.");

        // The only gateway is newly started. Tenant bootstrap and the command driver are held.
        // Never reconcile an inherited row or attest while a checkpoint, work item or lease exists.
        await RequireQuiescenceAsync().ConfigureAwait(false);
        await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
        await RequireQuiescenceAsync().ConfigureAwait(false);
        Console.WriteLine("WRITER_CHECK preflight=unready checkpoints=0 retries=0 traffic=held");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/admin/projections/delivery-writer-protocol/activate")
        {
            Content = JsonContent.Create(new
            {
                cutoverCommit = _commit,
                backupReference = _reference,
                writersQuiesced = true,
                retryWorkersQuiesced = true,
                downgradeProhibitedAcknowledged = true,
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", administrator);
        DateTimeOffset sent = DateTimeOffset.UtcNow;
        using HttpResponseMessage result = await gateway.SendAsync(request, token).ConfigureAwait(false);
        if (result.StatusCode != HttpStatusCode.OK)
            throw new InvalidOperationException($"Disposable writer activation refused (HTTP {(int)result.StatusCode}).");
        string marker = await readMarker(Marker).ConfigureAwait(false);
        VerifyMarker(marker, _commit, sent, DateTimeOffset.UtcNow);
        Console.WriteLine("WRITER_CHECK readback=verified schema=1 protocol=2");
        using HttpResponseMessage after = await gateway.GetAsync("/ready", token).ConfigureAwait(false);
        await VerifyReadinessAsync(after, active: true, token).ConfigureAwait(false);
        Console.WriteLine("WRITER_CHECK readiness=healthy");
    }

    private static async Task VerifyReadinessAsync(HttpResponseMessage response, bool active, CancellationToken token)
    {
        if (response.StatusCode != (active ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable)
            || response.Content.Headers.ContentType?.MediaType != "application/json" || response.Headers.Contains("Age"))
            throw new InvalidOperationException("Unexpected EventStore readiness response during cutover.");
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false),
            new JsonDocumentOptions { AllowDuplicateProperties = false });
        JsonElement report = document.RootElement;
        string expected = active ? "Healthy" : "Unhealthy";
        JsonElement checks = report.GetProperty("results");
        if (report.GetProperty("status").GetString() != expected
            || checks.GetProperty(Marker).GetProperty("status").GetString() != expected
            || checks.EnumerateObject().Any(check => check.Name != Marker && check.Value.GetProperty("status").GetString() != "Healthy"))
            throw new InvalidOperationException("EventStore readiness does not isolate the writer transition.");
    }

    /// <summary>Checks the persisted marker against the exact deployment and request window.</summary>
    internal static void VerifyMarker(string body, string commit, DateTimeOffset sent, DateTimeOffset observed)
    {
        using JsonDocument document = JsonDocument.Parse(body, new JsonDocumentOptions { AllowDuplicateProperties = false });
        JsonElement marker = document.RootElement;
        if (marker.GetProperty("schemaVersion").GetInt32() != 1 || marker.GetProperty("writerProtocolVersion").GetInt32() != 2
            || marker.GetProperty("cutoverCommit").GetString() != commit
            || marker.GetProperty("activatedAt").GetDateTimeOffset() < sent
            || marker.GetProperty("activatedAt").GetDateTimeOffset() > observed)
            throw new InvalidOperationException("Disposable writer marker readback did not match the maintenance request.");
    }

    private async Task RequireQuiescenceAsync()
    {
        foreach (string pattern in new[] { "*projection*", "*read-model*", "*readmodel*", "*retry*", "*checkpoint*" })
        {
            if (await RedisAsync(_container, "--scan", "--pattern", pattern).ConfigureAwait(false) != string.Empty)
                throw new InvalidOperationException($"Existing delivery state prevents disposable writer activation ({pattern.Trim('*')}).");
        }
    }

    private static Task<string> RedisAsync(string container, params string[] command)
        => FolderDurabilityProcess.RunAsync("docker", ["exec", container, "redis-cli", "--raw", .. command]);

    private static async Task<string> ReferenceAsync(string backup, CancellationToken token)
        => "sha256:" + Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(backup, token).ConfigureAwait(false)));
}
