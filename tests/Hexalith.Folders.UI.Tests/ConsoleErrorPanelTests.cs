using System.Collections.Generic;

using Bunit;

using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.Tests.Shared.AuditLeakage;
using Hexalith.Folders.UI.Components;
using Hexalith.Folders.UI.Components.Models;
using Hexalith.Folders.UI.Services;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.UI.Tests;

public sealed class ConsoleErrorPanelTests
{
    private static readonly IReadOnlyDictionary<string, IEnumerable<string>> _noHeaders =
        new Dictionary<string, IEnumerable<string>>();

    [Theory]
    [InlineData("tenant_access_denied", ConsoleErrorDisposition.Denied, "denied", "Access denied")]
    [InlineData("read_model_unavailable", ConsoleErrorDisposition.AuthorityUnavailable, "authorityunavailable", "Authority temporarily unavailable")]
    [InlineData("projection_stale", ConsoleErrorDisposition.AuthorityUnavailable, "authorityunavailable", "Authority temporarily unavailable")]
    [InlineData("projection_unavailable", ConsoleErrorDisposition.AuthorityUnavailable, "authorityunavailable", "Authority temporarily unavailable")]
    public void RendersDistinctDispositionInTheDom(
        string reasonToken,
        ConsoleErrorDisposition disposition,
        string expectedAttribute,
        string expectedLabel)
    {
        (BunitContext context, _, _) = DiagnosticTestContext.Create();
        using BunitContext _context = context;
        ConsoleErrorView error = new(
            reasonToken,
            "Safe explanation.",
            "correlation_01HZY7Z6N7J4Q2X8Y9V0A1B2C3",
            Retryable: true,
            ClientAction: "retry",
            disposition);

        IRenderedComponent<ConsoleErrorPanel> rendered = context.Render<ConsoleErrorPanel>(parameters =>
            parameters.Add(component => component.Error, error));

        rendered.Find("[data-testid='console-error-panel']")
            .GetAttribute("data-fc-error-disposition").ShouldBe(expectedAttribute);
        rendered.Find("[data-testid='console-error-disposition']").TextContent.ShouldContain(expectedLabel);
        rendered.Find("[data-testid='console-error-correlation']").TextContent.ShouldBe("correlation_01HZY7Z6N7J4Q2X8Y9V0A1B2C3");
        rendered.FindAll("[data-testid='safe-copy-button']").Count.ShouldBe(1);
    }

    [Fact]
    public void RendersRedactedFieldWithoutCopyButtonForSensitiveCorrelationIds()
    {
        (BunitContext context, _, _) = DiagnosticTestContext.Create();
        using BunitContext _context = context;
        HexalithFoldersApiException exception = new("oops", 500, "not-json-at-all", _noHeaders, innerException: null);

        foreach (AuditLeakageSample sample in AuditLeakageCorpus.Samples)
        {
            ConsoleErrorView error = ConsoleErrorPresenter.FromException(exception, sample.Value);
            error.IsCorrelationRedacted.ShouldBeTrue(sample.Id);

            IRenderedComponent<ConsoleErrorPanel> rendered = context.Render<ConsoleErrorPanel>(parameters =>
                parameters.Add(component => component.Error, error));

            rendered.Find("[data-testid='redacted-field']")
                .GetAttribute("data-fc-disclosure").ShouldBe("redacted", sample.Id);
            rendered.FindAll("[data-fc-icon='lock']").Count.ShouldBe(1, sample.Id);
            rendered.FindAll("button, fluent-button").ShouldBeEmpty(sample.Id);
            rendered.FindAll("[data-testid='safe-copy-button']").ShouldBeEmpty(sample.Id);
            rendered.FindAll("[data-testid='console-error-correlation']").ShouldBeEmpty(sample.Id);
            rendered.Markup.Contains("[redacted]", StringComparison.Ordinal).ShouldBeFalse(sample.Id);
            rendered.Markup.Contains(sample.Value, StringComparison.Ordinal).ShouldBeFalse(sample.Id);
        }
    }
}
