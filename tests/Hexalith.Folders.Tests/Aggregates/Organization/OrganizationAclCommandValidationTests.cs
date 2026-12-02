using Hexalith.Folders.Aggregates.Organization;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Aggregates.Organization;

public sealed class OrganizationAclCommandValidationTests
{
    [Theory]
    [InlineData(OrganizationAclPrincipalKind.User)]
    [InlineData(OrganizationAclPrincipalKind.Group)]
    [InlineData(OrganizationAclPrincipalKind.Role)]
    [InlineData(OrganizationAclPrincipalKind.DelegatedServiceAgent)]
    public void GrantShouldAppendMetadataOnlyPrincipalGrantForEveryPrincipalKind(OrganizationAclPrincipalKind principalKind)
    {
        OrganizationState state = OrganizationState.Empty;
        GrantOrganizationAclPrincipal command = AclCommandFactory.Grant(principalKind: principalKind);

        OrganizationAclResult result = OrganizationAggregate.Handle(state, command);

        result.Code.ShouldBe(OrganizationAclResultCode.Accepted);
        result.Events.Count.ShouldBe(2);
        result.Events[0].ShouldBeOfType<OrganizationAclBaselineInitialized>();
        OrganizationAclPrincipalGranted grant = result.Events[1].ShouldBeOfType<OrganizationAclPrincipalGranted>();
        grant.ManagedTenantId.ShouldBe(command.ManagedTenantId);
        grant.OrganizationId.ShouldBe(command.OrganizationId);
        grant.PrincipalKind.ShouldBe(principalKind);
        grant.PrincipalId.ShouldBe(command.PrincipalId);
        grant.Action.ShouldBe(command.Action);
    }

    [Theory]
    [InlineData("read file content")]
    [InlineData("Read_File_Content")]
    [InlineData("read-file-content")]
    [InlineData("delete_repository")]
    [InlineData("unknown_action_v2")]
    public void GrantShouldRejectUnsupportedOrNonCanonicalActions(string action)
    {
        GrantOrganizationAclPrincipal command = AclCommandFactory.Grant(action: action);

        OrganizationAclResult result = OrganizationAggregate.Handle(OrganizationState.Empty, command);

        result.Code.ShouldBe(OrganizationAclResultCode.UnsupportedAction);
        result.Events.ShouldBeEmpty();
    }

    /// <summary>
    /// Verifies actions carrying invisible Unicode format characters or ASCII control characters surface as
    /// <see cref="OrganizationAclResultCode.MalformedEvidence"/> and are redacted from the rejection payload.
    /// </summary>
    /// <param name="action">The malformed action token.</param>
    [Theory]
    [InlineData("create_folder\u200B")]
    [InlineData("\u200Bcreate_folder")]
    [InlineData("\uFEFFcreate_folder")]
    [InlineData("create_folder\uFEFF")]
    [InlineData("create_folder\u200C")]
    [InlineData("create_folder\u200D")]
    [InlineData("create_folder\u0000")]
    [InlineData("create_folder\u0001")]
    [InlineData("create_folder\n")]
    [InlineData("create_folder\r\n")]
    [InlineData("create_folder\t")]
    [InlineData("create_folder\u007F")]
    [InlineData("create_folder\u2028")]
    [InlineData("create_folder\u2029")]
    [InlineData("create_folder\u00A0")]
    public void GrantShouldRejectActionsWithControlOrInvisibleFormatCharactersAsMalformedEvidence(string action)
    {
        GrantOrganizationAclPrincipal command = AclCommandFactory.Grant(action: action);

        OrganizationAclCommandValidationResult validation = OrganizationAclCommandValidator.Validate(command);
        OrganizationAclResult result = OrganizationAggregate.Handle(OrganizationState.Empty, command);

        validation.Code.ShouldBe(OrganizationAclResultCode.MalformedEvidence);
        validation.IsAccepted.ShouldBeFalse();
        result.Code.ShouldBe(OrganizationAclResultCode.MalformedEvidence);
        result.Events.ShouldBeEmpty();
        result.Action.ShouldBeNull();
        result.FailingOperation.ShouldBeNull();
        result.FailingOperationIndex.ShouldBe(0);
    }

