namespace Bigarr.Domain.Notifications;

/// <summary>
/// A Discord message the user rewrote: each text may carry <c>{placeholder}</c> tokens the event fills in
/// (<c>{title}</c>, <c>{quality}</c>, <c>{episode:00}</c>…). Plain substitution: an unknown token stays as it is, a
/// part that ends up empty is left out, a field whose placeholders are all empty goes, like Radarr's empty fields.
/// </summary>
/// <param name="Kind">Which message this replaces.</param>
/// <param name="Title">The embed's title; none when empty.</param>
/// <param name="Description">The text under the title; none when empty.</param>
/// <param name="Author">The line above the title; none when empty. <c>{author}</c> is the endpoint's author.</param>
/// <param name="Color">The bar's color, <c>0xRRGGBB</c>; null keeps the event's own (green on import, red on failure…).</param>
/// <param name="Thumbnail">The small image at the top right.</param>
/// <param name="Image">The large image under the fields.</param>
/// <param name="Fields">The fields, in order, at most 25 as Discord allows.</param>
public sealed record DiscordTemplate(
    DiscordMessageKind Kind,
    string? Title = null,
    string? Description = null,
    string? Author = null,
    int? Color = null,
    DiscordImageSlot Thumbnail = DiscordImageSlot.None,
    DiscordImageSlot Image = DiscordImageSlot.None,
    List<DiscordTemplateField>? Fields = null);

/// <summary>
/// One field of the message. A field with neither label nor value is a blank box: it keeps its place empty, so an
/// inline field after it starts lower (Size alone on its line, Languages on the next).
/// </summary>
/// <param name="Name">The field's label; it may hold placeholders too.</param>
/// <param name="Value">The field's text.</param>
/// <param name="Inline">Side by side with its inline neighbours, up to three on a line, rather than on its own line.</param>
public sealed record DiscordTemplateField(string Name, string Value, bool Inline = false)
{
    /// <summary>A blank box: no label and no value.</summary>
    public bool IsBlank() => string.IsNullOrWhiteSpace(Name) && string.IsNullOrWhiteSpace(Value);
}

/// <summary>Which of the title's images fills an image slot.</summary>
public enum DiscordImageSlot
{
    None = 0,
    Poster = 1,
    Fanart = 2,
}

/// <summary>
/// The Discord messages a template can rewrite. Stored by number: never renumber. The rest (renames, versions,
/// health, tests, deleted files) keep their fixed wording.
/// </summary>
public enum DiscordMessageKind
{
    MovieGrab = 0,
    MovieImport = 1,
    MovieImportFailed = 2,
    MovieDownloadFailed = 3,
    MovieAdded = 4,
    MovieDeleted = 5,
    EpisodeGrab = 6,
    EpisodeImport = 7,
    SeasonImport = 8,
    EpisodeImportFailed = 9,
    EpisodeDownloadFailed = 10,
    SeriesAdded = 11,
    SeriesDeleted = 12,
    Request = 13,
    Issue = 14,
    IssueComment = 15,
}
