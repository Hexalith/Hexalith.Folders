using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.AppHost.Tests;

/// <summary>
/// Story 12.7-E — disposable Aspire/Dapr/Redis/Forgejo/Keycloak/EventStore/Folders/Workers/Memories
/// qualification fixture that injects reloadable per-tenant confidential policy and 256-bit HMAC key
/// configuration (<c>k1</c> -> <c>k2</c> rotation + expired-overlap restart) without altering base
/// durability fixtures.
/// </summary>
public sealed class ConfidentialDurabilityAcceptanceFixture : FolderDurabilityAcceptanceFixture
{
    private const string ClassificationTag = "hexalith.folders:c9:confidential:v1";

    private readonly byte[] _key1 = RandomNumberGenerator.GetBytes(SHA256.HashSizeInBytes);
    private readonly byte[] _key2 = RandomNumberGenerator.GetBytes(SHA256.HashSizeInBytes);

    /// <summary>Gets the base64 encoding of the run-owned initial 256-bit key (<c>k1</c>).</summary>
    internal string Key1Base64 => Convert.ToBase64String(_key1);

    /// <summary>Gets the base64 encoding of the run-owned rotated 256-bit key (<c>k2</c>).</summary>
    internal string Key2Base64 => Convert.ToBase64String(_key2);

    /// <summary>Gets the lowercase hex encoding of <c>k1</c>.</summary>
    internal string Key1Hex => Convert.ToHexStringLower(_key1);

    /// <summary>Gets the lowercase hex encoding of <c>k2</c>.</summary>
    internal string Key2Hex => Convert.ToHexStringLower(_key2);

    /// <summary>Gets the path of the run-owned reloadable JSON key and policy configuration file.</summary>
    internal string KeyConfigFilePath => Path.Combine(TemporaryDirectory, "confidential", "confidential-keys.json");

    /// <inheritdoc />
    protected override IEnumerable<string> AdditionalIdentityPermissions =>
    [
        "commit",
        "read_context_search",
        "read_branch_ref_policy",
    ];

    /// <inheritdoc />
    protected override void ConfigureAdditionalHostEnvironment(IDistributedApplicationTestingBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // Start with commit_message confidential + k1 active so workspace preparation against the real
        // Forgejo provider succeeds, CommitWorkspace is already cleartext-required (422), and LockWorkspace
        // opens a real durable lease window under k1 in Redis before we rotate to k2 and enable all 4 fields.
        WriteKeyConfigSync(
            [ConfidentialOperationalFieldCatalog.CommitMessage],
            [
                new
                {
                    KeyAliasId = "k1",
                    KeyBase64 = Key1Base64,
                    IsActive = true,
                },
            ]);

        foreach (string resourceName in new[] { "folders", "folders-workers", "folders-workers-replica" })
        {
            ProjectResource? resource = builder.Resources
                .OfType<ProjectResource>()
                .SingleOrDefault(project => project.Name == resourceName);
            if (resource is not null)
            {
                IResourceBuilder<ProjectResource> resourceBuilder = builder.CreateResourceBuilder(resource)
                    .WithEnvironment("Folders__Confidentiality__KeyConfigFilePath", KeyConfigFilePath)
                    .WithEnvironment("DOTNET_SYSTEM_GLOBALIZATION_INVARIANT", "0");

                if (string.Equals(resourceName, "folders", StringComparison.Ordinal))
                {
                    // Configure verified zero-local-persistence opaque-handle overrides ONLY for branch_ref (BranchRefInspection)
                    // and file_path (FileMutationSupport) so the deployed folders host accepts real cleartext C9 sentinels and
                    // cleartext NFD/NFC Unicode paths, mints k1 tokens in Redis, and promotes bindings to k2 across restarts,
                    // while CommitWorkspace and BindRepository remain strictly CleartextRequired (HTTP 422).
                    resourceBuilder
                        .WithEnvironment("Folders__Confidentiality__VerifiedOpaqueHandleOverrides__0__ProviderFamily", "forgejo")
                        .WithEnvironment("Folders__Confidentiality__VerifiedOpaqueHandleOverrides__0__OperationId", "branch_ref_inspection")
                        .WithEnvironment("Folders__Confidentiality__VerifiedOpaqueHandleOverrides__0__FieldId", ConfidentialOperationalFieldCatalog.BranchRef)
                        .WithEnvironment("Folders__Confidentiality__VerifiedOpaqueHandleOverrides__0__HasProvenOpaqueProviderHandle", "true")
                        .WithEnvironment("Folders__Confidentiality__VerifiedOpaqueHandleOverrides__1__ProviderFamily", "forgejo")
                        .WithEnvironment("Folders__Confidentiality__VerifiedOpaqueHandleOverrides__1__OperationId", "file_mutation_support")
                        .WithEnvironment("Folders__Confidentiality__VerifiedOpaqueHandleOverrides__1__FieldId", ConfidentialOperationalFieldCatalog.FilePath)
                        .WithEnvironment("Folders__Confidentiality__VerifiedOpaqueHandleOverrides__1__HasProvenOpaqueProviderHandle", "true");
                }
            }
        }
    }

