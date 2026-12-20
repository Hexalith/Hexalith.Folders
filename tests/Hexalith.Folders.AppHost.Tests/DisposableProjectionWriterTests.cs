using System.Text.Json;

using Xunit;

namespace Hexalith.Folders.AppHost.Tests;

/// <summary>Only a new, matching writer marker can release tenant startup.</summary>
public sealed class DisposableProjectionWriterTests
{
    /// <summary>Rejects stale, future, foreign, or incompatible activation evidence.</summary>
    [Fact]
    public void ReadbackMustMatchTheCurrentDeploymentAndRequest()
    {
        string commit = new('a', 40);
        DateTimeOffset sent = DateTimeOffset.UnixEpoch;
        DateTimeOffset observed = sent.AddSeconds(1);
        void Verify(int schema, int protocol, string revision, DateTimeOffset activated)
            => DisposableProjectionWriter.VerifyMarker(JsonSerializer.Serialize(new
            {
                schemaVersion = schema,
                writerProtocolVersion = protocol,
                cutoverCommit = revision,
                activatedAt = activated,
            }), commit, sent, observed);

        Verify(1, 2, commit, sent);
        Verify(1, 2, commit, observed);
        Assert.Throws<InvalidOperationException>(() => Verify(2, 2, commit, sent));
        Assert.Throws<InvalidOperationException>(() => Verify(1, 1, commit, sent));
        Assert.Throws<InvalidOperationException>(() => Verify(1, 2, new string('b', 40), sent));
        Assert.Throws<InvalidOperationException>(() => Verify(1, 2, commit, sent.AddTicks(-1)));
        Assert.Throws<InvalidOperationException>(() => Verify(1, 2, commit, observed.AddTicks(1)));
    }
}
