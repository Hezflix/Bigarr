using System.Globalization;
using Bigarr.Domain.Events;
using Bigarr.Domain.Requests;

namespace Bigarr.Domain.Notifications;

/// <summary>
/// Which deliveries one event makes for one endpoint: its subscription, its tags, in the Radarr
/// format its view and whether Radarr has a word for the event, in the Discord format whether a message is worth
/// posting. Pure: the dispatcher passes the versions' tags.
/// </summary>
public static class WebhookRouting
{
    /// <summary>Radarr's <c>WebhookEventType</c> for each Bigarr event it has a counterpart for.</summary>
    private static readonly Dictionary<string, string> RadarrTypes = new (Type Event, string Radarr)[]
    {
        (typeof(ReleaseGrabbed), "Grab"),
        (typeof(FileImported), "Download"),
        (typeof(FileUpgraded), "Download"),
        (typeof(FileRenamed), "Rename"),
        (typeof(MovieAdded), "MovieAdded"),
        (typeof(MovieDeleted), "MovieDelete"),
        (typeof(FileDeleted), "MovieFileDelete"),
        (typeof(HealthIssueRaised), "Health"),
        (typeof(HealthIssueResolved), "HealthRestored"),
        (typeof(ImportFailed), "ManualInteractionRequired"),
        (typeof(TestEvent), "Test"),
    }.ToDictionary(e => DomainEventCatalog.NameOf(e.Event), e => e.Radarr, StringComparer.Ordinal);

    /// <summary>Radarr's event type for a Bigarr one, or null when the Radarr format does not send it.</summary>
    public static string? RadarrEventType(string eventType) => RadarrTypes.GetValueOrDefault(eventType);

    /// <summary>Sonarr's <c>WebhookEventType</c> for each Bigarr event it has a counterpart for (series events, health, test).</summary>
    private static readonly Dictionary<string, string> SonarrTypes = new (Type Event, string Sonarr)[]
    {
        (typeof(EpisodeGrabbed), "Grab"),
        (typeof(EpisodeFileImported), "Download"),
        (typeof(EpisodeFileRenamed), "Rename"),
        (typeof(SeriesAdded), "SeriesAdd"),
        (typeof(SeriesDeleted), "SeriesDelete"),
        (typeof(EpisodeFileDeleted), "EpisodeFileDelete"),
        (typeof(HealthIssueRaised), "Health"),
        (typeof(HealthIssueResolved), "HealthRestored"),
        (typeof(EpisodeImportFailed), "ManualInteractionRequired"),
        (typeof(TestEvent), "Test"),
    }.ToDictionary(e => DomainEventCatalog.NameOf(e.Event), e => e.Sonarr, StringComparer.Ordinal);

    /// <summary>Sonarr's event type for a Bigarr one, or null when the Sonarr format does not send it.</summary>
    public static string? SonarrEventType(string eventType) => SonarrTypes.GetValueOrDefault(eventType);

    /// <summary>
    /// What Radarr's Discord connection posts, plus what Bigarr adds and a human wants to read: the failures, and a
    /// version added, deleted or made the default. A version's settings changing stays out of the channel: it fires on
    /// every monitoring, profile or tag edit, once per version in a bulk edit.
    /// </summary>
    private static readonly HashSet<string> DiscordTypes = new[]
    {
        typeof(ReleaseGrabbed), typeof(FileImported), typeof(FileUpgraded), typeof(FileRenamed), typeof(MovieAdded), typeof(MovieDeleted),
        typeof(FileDeleted), typeof(HealthIssueRaised), typeof(HealthIssueResolved), typeof(ImportFailed), typeof(DownloadFailed), typeof(TestEvent),
        typeof(VersionAdded), typeof(VersionDeleted), typeof(DefaultVersionChanged),
        typeof(EpisodeGrabbed), typeof(EpisodeFileImported), typeof(EpisodeFileRenamed), typeof(SeriesAdded), typeof(SeriesDeleted),
        typeof(EpisodeFileDeleted), typeof(EpisodeImportFailed), typeof(EpisodeDownloadFailed), typeof(SeriesVersionDeleted),
        typeof(RequestCreated), typeof(RequestApproved), typeof(RequestDeclined), typeof(RequestAvailable), typeof(RequestFailed),
        typeof(IssueCreated), typeof(IssueCommented), typeof(IssueResolved), typeof(IssueReopened),
    }.Select(DomainEventCatalog.NameOf).ToHashSet(StringComparer.Ordinal);

    /// <summary>True when the Discord format posts a message for the event type.</summary>
    public static bool SentToDiscord(string eventType) => DiscordTypes.Contains(eventType);

    /// <summary>
    /// True when the Discord format posts a message for this event. A request approved at once posts once, as Seerr's
    /// "automatically approved", from its approval: its creation stays quiet.
    /// </summary>
    public static bool SentToDiscord(DomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        return SentToDiscord(domainEvent.Type) && domainEvent is not RequestCreated { AutoApproved: true };
    }

