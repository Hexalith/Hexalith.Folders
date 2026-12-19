namespace Hexalith.Folders.Cli.Tests;

/// <summary>Isolates tests that deliberately exhaust the process credential I/O slots.</summary>
[Xunit.CollectionDefinition(DisableParallelization = true)]
public sealed class CredentialIoCollection;
