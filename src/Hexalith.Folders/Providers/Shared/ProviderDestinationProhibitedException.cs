namespace Hexalith.Folders.Providers.Shared;

/// <summary>Indicates that a local egress decision prevented a connection.</summary>
internal sealed class ProviderDestinationProhibitedException() : HttpRequestException(ReasonCode)
{
    /// <summary>The metadata-only reason used at provider and REST boundaries.</summary>
    internal const string ReasonCode = "endpoint_destination_prohibited";

    /// <summary>Checks for a decision wrapped by the HTTP or SDK transport.</summary>
    internal static bool IsDenial(Exception? failure)
    {
        for (; failure is not null; failure = failure.InnerException)
        {
            if (failure is ProviderDestinationProhibitedException)
            {
                return true;
            }

            if (failure is AggregateException aggregate)
            {
                return aggregate.InnerExceptions.Any(IsDenial);
            }
        }

        return false;
    }
}
