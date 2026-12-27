using System.Text.Json;

using Hexalith.Folders.SensitiveDiagnostics;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

using JsonSerializer = Newtonsoft.Json.JsonSerializer;

namespace Hexalith.Folders.AdapterCore;

/// <summary>Serializes metadata with the adapters' shared wire formatting and content filter.</summary>
internal static class MetadataOnlyJson
{
    private static readonly HashSet<string> AuthorizedPathAndMediaFields = new(StringComparer.Ordinal)
    {
        "normalizedPath",
        "mediaType",
        "contentMediaType",
    };

    private static readonly HashSet<string> ClosedVocabularyFields = new(StringComparer.Ordinal)
    {
        "category",
        "kind",
        "code",
        "clientAction",
        "reasonCategory",
        "retryReasonCode",
        "redaction",
        "sensitiveMetadataTier",
        "sensitivity",
        "metadataClass",
        "eventName",
        "remediationCategory",
        "capability",
        "requestedCapability",
        "capabilityName",
        "capabilities",
        "providerCapability",
        "auditMetadataKeys",
        "lastFailureCategory",
        "resultStatus",
        "sanitizedErrorCategory",
        "sanitizedResult",
        "sanitizedStatusClass",
        "safeReasonCode",
        "safeRemediationCode",
        "reasonCode",
        "operationFamily",
        "outcome",
        "authorizationOutcome",
        "state",
        "lifecycleState",
        "disposition",
        "bindingState",
        "providerOutcomeState",
        "supportState",
        "failureBehavior",
        "status",
    };

    private static readonly HashSet<string> CanonicalMessages = new(StringComparer.Ordinal)
    {
        BearerTransportPolicy.RejectionMessage,
        CredentialFiles.CredentialFileConstants.RejectionMessage,
        "No bearer token resolved from server configuration (auth.token / auth.tokenFile / HEXALITH_TOKEN).",
        "No bearer token found (checked HEXALITH_TOKEN, ~/.hexalith/credentials.json, then --token).",
        "File content exceeds the inline upload limit; stage it out of band and retry via the streamed transport.",
        "Inline file upload is not supported for this content; stage the content and retry through the streamed transport.",
        "The inline payload exceeds the configured D-9 boundary.",
        "The file content exceeds the permitted maximum.",
        "File content exceeds the canonical per-file maximum.",
        "The --file content could not be read.",
        "The confidential operational value could not be tokenized at the event-write boundary. No cleartext was stored.",
    };

    private static readonly JsonSerializerSettings Settings = new()
    {
        NullValueHandling = NullValueHandling.Ignore,
        ContractResolver = new MetadataOnlyContractResolver
        {
            NamingStrategy = new CamelCaseNamingStrategy(),
        },
    };

    /// <summary>Serializes a value without content-bearing properties at any depth.</summary>
    public static string Serialize(object value)
    {
        JsonSerializer serializer = JsonSerializer.CreateDefault(Settings);
        using JTokenWriter writer = new();
        serializer.Serialize(writer, value);
        JToken token = writer.Token is JRaw raw ? ParseRawValue(raw) : writer.Token!;
        RemoveContentProperties(token);

        if (token is JContainer container)
        {
            foreach (JRaw nested in container.Descendants().OfType<JRaw>().ToArray())
            {
                JToken parsed = ParseRawValue(nested);
                RemoveContentProperties(parsed);
                nested.Replace(parsed);
            }
        }

        foreach (JValue leaf in token is JContainer tree ? tree.Descendants().OfType<JValue>() : [(JValue)token])
        {
            if (leaf.Value is string text && leaf.Type == JTokenType.String)
            {
                string? field = GetOwningPropertyName(leaf);
                leaf.Value = RedactFieldValue(field, text);
            }
        }

        using StringWriter output = new(serializer.Culture);
        using JsonTextWriter json = new(output)
        {
            Culture = serializer.Culture,
            Formatting = Formatting.Indented,
            DateFormatHandling = serializer.DateFormatHandling,
            DateFormatString = serializer.DateFormatString,
            DateTimeZoneHandling = serializer.DateTimeZoneHandling,
            FloatFormatHandling = serializer.FloatFormatHandling,
            StringEscapeHandling = serializer.StringEscapeHandling,
        };
        token.WriteTo(json);
        return output.ToString();
    }

    /// <summary>Filters a problem or error message while preserving exact canonical constant messages.</summary>
    /// <param name="value">The message to filter.</param>
    /// <returns>The original message when safe or canonical; otherwise <c>[redacted]</c>.</returns>
    internal static string RedactMessage(string? value)
        => string.IsNullOrEmpty(value)
            ? string.Empty
            : CanonicalMessages.Contains(value) ? value : Redact(value);

    /// <summary>Filters untrusted metadata, including terminal control characters.</summary>
    internal static string Redact(string value, bool authorized = false)
        => value.Any(char.IsControl)
            || (authorized ? ConvergedSensitiveValueFilter.ContainsDisclosureLeak(value) : ConvergedSensitiveValueFilter.ContainsDiagnosticLeak(value))
            ? "[redacted]" : value;

    private static string RedactFieldValue(string? field, string value)
    {
        if (field is "message" or null && CanonicalMessages.Contains(value))
        {
            return value;
        }

        // Authorized path/media metadata and closed SDK enum vocabularies legitimately contain
        // slashes or words such as "repository", "credential", and "secret". Still screen them for leaks.
        bool authorized = field is not null
            && (AuthorizedPathAndMediaFields.Contains(field)
                || (ClosedVocabularyFields.Contains(field) && IsClosedVocabularyToken(value)));
        return Redact(value, authorized);
    }

    private static string? GetOwningPropertyName(JValue leaf)
        => (leaf.Parent as JProperty ?? (leaf.Parent is JArray array ? array.Parent as JProperty : null))?.Name;

    private static bool IsClosedVocabularyToken(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        foreach (char character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    private static void RemoveContentProperties(JToken token)
    {
        // Dictionary entries and JSON tokens bypass the reflected property resolver.
        if (token is JContainer container)
        {
            foreach (JProperty property in container.Descendants().OfType<JProperty>()
                .Where(property => MetadataOnlyContractResolver.IsContentProperty(property.Name)
                    || ConvergedSensitiveValueFilter.ContainsDisclosureLeak(property.Name)).ToArray())
            {
                property.Remove();
            }
        }
    }

    private static JToken ParseRawValue(JRaw raw)
    {
        using JsonDocument document = JsonDocument.Parse(raw.ToString());
        return ConvertRawValue(document.RootElement);
    }

    private static JToken ConvertRawValue(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => new JObject(element.EnumerateObject()
            .Select(property => new JProperty(property.Name, ConvertRawValue(property.Value)))),
        JsonValueKind.Array => new JArray(element.EnumerateArray().Select(ConvertRawValue)),
        JsonValueKind.String => new JValue(element.GetString()),
        // The parser has validated each leaf. Retain its spelling, including numeric precision.
        _ => new JRaw(element.GetRawText()),
    };
}
