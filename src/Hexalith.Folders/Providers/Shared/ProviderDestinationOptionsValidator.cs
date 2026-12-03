using Microsoft.Extensions.Options;

namespace Hexalith.Folders.Providers.Shared;

/// <summary>Rejects malformed destination configuration without disclosing deployment details.</summary>
internal sealed class ProviderDestinationOptionsValidator : IValidateOptions<FoldersProviderDestinationOptions>
{
    /// <summary>Gets the metadata-only validation failure message.</summary>
    internal const string InvalidSettingsMessage = "Provider destination settings are malformed.";

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, FoldersProviderDestinationOptions options)
        => ProviderDestinationPolicy.AreSettingsValid(options)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(InvalidSettingsMessage);
}