    /// <summary>
    /// Verifies actions carrying unpaired UTF-16 surrogates surface as
    /// <see cref="OrganizationAclResultCode.MalformedEvidence"/> and are redacted from the rejection payload.
    /// </summary>
    [Fact]
    public void GrantShouldRejectActionsWithUnpairedSurrogatesAsMalformedEvidence()
    {
        string[] actions =
        [
            "\uD800",
            "\uDC00",
            "create_folder\uD800",
            "create_folder\uDC00",
        ];

        foreach (string action in actions)
        {
            action.Any(char.IsSurrogate).ShouldBeTrue();
            GrantOrganizationAclPrincipal command = AclCommandFactory.Grant(action: action);

            OrganizationAclCommandValidationResult validation = OrganizationAclCommandValidator.Validate(command);
            OrganizationAclResult result = OrganizationAggregate.Handle(OrganizationState.Empty, command);

            validation.Code.ShouldBe(OrganizationAclResultCode.MalformedEvidence);
            validation.IsAccepted.ShouldBeFalse();
            result.Code.ShouldBe(OrganizationAclResultCode.MalformedEvidence);
            result.Events.ShouldBeEmpty();
            result.Action.ShouldBeNull();
            result.FailingOperation.ShouldBeNull();
            result.FailingOperationIndex.ShouldBe(0);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("principal:with-colon")]
    [InlineData("principal\u0001with-control")]
    public void GrantShouldRejectMalformedPrincipalIds(string principalId)
    {
        GrantOrganizationAclPrincipal command = AclCommandFactory.Grant(principalId: principalId);

        OrganizationAclResult result = OrganizationAggregate.Handle(OrganizationState.Empty, command);

        result.Code.ShouldBe(OrganizationAclResultCode.InvalidPrincipal);
        result.Events.ShouldBeEmpty();
    }

    [Fact]
    public void GrantShouldRejectReservedManagedTenantBeforeEvents()
    {
        GrantOrganizationAclPrincipal command = AclCommandFactory.Grant(managedTenantId: " system ");

        OrganizationAclResult result = OrganizationAggregate.Handle(OrganizationState.Empty, command);

        result.Code.ShouldBe(OrganizationAclResultCode.ReservedTenant);
        result.Events.ShouldBeEmpty();
    }

    [Fact]
    public void RevokeMissingEntryShouldReturnStableMissingEntryCode()
    {
        RevokeOrganizationAclPrincipal command = AclCommandFactory.Revoke();

        OrganizationAclResult result = OrganizationAggregate.Handle(OrganizationState.Empty, command);

        result.Code.ShouldBe(OrganizationAclResultCode.MissingEntry);
        result.Events.ShouldBeEmpty();
    }

    [Fact]
    public void InitializeShouldCollapseExactDuplicateOperationsBeforeEvents()
    {
        OrganizationAclOperation operation = AclCommandFactory.Operation(OrganizationAclOperationIntent.Grant);
        InitializeOrganizationAclBaseline command = AclCommandFactory.Initialize(operation, operation with { });

        OrganizationAclCommandValidator.Validate(command).Operations.ShouldHaveSingleItem().ShouldBeSameAs(operation);
        OrganizationAclResult result = OrganizationAggregate.Handle(OrganizationState.Empty, command);

        result.Code.ShouldBe(OrganizationAclResultCode.Accepted);
        result.Events.OfType<OrganizationAclPrincipalGranted>().Count().ShouldBe(1);
    }

    [Fact]
    public void InitializeShouldRejectConflictingSameTupleOperationsBeforeEvents()
    {
        OrganizationAclOperation grant = AclCommandFactory.Operation(OrganizationAclOperationIntent.Grant);
        OrganizationAclOperation revoke = grant with { Intent = OrganizationAclOperationIntent.Revoke };
        InitializeOrganizationAclBaseline command = AclCommandFactory.Initialize(grant, revoke);

        OrganizationAclResult result = OrganizationAggregate.Handle(OrganizationState.Empty, command);

        result.Code.ShouldBe(OrganizationAclResultCode.ReplayConflict);
        result.Events.ShouldBeEmpty();
    }
}