    /// <summary>
    /// Updates the run-owned reloadable JSON key and confidential policy configuration file for live
    /// reload or process-restart key rotation phases.
    /// </summary>
    /// <param name="confidentialFields">The canonical C9 field identifiers enabled for this tenant.</param>
    /// <param name="keys">The ordered key entries (overlap and active).</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    internal async Task WriteKeyConfigAsync(
        IReadOnlyList<string> confidentialFields,
        IReadOnlyList<object> keys,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(KeyConfigFilePath)!);
        string json = SerializeKeyConfig(confidentialFields, keys);
        string tempPath = KeyConfigFilePath + ".tmp";
        await File.WriteAllTextAsync(tempPath, json, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        File.Move(tempPath, KeyConfigFilePath, overwrite: true);
        File.SetLastWriteTimeUtc(KeyConfigFilePath, DateTime.UtcNow);
    }

    /// <summary>
    /// Computes the canonical PD8 v1 HMAC-SHA-256 token (<c>pd8_v1_&lt;64hex&gt;</c>) over NFC-normalized
    /// input using the specified key material so black-box tests can verify cross-surface identity stability.
    /// </summary>
    /// <param name="canonicalFieldId">The canonical C9 field identifier.</param>
    /// <param name="value">The transient value to normalize (NFC) and tokenize.</param>
    /// <param name="useKey2">Whether to derive using <c>k2</c> instead of <c>k1</c>.</param>
    /// <returns>The validated canonical <see cref="ConfidentialCorrelationToken"/>.</returns>
    internal ConfidentialCorrelationToken ComputePd8V1Token(string canonicalFieldId, string value, bool useKey2 = false)
    {
        byte[] key = useKey2 ? _key2 : _key1;
        string nfcValue = value.Normalize(NormalizationForm.FormC);
        using IncrementalHash hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        AppendLengthPrefixedUtf8(hmac, ClassificationTag);
        AppendLengthPrefixedUtf8(hmac, TenantId);
        AppendLengthPrefixedUtf8(hmac, canonicalFieldId);
        AppendLengthPrefixedUtf8(hmac, nfcValue);
        string rawToken = "pd8_v1_" + Convert.ToHexStringLower(hmac.GetHashAndReset());
        return ConfidentialCorrelationToken.TryParse(rawToken, out ConfidentialCorrelationToken? parsed)
            ? parsed
            : throw new InvalidOperationException("Derived token failed canonical PD8 v1 format validation.");
    }

    private void WriteKeyConfigSync(IReadOnlyList<string> confidentialFields, IReadOnlyList<object> keys)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(KeyConfigFilePath)!);
        File.WriteAllText(KeyConfigFilePath, SerializeKeyConfig(confidentialFields, keys), Encoding.UTF8);
    }

    private string SerializeKeyConfig(IReadOnlyList<string> confidentialFields, IReadOnlyList<object> keys)
    {
        object payload = new
        {
            Folders = new
            {
                Confidentiality = new
                {
                    Tenants = new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        [TenantId] = new
                        {
                            ProviderFamily = "forgejo",
                            ConfidentialFields = confidentialFields,
                            Keys = keys,
                        },
                    },
                },
            },
        };
        return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    }

    private static void AppendLengthPrefixedUtf8(IncrementalHash hmac, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        try
        {
            Span<byte> length = stackalloc byte[sizeof(int)];
            BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
            hmac.AppendData(length);
            hmac.AppendData(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}
