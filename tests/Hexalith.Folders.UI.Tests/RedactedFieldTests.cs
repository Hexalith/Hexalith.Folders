using AngleSharp.Dom;

using Bunit;

using Hexalith.Folders.Tests.Shared.AuditLeakage;
using Hexalith.Folders.UI.Components;
using Hexalith.Folders.UI.Services;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.UI.Tests;

/// <summary>
/// Story 6.4 / AC #5 — bUnit coverage for <see cref="RedactedField"/>. Proves every disclosure state
/// renders distinctly, the redacted case shows both lock + explanatory text, and a redacted field never
/// leaks its value (the F-5 / concern #11 correctness rules).
/// </summary>
public sealed class RedactedFieldTests
{
    private const string RedactedExplanation = "Hidden by tenant policy — durable value restricted for this audience";
    private const string WithheldExplanation = "Withheld — no durable cleartext exists to reveal";
    private const string SampleCorrelationToken = "pd8_v1_0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Fact]
    public void UntrustedLabelsRemainInertText()
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        foreach (string value in UntrustedContentSamples.Values)
        {
            IRenderedComponent<RedactedField> rendered = Render(ctx, FieldDisclosure.Visible, value: value);
            rendered.FindAll("script, [onload], a, iframe").Count.ShouldBe(0);
            rendered.Markup.ShouldNotContain(">49<");
        }
    }

    [Fact]
    public void DisclosureCannotRenderCorpusValuesEvenWhenMarkedVisible()
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        foreach (AuditLeakageSample sample in AuditLeakageCorpus.Samples)
        {
            foreach (string value in new[] { sample.Value, Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(sample.Value)) })
            {
                IRenderedComponent<RedactedField> rendered = Render(ctx, FieldDisclosure.Visible, value: value);
                Token(rendered).ShouldBe("redacted", sample.Id);
                rendered.Markup.Contains(value, StringComparison.Ordinal).ShouldBeFalse(sample.Id);
            }
        }
    }

    [Fact]
    public void LabelledLocalPathsAreHiddenWhileRepositoryNamesRemainVisible()
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        foreach (string value in new[] { "label=/private/item", "label:/private/item", "\"/private/item\"" })
        {
            Token(Render(ctx, FieldDisclosure.Visible, value: value)).ShouldBe("redacted");
        }

        Token(Render(ctx, FieldDisclosure.Visible, value: "acme/widgets")).ShouldBe("visible");
    }

    [Fact]
    public void Visible_RendersValue_AndNoLockIcon()
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        IRenderedComponent<RedactedField> rendered = Render(ctx, FieldDisclosure.Visible, value: "acme/widgets");

        rendered.Markup.ShouldContain("acme/widgets");
        Token(rendered).ShouldBe("visible");
        rendered.FindAll("svg").ShouldBeEmpty();
    }

    [Fact]
    public void Redacted_RendersLockIconAndExplanatoryText()
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        IRenderedComponent<RedactedField> rendered = Render(ctx, FieldDisclosure.Redacted, value: "secret-branch");

        rendered.FindAll("svg").Count.ShouldBeGreaterThanOrEqualTo(1);
        rendered.Markup.ShouldContain(RedactedExplanation);
        Token(rendered).ShouldBe("redacted");

        // redacted-implies-no-value: the supplied value must never appear in the markup.
        rendered.Markup.ShouldNotContain("secret-branch");
    }

    [Fact]
    public void Unknown_RendersDistinctly_FromRedacted()
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        IRenderedComponent<RedactedField> rendered = Render(ctx, FieldDisclosure.Unknown);

        rendered.Markup.ShouldContain("Unknown");
        Token(rendered).ShouldBe("unknown");
        rendered.FindAll("svg").ShouldBeEmpty();
    }

    [Fact]
    public void Missing_RendersDistinctly_FromRedactedAndUnknown()
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        IRenderedComponent<RedactedField> rendered = Render(ctx, FieldDisclosure.Missing);

        rendered.Markup.ShouldContain("Not recorded");
        Token(rendered).ShouldBe("missing");
        rendered.FindAll("svg").ShouldBeEmpty();
    }

    [Fact]
    public void Redacted_Unknown_Missing_ProduceThreeDistinctTokens()
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        string redacted = Token(Render(ctx, FieldDisclosure.Redacted));
        string withheld = Token(Render(ctx, FieldDisclosure.Withheld));
        string unknown = Token(Render(ctx, FieldDisclosure.Unknown));
        string missing = Token(Render(ctx, FieldDisclosure.Missing));

        new[] { redacted, withheld, unknown, missing }.Distinct(StringComparer.Ordinal).Count().ShouldBe(4);

        // Redacted carries the lock icon; Withheld carries a distinct non-lock icon; Unknown and Missing carry no icon.
        Render(ctx, FieldDisclosure.Redacted).FindAll("[data-fc-icon=\"lock\"]").Count.ShouldBe(1);
        Render(ctx, FieldDisclosure.Withheld).FindAll("[data-fc-icon=\"withheld\"]").Count.ShouldBe(1);
        Render(ctx, FieldDisclosure.Withheld).FindAll("[data-fc-icon=\"lock\"]").ShouldBeEmpty();
        Render(ctx, FieldDisclosure.Unknown).FindAll("svg").ShouldBeEmpty();
        Render(ctx, FieldDisclosure.Missing).FindAll("svg").ShouldBeEmpty();
    }

    [Fact]
    public void Withheld_RendersNonLockIcon_NoCleartextCopy_AndValidatedCorrelationTokenOnly()
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        IRenderedComponent<RedactedField> rendered = ctx.Render<RedactedField>(parameters => parameters
            .Add(p => p.Disclosure, FieldDisclosure.Withheld)
            .Add(p => p.Value, "synthetic-repository-name")
            .Add(p => p.CorrelationToken, SampleCorrelationToken)
            .Add(p => p.ColumnHeader, "Repository"));

        Token(rendered).ShouldBe("withheld");
        rendered.FindAll("[data-fc-icon=\"withheld\"]").Count.ShouldBe(1);
        rendered.FindAll("[data-fc-icon=\"lock\"]").ShouldBeEmpty();
        rendered.Markup.ShouldContain(WithheldExplanation);
        rendered.Markup.ShouldNotContain("synthetic-repository-name");
        rendered.Find("[data-testid=\"redacted-field-correlation-token\"]").TextContent.ShouldBe(SampleCorrelationToken);
        rendered.Find("[data-testid=\"redacted-field\"]").GetAttribute("aria-label")
            .ShouldBe($"Repository: {WithheldExplanation}");

        // Invalid non-token text supplied to CorrelationToken must never be rendered.
        IRenderedComponent<RedactedField> invalidTokenRendered = ctx.Render<RedactedField>(parameters => parameters
            .Add(p => p.Disclosure, FieldDisclosure.Withheld)
            .Add(p => p.Value, "synthetic/task-branch")
            .Add(p => p.CorrelationToken, "not-a-valid-pd8-token"));
        invalidTokenRendered.FindAll("[data-testid=\"redacted-field-correlation-token\"]").ShouldBeEmpty();
        invalidTokenRendered.Markup.ShouldNotContain("not-a-valid-pd8-token");
        invalidTokenRendered.Markup.ShouldNotContain("synthetic/task-branch");
    }

    [Theory]
    [InlineData(FieldDisclosure.Visible, "acme/widgets")]
    [InlineData(FieldDisclosure.Redacted, RedactedExplanation)]
    [InlineData(FieldDisclosure.Withheld, WithheldExplanation)]
    [InlineData(FieldDisclosure.Unknown, "Unknown")]
    [InlineData(FieldDisclosure.Missing, "Not recorded")]
    public void Renders_AriaLabel_WithColumnHeader_ForEachState(FieldDisclosure disclosure, string announced)
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        IRenderedComponent<RedactedField> rendered = ctx.Render<RedactedField>(parameters => parameters
            .Add(p => p.Disclosure, disclosure)
            .Add(p => p.Value, disclosure == FieldDisclosure.Visible ? "acme/widgets" : null)
            .Add(p => p.ColumnHeader, "Branch"));

        IElement root = rendered.Find("[data-testid=\"redacted-field\"]");
        root.GetAttribute("aria-label").ShouldBe($"Branch: {announced}");
    }

    [Fact]
    public void Visible_WithoutValue_OmitsAriaLabel()
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        IRenderedComponent<RedactedField> rendered = ctx.Render<RedactedField>(parameters => parameters
            .Add(p => p.Disclosure, FieldDisclosure.Visible)
            .Add(p => p.ColumnHeader, "Branch"));

        // AC #4: a Visible field with no value announces nothing — the aria-label attribute is omitted entirely.
        IElement root = rendered.Find("[data-testid=\"redacted-field\"]");
        root.GetAttribute("aria-label").ShouldBeNull();
    }

    [Fact]
    public void Exposes_RedactedField_DataTestId()
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        IRenderedComponent<RedactedField> rendered = Render(ctx, FieldDisclosure.Visible, value: "v");

        rendered.Find("[data-testid=\"redacted-field\"]").ShouldNotBeNull();
    }

    [Fact]
    public void Renders_NoMutationAffordances()
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        IRenderedComponent<RedactedField> rendered = Render(ctx, FieldDisclosure.Redacted);

        rendered.FindAll("form").ShouldBeEmpty();
        rendered.FindAll("[data-fc-command]").ShouldBeEmpty();
        rendered.FindAll("[data-fc-mutation]").ShouldBeEmpty();
        rendered.FindAll("fluentdialog").ShouldBeEmpty();
    }

    private static IRenderedComponent<RedactedField> Render(BunitContext ctx, FieldDisclosure disclosure, string? value = null)
        => ctx.Render<RedactedField>(parameters =>
        {
            parameters.Add(p => p.Disclosure, disclosure);
            if (value is not null)
            {
                parameters.Add(p => p.Value, value);
            }
        });

    private static string Token(IRenderedComponent<RedactedField> rendered)
        => rendered.Find("[data-testid=\"redacted-field\"]").GetAttribute("data-fc-disclosure") ?? string.Empty;
}