    /// <summary>The versions an event is about. Empty when it is about no film: health, test, a download nothing matched.</summary>
    public static IReadOnlyList<VersionRef> Subjects(DomainEvent domainEvent) => domainEvent switch
    {
        MovieAdded e => [e.Version],
        VersionAdded e => [e.Version],
        VersionUpdated e => [e.Version],
        MovieDeleted e => e.Versions ?? [],
        VersionDeleted e => [e.Version],
        ReleaseGrabbed e => [e.Version],
        FileImported e => [e.Version],
        FileUpgraded e => [e.Version],
        DownloadFailed { Version: { } version } => [version],
        ImportFailed { Version: { } version } => [version],
        FileDeleted e => [e.Version],
        FileRenamed e => [e.Version],
        DefaultVersionChanged e => e.PreviousDefault is null ? [e.NewDefault] : [e.NewDefault, e.PreviousDefault],
        _ => [],
    };

    /// <summary>The series versions an event is about. Empty for film events, health and test.</summary>
    public static IReadOnlyList<SeriesVersionRef> SeriesSubjects(DomainEvent domainEvent) => domainEvent switch
    {
        SeriesAdded e => [e.Version],
        SeriesDeleted e => e.Versions ?? [],
        SeriesVersionDeleted e => [e.Version],
        SeriesVersionAdded e => [e.Version],
        SeriesVersionUpdated e => [e.Version],
        SeriesDefaultVersionChanged e => e.PreviousDefault is null ? [e.NewDefault] : [e.NewDefault, e.PreviousDefault],
        EpisodeGrabbed e => [e.Version],
        EpisodeFileImported e => [e.Version],
        EpisodeFileRenamed e => [e.Version],
        EpisodeFileDeleted e => [e.Version],
        EpisodeDownloadFailed { Version: { } version } => [version],
        EpisodeImportFailed { Version: { } version } => [version],
        _ => [],
    };

    private static readonly HashSet<string> FilmTypes = new[]
    {
        typeof(MovieAdded), typeof(VersionAdded), typeof(VersionUpdated), typeof(MovieDeleted), typeof(VersionDeleted), typeof(ReleaseGrabbed),
        typeof(FileImported), typeof(FileUpgraded), typeof(DownloadFailed), typeof(ImportFailed), typeof(FileDeleted), typeof(FileRenamed),
        typeof(DefaultVersionChanged),
    }.Select(DomainEventCatalog.NameOf).ToHashSet(StringComparer.Ordinal);

    private static readonly HashSet<string> SeriesTypes = new[]
    {
        typeof(SeriesAdded), typeof(SeriesDeleted), typeof(SeriesVersionDeleted), typeof(SeriesVersionAdded), typeof(SeriesVersionUpdated),
        typeof(SeriesDefaultVersionChanged), typeof(EpisodeGrabbed), typeof(EpisodeFileImported), typeof(EpisodeFileRenamed), typeof(EpisodeFileDeleted),
        typeof(EpisodeDownloadFailed), typeof(EpisodeImportFailed),
    }.Select(DomainEventCatalog.NameOf).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The side of the library an event type is always about; null for one that can be about either (requests, issues)
    /// or neither (health, test).
    /// </summary>
    public static NotificationMedia? MediaOf(string eventType) =>
        FilmTypes.Contains(eventType) ? NotificationMedia.Films : SeriesTypes.Contains(eventType) ? NotificationMedia.Series : null;

    /// <summary>The side this event is about: its type's, else what its request or issue asks about; null for health and test.</summary>
    public static NotificationMedia? MediaOf(DomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        var asked = domainEvent switch
        {
            RequestCreated e => e.Request.MediaType,
            RequestApproved e => e.Request.MediaType,
            RequestDeclined e => e.Request.MediaType,
            RequestAvailable e => e.Request.MediaType,
            RequestFailed e => e.Request.MediaType,
            IssueCreated e => e.Issue.MediaType,
            IssueCommented e => e.Issue.MediaType,
            IssueResolved e => e.Issue.MediaType,
            IssueReopened e => e.Issue.MediaType,
            _ => (RequestMediaType?)null,
        };
        return asked switch
        {
            RequestMediaType.Movie => NotificationMedia.Films,
            RequestMediaType.Series => NotificationMedia.Series,
            _ => MediaOf(domainEvent.Type),
        };
    }

