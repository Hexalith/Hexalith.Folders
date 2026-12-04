using Hexalith.Folders.Server.Authorization;

namespace Hexalith.Folders.Server.Tests;

internal sealed class Pd10V2ConfidentialRefusalAuditSink : IPd10AuthorizationAuditSink
{
    internal List<Pd10AuthorizationAuditRecord> Records { get; } = [];

    public ValueTask WriteAsync(Pd10AuthorizationAuditRecord record, CancellationToken cancellationToken)
    {
        Records.Add(record);
        return ValueTask.CompletedTask;
    }
}
