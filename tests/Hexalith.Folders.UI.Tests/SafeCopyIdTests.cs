using Bunit;
using Hexalith.Folders.Tests.Shared.AuditLeakage;

using Hexalith.Folders.UI.Components;

using Microsoft.JSInterop;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.UI.Tests;

/// <summary>Verifies clipboard failures preserve the displayed read-only identifier.</summary>
public sealed class SafeCopyIdTests
{
    [Fact]
    public void SensitiveIdentifiersHaveNoCopyAffordance()
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        foreach (AuditLeakageSample sample in AuditLeakageCorpus.Samples)
        {
            foreach (string value in new[] { sample.Value, Uri.EscapeDataString(sample.Value), Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(sample.Value)) })
            {
                var rendered = ctx.Render<SafeCopyId>(p => p.Add(c => c.Value, value));
                rendered.FindAll("button, fluent-button, code").Count.ShouldBe(0, sample.Id);
                rendered.FindComponent<RedactedField>().Instance.Disclosure.ShouldBe(Services.FieldDisclosure.Redacted);
                rendered.Markup.Contains(value, StringComparison.Ordinal).ShouldBeFalse(sample.Id);
            }
        }

        ctx.JSInterop.Invocations.Count.ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClipboardFailure_KeepsIdentifierAvailable(bool disconnected)
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        ctx.JSInterop.SetupVoid("navigator.clipboard.writeText", _ => true)
            .SetException<Exception>(disconnected ? new JSDisconnectedException("Circuit closed.") : new JSException("Clipboard denied."));
        IRenderedComponent<SafeCopyId> rendered = ctx.Render<SafeCopyId>(p => p.Add(c => c.Value, "folder-1"));

        rendered.Find("[data-testid=\"safe-copy-button\"]").Click();

        rendered.Find("code").TextContent.ShouldBe("folder-1");
        rendered.ShouldHaveNoMutationAffordances();
    }
}
