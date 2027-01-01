using Microsoft.FluentUI.AspNetCore.Components;

using FluentIcons = Microsoft.FluentUI.AspNetCore.Components.Icons;

namespace Hexalith.Folders.UI.Components.Icons;

/// <summary>Fluent glyphs for disclosure and freshness states outside the shell status set.</summary>
public static class FoldersConsoleIcons
{
    /// <summary>Policy redaction.</summary>
    public static Icon LockClosed16() => new FluentIcons.Regular.Size16.LockClosed();

    /// <summary>Withheld evidence has no durable cleartext to reveal.</summary>
    public static Icon WithheldToken16() => new FluentIcons.Regular.Size16.Shield();

    /// <summary>Delayed evidence.</summary>
    public static Icon Clock16() => new FluentIcons.Regular.Size16.Clock();
}