    /// <summary>True when the endpoint hears about this side of the library; an event about neither reaches every endpoint.</summary>
    public static bool Hears(NotificationEndpoint endpoint, NotificationMedia? media)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        return endpoint.Media == NotificationMedia.All || media is null || media == endpoint.Media;
    }

    /// <summary>
    /// Health, test, requests and issues: a request is about a title the library may not have yet, an issue carries no
    /// version (its snapshot keeps library ids out of reach of the reporter), so neither has a tag to filter on.
    /// </summary>
    private static readonly HashSet<string> FilmlessTypes = new[]
        {
            typeof(HealthIssueRaised), typeof(HealthIssueResolved), typeof(TestEvent),
            typeof(RequestCreated), typeof(RequestApproved), typeof(RequestDeclined), typeof(RequestAvailable), typeof(RequestFailed),
            typeof(IssueCreated), typeof(IssueCommented), typeof(IssueResolved), typeof(IssueReopened),
        }
        .Select(DomainEventCatalog.NameOf)
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>Health, health restored and test concern no film: an endpoint's tags do not filter them, like in Radarr. Requests and issues neither.</summary>
    public static bool IgnoresTags(string eventType) => FilmlessTypes.Contains(eventType);

    public static bool IgnoresTags(DomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        return IgnoresTags(domainEvent.Type);
    }

    /// <summary>
    /// What gathers this event with others into one delivery for this endpoint, or null when it goes alone. Only the
    /// Discord format gathers, and only episode imports: a season pack imports one file at a time and would post one
    /// message per episode. The imports of one grab gather; without a grab (a manual import, a scan) those of one
    /// season. Sonarr's and Bigarr's formats keep one delivery per file, as Sonarr sends them and machines expect.
    /// </summary>
    public static string? GroupKey(NotificationEndpoint endpoint, DomainEvent? domainEvent)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (endpoint.Format != WebhookFormat.Discord || domainEvent is not EpisodeFileImported imported)
        {
            return null;
        }

        var batch = imported.GrabId is { } grab
            ? $"grab:{grab.ToString(CultureInfo.InvariantCulture)}"
            : $"season:{(imported.Episodes.Count == 0 ? -1 : imported.Episodes[0].SeasonNumber).ToString(CultureInfo.InvariantCulture)}";
        return $"{imported.Type}:{imported.Version.Id.ToString(CultureInfo.InvariantCulture)}:{batch}";
    }

    /// <summary>
    /// One entry per delivery to create, empty when the endpoint gets nothing. <c>null</c> is a delivery about the
    /// event as a whole; a version id is a Radarr-format delivery whose Radarr movie is that version. A film-level
    /// event matches the tags when any of its versions does; in the Radarr format each version is judged on its own,
    /// since each one is a separate Radarr movie. A Discord endpoint is routed like a Bigarr one, one message per event.
    /// </summary>
    /// <param name="domainEvent">The parsed payload; null when its type is no longer in the catalogue.</param>
    /// <param name="tagsOf">The tag ids of a version the event is about.</param>
    /// <param name="seriesTagsOf">The tag ids of a series version the event is about; none when null.</param>
    public static List<int?> Deliveries(NotificationEndpoint endpoint, string eventType, DomainEvent? domainEvent, Func<VersionRef, IEnumerable<int>> tagsOf, Func<SeriesVersionRef, IEnumerable<int>>? seriesTagsOf = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(tagsOf);
        seriesTagsOf ??= v => (v.Tags ?? []).Select(t => t.Id);

        if (!endpoint.Subscribes(eventType) || !Hears(endpoint, domainEvent is null ? MediaOf(eventType) : MediaOf(domainEvent)))
        {
            return [];
        }

        if (endpoint.Format == WebhookFormat.Sonarr)
        {
            if (domainEvent is null || SonarrEventType(eventType) is null)
            {
                return [];
            }

            if (IgnoresTags(domainEvent))
            {
                return [null];
            }

            // Each series version is a Sonarr series: judged on its own, through the endpoint's view and tags.
            return SeriesSubjects(domainEvent)
                .Where(v => endpoint.View.Sees(v.Name, v.IsDefault) && endpoint.Matches(seriesTagsOf(v)))
                .Select(v => (int?)v.Id)
                .Distinct()
                .ToList();
        }

        if (endpoint.Format == WebhookFormat.Radarr)
        {
            if (domainEvent is null || RadarrEventType(eventType) is null)
            {
                return [];
            }

            if (IgnoresTags(domainEvent))
            {
                return [null];
            }

            // An event without a film (an import that matched nothing) has no Radarr movie to describe: not sent.
            return Subjects(domainEvent)
                .Where(v => endpoint.View.Sees(v.Name, v.IsDefault) && endpoint.Matches(tagsOf(v)))
                .Select(v => (int?)v.Id)
                .Distinct()
                .ToList();
        }

        if (endpoint.Format == WebhookFormat.Discord && (domainEvent is null || !SentToDiscord(domainEvent)))
        {
            return [];
        }

        if (endpoint.Tags.Count == 0 || (domainEvent is not null && IgnoresTags(domainEvent)))
        {
            return [null];
        }

        return domainEvent is not null && (Subjects(domainEvent).Any(v => endpoint.Matches(tagsOf(v))) || SeriesSubjects(domainEvent).Any(v => endpoint.Matches(seriesTagsOf(v))))
            ? [null]
            : [];
    }
}
