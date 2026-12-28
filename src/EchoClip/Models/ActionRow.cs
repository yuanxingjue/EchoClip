namespace EchoClip.Models;

public enum PaletteActionKind
{
    Paste,
    CopyOnly,
    TogglePin,
    TogglePreview,
    Delete,
}

public sealed class ActionRow
{
    public required PaletteActionKind Kind { get; init; }
    public required string Glyph { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }

    public override string ToString() => Title;
}
