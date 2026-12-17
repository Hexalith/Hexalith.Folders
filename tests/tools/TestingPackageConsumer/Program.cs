using Hexalith.Folders.Authorization;
using Hexalith.Folders.Testing.Authentication;
using Hexalith.Folders.Testing.Paths;
using Hexalith.Folders.Testing.Time;

DateTimeOffset instant = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
TimeProvider clock = new FixedTimeProvider(instant);
Require(clock.GetUtcNow() == instant, "The packaged fixed clock returned a different instant.");

ITenantContextAccessor tenant = new TestTenantContextAccessor("test-tenant", "test-principal");
Require(tenant.AuthoritativeTenantId == "test-tenant" && tenant.PrincipalId == "test-principal",
    "The packaged tenant context returned a different identity.");
IEventStoreClaimTransformEvidenceAccessor claims = new TestClaimTransformEvidenceAccessor(tenant);
EventStoreClaimTransformEvidence evidence = claims.GetEvidence("folder.read");
Require(evidence.IsPresent && !evidence.Malformed
    && evidence.TenantId == tenant.AuthoritativeTenantId && evidence.PrincipalId == tenant.PrincipalId
    && evidence.HasPermissionFor("folder.read"),
    "The packaged claim accessor returned different evidence.");

var metadata = CanonicalPathTestData.Derived("docs/readme.md");
Require(metadata.NormalizedPath == "docs/readme.md" && metadata.DisplayName == "readme.md",
    "The packaged path fixture returned different metadata.");

DirectoryInfo repository = Directory.CreateTempSubdirectory("folders-testing-consumer-");
try
{
    File.WriteAllText(Path.Combine(repository.FullName, RepositoryTestPaths.SolutionName), "");
    DirectoryInfo output = repository.CreateSubdirectory("bin");
    Require(string.Equals(RepositoryTestPaths.FindRoot(output.FullName), repository.FullName, StringComparison.Ordinal),
        "The packaged repository lookup missed the solution ancestor.");
}
finally
{
    repository.Delete(recursive: true);
}

Console.WriteLine("Exercised all five Testing helpers and both core authorization interfaces from the release packages.");

static void Require(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}
