using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Bigarr.Api.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The whole schema in one step. It replaces the 61 migrations up to HeldReleaseInfoUrl and carries that
    /// migration's id (see the designer file), so a database that already ran them skips it. See SchemaBaseline.
    /// </summary>
    public partial class Baseline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AcquisitionTargets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Monitored = table.Column<bool>(type: "INTEGER", nullable: false),
                    LastSearchAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    SearchAttempts = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AcquisitionTargets", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CustomFormats",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    IncludeWhenRenaming = table.Column<bool>(type: "INTEGER", nullable: false),
                    SpecificationsJson = table.Column<string>(type: "TEXT", nullable: false),
                    TrashId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    TrashScoresJson = table.Column<string>(type: "TEXT", nullable: true),
                    Note = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomFormats", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DiscoverSliders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Value = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    Position = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DiscoverSliders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DownloadClients",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Implementation = table.Column<int>(type: "INTEGER", nullable: false),
                    Enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    Host = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    Port = table.Column<int>(type: "INTEGER", nullable: false),
                    UseSsl = table.Column<bool>(type: "INTEGER", nullable: false),
                    UrlBase = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Username = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Password = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    Category = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    SeriesCategory = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false, defaultValue: "bigarr-tv"),
                    AddPaused = table.Column<bool>(type: "INTEGER", nullable: false),
                    Priority = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DownloadClients", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ExternalLoginProviders",
                columns: table => new
                {
                    Provider = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Enabled = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalLoginProviders", x => x.Provider);
                });

            migrationBuilder.CreateTable(
                name: "FollowedRadarrs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Url = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    ApiKey = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    VersionName = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ProfileMap = table.Column<string>(type: "TEXT", nullable: false),
                    RootFolderMap = table.Column<string>(type: "TEXT", nullable: false),
                    ImportTags = table.Column<bool>(type: "INTEGER", nullable: false),
                    KeepMonitored = table.Column<bool>(type: "INTEGER", nullable: false),
                    IncludeMoviesWithoutFile = table.Column<bool>(type: "INTEGER", nullable: false),
                    Enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    HistoryCheckpoint = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastSyncAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastSummary = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    LastError = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    LastErrorAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastWebhookAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastWebhookEvent = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FollowedRadarrs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FollowedSonarrs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Url = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    ApiKey = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    VersionName = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ProfileMap = table.Column<string>(type: "TEXT", nullable: false),
                    RootFolderMap = table.Column<string>(type: "TEXT", nullable: false),
                    FormatMap = table.Column<string>(type: "TEXT", nullable: false),
                    OwnedFormats = table.Column<string>(type: "TEXT", nullable: false),
                    ImportTags = table.Column<bool>(type: "INTEGER", nullable: false),
                    KeepMonitored = table.Column<bool>(type: "INTEGER", nullable: false),
                    Enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    HistoryCheckpoint = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastSyncAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastSummary = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    LastError = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    LastErrorAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastWebhookAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastWebhookEvent = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FollowedSonarrs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Indexers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Implementation = table.Column<int>(type: "INTEGER", nullable: false),
                    BaseUrl = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                    ApiPath = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    ApiKey = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    Categories = table.Column<string>(type: "TEXT", nullable: false),
                    TvCategories = table.Column<string>(type: "TEXT", nullable: false),
                    AnimeCategories = table.Column<string>(type: "TEXT", nullable: false),
                    Priority = table.Column<int>(type: "INTEGER", nullable: false),
                    EnableRss = table.Column<bool>(type: "INTEGER", nullable: false),
                    EnableAutomaticSearch = table.Column<bool>(type: "INTEGER", nullable: false),
                    EnableInteractiveSearch = table.Column<bool>(type: "INTEGER", nullable: false),
                    MinimumSeeders = table.Column<int>(type: "INTEGER", nullable: false),
                    SeedRatio = table.Column<double>(type: "REAL", nullable: true),
                    SeedTimeMinutes = table.Column<int>(type: "INTEGER", nullable: true),
                    SeasonPackSeedTimeMinutes = table.Column<int>(type: "INTEGER", nullable: true),
                    RateLimitSeconds = table.Column<int>(type: "INTEGER", nullable: false),
                    ProwlarrId = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Indexers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InstanceSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    PlexClientIdentifier = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    PlexNewAccounts = table.Column<bool>(type: "INTEGER", nullable: false),
                    DiscoverFourKVersion = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    BackupIntervalDays = table.Column<int>(type: "INTEGER", nullable: true),
                    BackupRetentionDays = table.Column<int>(type: "INTEGER", nullable: true),
                    DefaultPermissions_AutoApproveFilms = table.Column<bool>(type: "INTEGER", nullable: false),
                    DefaultPermissions_AutoApproveSeries = table.Column<bool>(type: "INTEGER", nullable: false),
                    DefaultPermissions_ReportIssues = table.Column<bool>(type: "INTEGER", nullable: false),
                    DefaultPermissions_Request4K = table.Column<bool>(type: "INTEGER", nullable: false),
                    DefaultPermissions_RequestFilms = table.Column<bool>(type: "INTEGER", nullable: false),
                    DefaultPermissions_RequestSeries = table.Column<bool>(type: "INTEGER", nullable: false),
                    DefaultQuota_FilmDays = table.Column<int>(type: "INTEGER", nullable: false),
                    DefaultQuota_FilmLimit = table.Column<int>(type: "INTEGER", nullable: true),
                    DefaultQuota_SeasonDays = table.Column<int>(type: "INTEGER", nullable: false),
                    DefaultQuota_SeasonLimit = table.Column<int>(type: "INTEGER", nullable: true),
                    RequestDefaults_MovieFourKProfileId = table.Column<int>(type: "INTEGER", nullable: true),
                    RequestDefaults_MovieFourKRootFolderId = table.Column<int>(type: "INTEGER", nullable: true),
                    RequestDefaults_MovieProfileId = table.Column<int>(type: "INTEGER", nullable: true),
                    RequestDefaults_MovieRootFolderId = table.Column<int>(type: "INTEGER", nullable: true),
                    RequestDefaults_SeriesFourKProfileId = table.Column<int>(type: "INTEGER", nullable: true),
                    RequestDefaults_SeriesFourKRootFolderId = table.Column<int>(type: "INTEGER", nullable: true),
                    RequestDefaults_SeriesProfileId = table.Column<int>(type: "INTEGER", nullable: true),
                    RequestDefaults_SeriesRootFolderId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InstanceSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MediaManagement",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    RenameFiles = table.Column<bool>(type: "INTEGER", nullable: false),
                    FileNameTemplate = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    FolderNameTemplate = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    TransferMode = table.Column<int>(type: "INTEGER", nullable: false),
                    RecycleBinPath = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    RecycleBinRetentionDays = table.Column<int>(type: "INTEGER", nullable: false),
                    ImportExtraFiles = table.Column<bool>(type: "INTEGER", nullable: false),
                    ExtraFileExtensions = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    ReplaceIllegalCharacters = table.Column<bool>(type: "INTEGER", nullable: false),
                    ColonReplacement = table.Column<int>(type: "INTEGER", nullable: false),
                    SeasonPackUpgrade = table.Column<int>(type: "INTEGER", nullable: false),
                    SeasonPackUpgradeThreshold = table.Column<double>(type: "REAL", nullable: false),
                    AlignSeasonGroups = table.Column<bool>(type: "INTEGER", nullable: false),
                    AlignSeasonGroupsSince = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RenameEpisodes = table.Column<bool>(type: "INTEGER", nullable: false),
                    SeriesFolderTemplate = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false, defaultValue: "{Series TitleYear}"),
                    SeasonFolderTemplate = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false, defaultValue: "Season {season}"),
                    SpecialsFolderName = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false, defaultValue: "Specials"),
                    StandardEpisodeTemplate = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false, defaultValue: "{Series Title} - S{season:00}E{episode:00} - {Episode Title} {Quality Full}"),
                    DailyEpisodeTemplate = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false, defaultValue: "{Series Title} - {Air-Date} - {Episode Title} {Quality Full}"),
                    AnimeEpisodeTemplate = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false, defaultValue: "{Series Title} - S{season:00}E{episode:00} - {Episode Title} {Quality Full}"),
                    MultiEpisodeStyle = table.Column<int>(type: "INTEGER", nullable: false),
                    SeriesReplaceIllegalCharacters = table.Column<bool>(type: "INTEGER", nullable: false),
                    AutoAddSeriesFilms = table.Column<bool>(type: "INTEGER", nullable: false),
                    SeriesColonReplacement = table.Column<int>(type: "INTEGER", nullable: false),
                    SeriesCustomColonReplacement = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false, defaultValue: "")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MediaManagement", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MediaServers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    Url = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    Token = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    PathMappings = table.Column<string>(type: "TEXT", nullable: false),
                    LastRefreshAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastError = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    LastErrorAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PlayHistoryCheckedUntil = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MediaServers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MovieExclusions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TmdbId = table.Column<int>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    Year = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovieExclusions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "NotificationEndpoints",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Url = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: false),
                    Secret = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                    Enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    Events = table.Column<string>(type: "TEXT", nullable: false),
                    Format = table.Column<int>(type: "INTEGER", nullable: false),
                    Media = table.Column<int>(type: "INTEGER", nullable: false),
                    View = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Discord = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationEndpoints", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OutboxEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Type = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Payload = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    DispatchedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutboxEvents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PendingRepairs",
                columns: table => new
                {
                    Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PendingRepairs", x => x.Name);
                });

            migrationBuilder.CreateTable(
                name: "PlaybackSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    MinimumPlay = table.Column<int>(type: "INTEGER", nullable: false),
                    MinimumPlayUnit = table.Column<int>(type: "INTEGER", nullable: false),
                    WatchedPercent = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlaybackSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "QualityDefinitions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Source = table.Column<int>(type: "INTEGER", nullable: false),
                    Resolution = table.Column<int>(type: "INTEGER", nullable: false),
                    Modifier = table.Column<int>(type: "INTEGER", nullable: false),
                    MinSize = table.Column<double>(type: "REAL", nullable: true),
                    PreferredSize = table.Column<double>(type: "REAL", nullable: true),
                    MaxSize = table.Column<double>(type: "REAL", nullable: true),
                    SeriesMinSize = table.Column<double>(type: "REAL", nullable: true),
                    SeriesPreferredSize = table.Column<double>(type: "REAL", nullable: true),
                    SeriesMaxSize = table.Column<double>(type: "REAL", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QualityDefinitions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "QualityProfiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Items = table.Column<string>(type: "TEXT", nullable: false),
                    Cutoff = table.Column<int>(type: "INTEGER", nullable: false),
                    UpgradeAllowed = table.Column<bool>(type: "INTEGER", nullable: false),
                    MinFormatScore = table.Column<int>(type: "INTEGER", nullable: false),
                    CutoffFormatScore = table.Column<int>(type: "INTEGER", nullable: false),
                    MinUpgradeFormatScore = table.Column<int>(type: "INTEGER", nullable: false),
                    PreferredLanguage = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                    IsSystem = table.Column<bool>(type: "INTEGER", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QualityProfiles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ReleaseSightings",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    IndexerId = table.Column<int>(type: "INTEGER", nullable: true),
                    IndexerName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Guid = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    InfoHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    SeenAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PublishDate = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    TmdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    TvdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    Episodes = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    UnmatchedReason = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                    AttributedVersion = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Verdicts = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReleaseSightings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RootFolders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Path = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RootFolders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SceneNames",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TvdbId = table.Column<int>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    CleanTitle = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    SceneSeasonNumber = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SceneNames", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ScheduledJobs",
                columns: table => new
                {
                    Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    LastRunAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastDurationMs = table.Column<int>(type: "INTEGER", nullable: true),
                    LastSucceeded = table.Column<bool>(type: "INTEGER", nullable: true),
                    LastSummary = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    LastError = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    NextRunAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScheduledJobs", x => x.Name);
                });

            migrationBuilder.CreateTable(
                name: "SeriesExclusions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TvdbId = table.Column<int>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeriesExclusions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StandingHealthIssues",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Source = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Type = table.Column<int>(type: "INTEGER", nullable: false),
                    Message = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: false),
                    Key = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    RaisedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StandingHealthIssues", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Tags",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Label = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Tags", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Users",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Username = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PasswordHash = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    Role = table.Column<int>(type: "INTEGER", nullable: false),
                    DisabledAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastLoginAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    DiscordUserId = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    DiscordMentions = table.Column<string>(type: "TEXT", nullable: true),
                    SourceRef = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Permissions_AutoApproveFilms = table.Column<bool>(type: "INTEGER", nullable: false),
                    Permissions_AutoApproveSeries = table.Column<bool>(type: "INTEGER", nullable: false),
                    Permissions_ReportIssues = table.Column<bool>(type: "INTEGER", nullable: false),
                    Permissions_Request4K = table.Column<bool>(type: "INTEGER", nullable: false),
                    Permissions_RequestFilms = table.Column<bool>(type: "INTEGER", nullable: false),
                    Permissions_RequestSeries = table.Column<bool>(type: "INTEGER", nullable: false),
                    Quota_FilmDays = table.Column<int>(type: "INTEGER", nullable: false),
                    Quota_FilmLimit = table.Column<int>(type: "INTEGER", nullable: true),
                    Quota_SeasonDays = table.Column<int>(type: "INTEGER", nullable: false),
                    Quota_SeasonLimit = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Users", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Blocklist",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TargetId = table.Column<int>(type: "INTEGER", nullable: false),
                    ReleaseGuid = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    InfoHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    SourceTitle = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    IndexerId = table.Column<int>(type: "INTEGER", nullable: true),
                    IndexerName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Blocklist", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Blocklist_AcquisitionTargets_TargetId",
                        column: x => x.TargetId,
                        principalTable: "AcquisitionTargets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Blocklist_Indexers_IndexerId",
                        column: x => x.IndexerId,
                        principalTable: "Indexers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Grabs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    IndexerId = table.Column<int>(type: "INTEGER", nullable: true),
                    IndexerName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    DownloadClientId = table.Column<int>(type: "INTEGER", nullable: true),
                    DownloadClientName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    DownloadId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    ReleaseTitle = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    ReleaseGuid = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    InfoHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Size = table.Column<long>(type: "INTEGER", nullable: false),
                    IndexerFlags = table.Column<int>(type: "INTEGER", nullable: false),
                    Protocol = table.Column<int>(type: "INTEGER", nullable: false),
                    GrabbedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Numbering = table.Column<int>(type: "INTEGER", nullable: true),
                    QualityOverride = table.Column<int>(type: "INTEGER", nullable: true),
                    LanguagesOverride = table.Column<string>(type: "TEXT", nullable: true),
                    ReleaseGroupOverride = table.Column<string>(type: "TEXT", nullable: true),
                    EpisodesOverridden = table.Column<bool>(type: "INTEGER", nullable: false),
                    Interactive = table.Column<bool>(type: "INTEGER", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    State = table.Column<int>(type: "INTEGER", nullable: false),
                    StatusMessages = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Grabs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Grabs_DownloadClients_DownloadClientId",
                        column: x => x.DownloadClientId,
                        principalTable: "DownloadClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Grabs_Indexers_IndexerId",
                        column: x => x.IndexerId,
                        principalTable: "Indexers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "MediaServerUsers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    MediaServerId = table.Column<int>(type: "INTEGER", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    DisplayName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    ThumbUrl = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    IsOwner = table.Column<bool>(type: "INTEGER", nullable: false),
                    KeepHistory = table.Column<bool>(type: "INTEGER", nullable: false),
                    OnServer = table.Column<bool>(type: "INTEGER", nullable: true),
                    OnServerCheckedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    FirstSeenAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MediaServerUsers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MediaServerUsers_MediaServers_MediaServerId",
                        column: x => x.MediaServerId,
                        principalTable: "MediaServers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WebhookDeliveries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    EventId = table.Column<long>(type: "INTEGER", nullable: false),
                    EndpointId = table.Column<int>(type: "INTEGER", nullable: false),
                    EventType = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    VersionId = table.Column<int>(type: "INTEGER", nullable: true),
                    GroupKey = table.Column<string>(type: "TEXT", maxLength: 160, nullable: true),
                    GroupedEventIds = table.Column<string>(type: "TEXT", nullable: true),
                    Attempts = table.Column<int>(type: "INTEGER", nullable: false),
                    NextAttemptAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastAttemptAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    DeliveredAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastStatusCode = table.Column<int>(type: "INTEGER", nullable: true),
                    LastError = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WebhookDeliveries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WebhookDeliveries_NotificationEndpoints_EndpointId",
                        column: x => x.EndpointId,
                        principalTable: "NotificationEndpoints",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_WebhookDeliveries_OutboxEvents_EventId",
                        column: x => x.EventId,
                        principalTable: "OutboxEvents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProfileFormatScores",
                columns: table => new
                {
                    QualityProfileId = table.Column<int>(type: "INTEGER", nullable: false),
                    CustomFormatId = table.Column<int>(type: "INTEGER", nullable: false),
                    Score = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfileFormatScores", x => new { x.QualityProfileId, x.CustomFormatId });
                    table.ForeignKey(
                        name: "FK_ProfileFormatScores_CustomFormats_CustomFormatId",
                        column: x => x.CustomFormatId,
                        principalTable: "CustomFormats",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProfileFormatScores_QualityProfiles_QualityProfileId",
                        column: x => x.QualityProfileId,
                        principalTable: "QualityProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Movies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TmdbId = table.Column<int>(type: "INTEGER", nullable: false),
                    ImdbId = table.Column<string>(type: "TEXT", maxLength: 16, nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    OriginalTitle = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    SortTitle = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    Year = table.Column<int>(type: "INTEGER", nullable: true),
                    Runtime = table.Column<int>(type: "INTEGER", nullable: true),
                    Overview = table.Column<string>(type: "TEXT", nullable: true),
                    Certification = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    OriginalLanguage = table.Column<string>(type: "TEXT", maxLength: 8, nullable: true),
                    Genres = table.Column<string>(type: "TEXT", nullable: false),
                    Ratings = table.Column<string>(type: "TEXT", nullable: true),
                    AlternativeTitles = table.Column<string>(type: "TEXT", nullable: false),
                    TmdbStatus = table.Column<int>(type: "INTEGER", nullable: false),
                    InCinemasDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    DigitalReleaseDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    PhysicalReleaseDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    CollectionTmdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    Images = table.Column<string>(type: "TEXT", nullable: false),
                    DefaultRootFolderId = table.Column<int>(type: "INTEGER", nullable: false),
                    AddedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastMetadataRefreshAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Movies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Movies_RootFolders_DefaultRootFolderId",
                        column: x => x.DefaultRootFolderId,
                        principalTable: "RootFolders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Series",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TvdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    TmdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    ImdbId = table.Column<string>(type: "TEXT", maxLength: 16, nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    OriginalTitle = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    SortTitle = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    Year = table.Column<int>(type: "INTEGER", nullable: true),
                    Overview = table.Column<string>(type: "TEXT", nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    Network = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    Runtime = table.Column<int>(type: "INTEGER", nullable: true),
                    AirTime = table.Column<string>(type: "TEXT", maxLength: 16, nullable: true),
                    OriginalCountry = table.Column<string>(type: "TEXT", maxLength: 8, nullable: true),
                    OriginalLanguage = table.Column<string>(type: "TEXT", maxLength: 8, nullable: true),
                    NetworkCountry = table.Column<string>(type: "TEXT", maxLength: 8, nullable: true),
                    SeriesType = table.Column<int>(type: "INTEGER", nullable: false),
                    Ordering = table.Column<int>(type: "INTEGER", nullable: false),
                    EpisodeGroupId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    EpisodeGroupName = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    EpisodeGroupType = table.Column<int>(type: "INTEGER", nullable: true),
                    OrderOnlyEpisodes = table.Column<string>(type: "TEXT", nullable: false),
                    Genres = table.Column<string>(type: "TEXT", nullable: false),
                    AlternativeTitles = table.Column<string>(type: "TEXT", nullable: false),
                    Images = table.Column<string>(type: "TEXT", nullable: false),
                    FirstAired = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    LastAired = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    DefaultRootFolderId = table.Column<int>(type: "INTEGER", nullable: false),
                    AddedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastMetadataRefreshAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RefreshRefusedDetail = table.Column<string>(type: "TEXT", nullable: true),
                    UseSceneNumbering = table.Column<bool>(type: "INTEGER", nullable: false),
                    SceneNumberingRefreshedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Series", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Series_RootFolders_DefaultRootFolderId",
                        column: x => x.DefaultRootFolderId,
                        principalTable: "RootFolders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UnmappedFolders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    RootFolderId = table.Column<int>(type: "INTEGER", nullable: false),
                    RelativePath = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    FileCount = table.Column<int>(type: "INTEGER", nullable: false),
                    Reason = table.Column<int>(type: "INTEGER", nullable: false),
                    Detail = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    DiscoveredAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UnmappedFolders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UnmappedFolders_RootFolders_RootFolderId",
                        column: x => x.RootFolderId,
                        principalTable: "RootFolders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "IndexerTags",
                columns: table => new
                {
                    IndexerId = table.Column<int>(type: "INTEGER", nullable: false),
                    TagId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IndexerTags", x => new { x.IndexerId, x.TagId });
                    table.ForeignKey(
                        name: "FK_IndexerTags_Indexers_IndexerId",
                        column: x => x.IndexerId,
                        principalTable: "Indexers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_IndexerTags_Tags_TagId",
                        column: x => x.TagId,
                        principalTable: "Tags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "NotificationEndpointTags",
                columns: table => new
                {
                    EndpointId = table.Column<int>(type: "INTEGER", nullable: false),
                    TagId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationEndpointTags", x => new { x.EndpointId, x.TagId });
                    table.ForeignKey(
                        name: "FK_NotificationEndpointTags_NotificationEndpoints_EndpointId",
                        column: x => x.EndpointId,
                        principalTable: "NotificationEndpoints",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_NotificationEndpointTags_Tags_TagId",
                        column: x => x.TagId,
                        principalTable: "Tags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ApiKeys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    KeyHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    KeyPrefix = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Scope = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false, defaultValue: "Compat"),
                    CompatView = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastUsedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiKeys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApiKeys_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ExternalLogins",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Provider = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    ExternalUsername = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    Email = table.Column<string>(type: "TEXT", maxLength: 320, nullable: true),
                    ThumbUrl = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    LinkedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastLoginAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalLogins", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExternalLogins_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Issues",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Type = table.Column<int>(type: "INTEGER", nullable: false),
                    Scope = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    MediaType = table.Column<int>(type: "INTEGER", nullable: false),
                    TmdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    TvdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    Year = table.Column<int>(type: "INTEGER", nullable: true),
                    PosterUrl = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    MovieId = table.Column<int>(type: "INTEGER", nullable: true),
                    SeriesId = table.Column<int>(type: "INTEGER", nullable: true),
                    SeasonNumber = table.Column<int>(type: "INTEGER", nullable: true),
                    EpisodeId = table.Column<int>(type: "INTEGER", nullable: true),
                    EpisodeLabel = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                    VersionName = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    MovieVersionId = table.Column<int>(type: "INTEGER", nullable: true),
                    SeriesVersionId = table.Column<int>(type: "INTEGER", nullable: true),
                    File = table.Column<string>(type: "TEXT", nullable: true),
                    Message = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                    ReportedById = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ResolvedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ResolvedById = table.Column<int>(type: "INTEGER", nullable: true),
                    SourceRef = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Issues", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Issues_Users_ReportedById",
                        column: x => x.ReportedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Issues_Users_ResolvedById",
                        column: x => x.ResolvedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "MediaRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    MediaType = table.Column<int>(type: "INTEGER", nullable: false),
                    TmdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    TvdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    Year = table.Column<int>(type: "INTEGER", nullable: true),
                    PosterUrl = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    FourK = table.Column<bool>(type: "INTEGER", nullable: false),
                    Seasons = table.Column<string>(type: "TEXT", nullable: false),
                    AllSeasons = table.Column<bool>(type: "INTEGER", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    RequestedById = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    DecidedById = table.Column<int>(type: "INTEGER", nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    AutoApproved = table.Column<bool>(type: "INTEGER", nullable: false),
                    DeclineReason = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    Error = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    AddOptions = table.Column<string>(type: "TEXT", nullable: true),
                    QualityProfileId = table.Column<int>(type: "INTEGER", nullable: true),
                    RootFolderId = table.Column<int>(type: "INTEGER", nullable: true),
                    VersionName = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    MovieId = table.Column<int>(type: "INTEGER", nullable: true),
                    SeriesId = table.Column<int>(type: "INTEGER", nullable: true),
                    ForwardStatus = table.Column<int>(type: "INTEGER", nullable: false),
                    ForwardedTo = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    ForwardError = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    ForwardedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    AvailableAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    SourceRef = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MediaRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MediaRequests_Users_DecidedById",
                        column: x => x.DecidedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_MediaRequests_Users_RequestedById",
                        column: x => x.RequestedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GrabTargets",
                columns: table => new
                {
                    GrabId = table.Column<int>(type: "INTEGER", nullable: false),
                    TargetId = table.Column<int>(type: "INTEGER", nullable: false),
                    Active = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GrabTargets", x => new { x.GrabId, x.TargetId });
                    table.ForeignKey(
                        name: "FK_GrabTargets_AcquisitionTargets_TargetId",
                        column: x => x.TargetId,
                        principalTable: "AcquisitionTargets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GrabTargets_Grabs_GrabId",
                        column: x => x.GrabId,
                        principalTable: "Grabs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MovieTags",
                columns: table => new
                {
                    MovieId = table.Column<int>(type: "INTEGER", nullable: false),
                    TagId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovieTags", x => new { x.MovieId, x.TagId });
                    table.ForeignKey(
                        name: "FK_MovieTags_Movies_MovieId",
                        column: x => x.MovieId,
                        principalTable: "Movies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MovieTags_Tags_TagId",
                        column: x => x.TagId,
                        principalTable: "Tags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MovieVersions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    MovieId = table.Column<int>(type: "INTEGER", nullable: false),
                    SearchedOnAddAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Mode = table.Column<int>(type: "INTEGER", nullable: false),
                    QualityProfileId = table.Column<int>(type: "INTEGER", nullable: false),
                    Constraints = table.Column<string>(type: "TEXT", nullable: true),
                    IsDefault = table.Column<bool>(type: "INTEGER", nullable: false),
                    RootFolderId = table.Column<int>(type: "INTEGER", nullable: false),
                    FolderName = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    MinimumAvailability = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovieVersions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MovieVersions_AcquisitionTargets_Id",
                        column: x => x.Id,
                        principalTable: "AcquisitionTargets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MovieVersions_Movies_MovieId",
                        column: x => x.MovieId,
                        principalTable: "Movies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MovieVersions_QualityProfiles_QualityProfileId",
                        column: x => x.QualityProfileId,
                        principalTable: "QualityProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MovieVersions_RootFolders_RootFolderId",
                        column: x => x.RootFolderId,
                        principalTable: "RootFolders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Seasons",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SeriesId = table.Column<int>(type: "INTEGER", nullable: false),
                    SeasonNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Overview = table.Column<string>(type: "TEXT", nullable: true),
                    Images = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Seasons", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Seasons_Series_SeriesId",
                        column: x => x.SeriesId,
                        principalTable: "Series",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SeriesOrderChanges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SeriesId = table.Column<int>(type: "INTEGER", nullable: false),
                    From = table.Column<string>(type: "TEXT", nullable: false),
                    To = table.Column<string>(type: "TEXT", nullable: false),
                    AppliedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UndoneAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PreviousNumbers = table.Column<string>(type: "TEXT", nullable: false),
                    PreviousOrderOnly = table.Column<string>(type: "TEXT", nullable: false),
                    Moves = table.Column<string>(type: "TEXT", nullable: false),
                    UnmatchedFiles = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeriesOrderChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SeriesOrderChanges_Series_SeriesId",
                        column: x => x.SeriesId,
                        principalTable: "Series",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SeriesTags",
                columns: table => new
                {
                    SeriesId = table.Column<int>(type: "INTEGER", nullable: false),
                    TagId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeriesTags", x => new { x.SeriesId, x.TagId });
                    table.ForeignKey(
                        name: "FK_SeriesTags_Series_SeriesId",
                        column: x => x.SeriesId,
                        principalTable: "Series",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SeriesTags_Tags_TagId",
                        column: x => x.TagId,
                        principalTable: "Tags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SeriesVersions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SeriesId = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Mode = table.Column<int>(type: "INTEGER", nullable: false),
                    QualityProfileId = table.Column<int>(type: "INTEGER", nullable: false),
                    Constraints = table.Column<string>(type: "TEXT", nullable: true),
                    IsDefault = table.Column<bool>(type: "INTEGER", nullable: false),
                    Monitored = table.Column<bool>(type: "INTEGER", nullable: false),
                    SeasonFolder = table.Column<bool>(type: "INTEGER", nullable: false),
                    MonitorNewItems = table.Column<int>(type: "INTEGER", nullable: false),
                    RootFolderId = table.Column<int>(type: "INTEGER", nullable: false),
                    FolderName = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    SearchedOnAddAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeriesVersions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SeriesVersions_QualityProfiles_QualityProfileId",
                        column: x => x.QualityProfileId,
                        principalTable: "QualityProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SeriesVersions_RootFolders_RootFolderId",
                        column: x => x.RootFolderId,
                        principalTable: "RootFolders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SeriesVersions_Series_SeriesId",
                        column: x => x.SeriesId,
                        principalTable: "Series",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "IssueComments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    IssueId = table.Column<int>(type: "INTEGER", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    AuthorId = table.Column<int>(type: "INTEGER", nullable: true),
                    Message = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                    Action = table.Column<int>(type: "INTEGER", nullable: true),
                    Outcome = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                    Detail = table.Column<string>(type: "TEXT", maxLength: 4096, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EditedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    SourceRef = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IssueComments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IssueComments_Issues_IssueId",
                        column: x => x.IssueId,
                        principalTable: "Issues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_IssueComments_Users_AuthorId",
                        column: x => x.AuthorId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "MediaFiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    VersionId = table.Column<int>(type: "INTEGER", nullable: false),
                    RelativePath = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    Size = table.Column<long>(type: "INTEGER", nullable: false),
                    DateAdded = table.Column<DateTime>(type: "TEXT", nullable: false),
                    QualityId = table.Column<int>(type: "INTEGER", nullable: false),
                    RevisionVersion = table.Column<int>(type: "INTEGER", nullable: false),
                    RevisionReal = table.Column<int>(type: "INTEGER", nullable: false),
                    IsRepack = table.Column<bool>(type: "INTEGER", nullable: false),
                    Edition = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    ReleaseGroup = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    Languages = table.Column<string>(type: "TEXT", nullable: false),
                    IndexerFlags = table.Column<int>(type: "INTEGER", nullable: false),
                    GrabId = table.Column<int>(type: "INTEGER", nullable: true),
                    OriginalReleaseTitle = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    MediaInfo = table.Column<string>(type: "TEXT", nullable: true),
                    MediaInfoTriedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    MediaInfoFromArr = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MediaFiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MediaFiles_MovieVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "MovieVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MediaFiles_QualityDefinitions_QualityId",
                        column: x => x.QualityId,
                        principalTable: "QualityDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MediaServerItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    MediaServerId = table.Column<int>(type: "INTEGER", nullable: false),
                    RatingKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Guid = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    TmdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    ImdbId = table.Column<string>(type: "TEXT", maxLength: 16, nullable: true),
                    TvdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    OriginalTitle = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                    Year = table.Column<int>(type: "INTEGER", nullable: true),
                    DurationMs = table.Column<long>(type: "INTEGER", nullable: true),
                    CreditsStartMs = table.Column<long>(type: "INTEGER", nullable: true),
                    LibrarySectionId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    LibrarySectionTitle = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    ShowRatingKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    ShowGuid = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    ShowTitle = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                    ShowTmdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    ShowTvdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    ShowImdbId = table.Column<string>(type: "TEXT", maxLength: 16, nullable: true),
                    SeasonRatingKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    SeasonNumber = table.Column<int>(type: "INTEGER", nullable: true),
                    EpisodeNumber = table.Column<int>(type: "INTEGER", nullable: true),
                    MovieId = table.Column<int>(type: "INTEGER", nullable: true),
                    LinkedByHand = table.Column<bool>(type: "INTEGER", nullable: false),
                    LinkedVersionId = table.Column<int>(type: "INTEGER", nullable: true),
                    FirstSeenAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MediaServerItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MediaServerItems_MediaServers_MediaServerId",
                        column: x => x.MediaServerId,
                        principalTable: "MediaServers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MediaServerItems_MovieVersions_LinkedVersionId",
                        column: x => x.LinkedVersionId,
                        principalTable: "MovieVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_MediaServerItems_Movies_MovieId",
                        column: x => x.MovieId,
                        principalTable: "Movies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "MovieVersionTags",
                columns: table => new
                {
                    VersionId = table.Column<int>(type: "INTEGER", nullable: false),
                    TagId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovieVersionTags", x => new { x.VersionId, x.TagId });
                    table.ForeignKey(
                        name: "FK_MovieVersionTags_MovieVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "MovieVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MovieVersionTags_Tags_TagId",
                        column: x => x.TagId,
                        principalTable: "Tags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RadarrGrabs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    FollowedRadarrId = table.Column<int>(type: "INTEGER", nullable: false),
                    RadarrHistoryId = table.Column<int>(type: "INTEGER", nullable: false),
                    RadarrMovieId = table.Column<int>(type: "INTEGER", nullable: false),
                    TmdbId = table.Column<int>(type: "INTEGER", nullable: false),
                    MovieId = table.Column<int>(type: "INTEGER", nullable: true),
                    VersionId = table.Column<int>(type: "INTEGER", nullable: true),
                    MovieTitle = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    VersionName = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    GrabbedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ReleaseTitle = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    ReleaseGuid = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    InfoHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    DownloadId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    IndexerName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Size = table.Column<long>(type: "INTEGER", nullable: false),
                    PublishedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ReleaseSource = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    DownloadClient = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Quality = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    QualityId = table.Column<int>(type: "INTEGER", nullable: true),
                    RevisionVersion = table.Column<int>(type: "INTEGER", nullable: true),
                    ReleaseGroup = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    Languages = table.Column<string>(type: "TEXT", nullable: false),
                    CustomFormats = table.Column<string>(type: "TEXT", nullable: false),
                    CustomFormatScore = table.Column<int>(type: "INTEGER", nullable: true),
                    State = table.Column<int>(type: "INTEGER", nullable: false),
                    ResolvedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    BigarrVerdict = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RadarrGrabs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RadarrGrabs_FollowedRadarrs_FollowedRadarrId",
                        column: x => x.FollowedRadarrId,
                        principalTable: "FollowedRadarrs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RadarrGrabs_MovieVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "MovieVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_RadarrGrabs_Movies_MovieId",
                        column: x => x.MovieId,
                        principalTable: "Movies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ShadowPicks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    VersionId = table.Column<int>(type: "INTEGER", nullable: true),
                    MovieId = table.Column<int>(type: "INTEGER", nullable: true),
                    TmdbId = table.Column<int>(type: "INTEGER", nullable: false),
                    MovieTitle = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    VersionName = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Trigger = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PickedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastPickedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Picks = table.Column<int>(type: "INTEGER", nullable: false),
                    ReleaseTitle = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    ReleaseGuid = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    InfoHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    IndexerId = table.Column<int>(type: "INTEGER", nullable: true),
                    IndexerName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Size = table.Column<long>(type: "INTEGER", nullable: false),
                    Seeders = table.Column<int>(type: "INTEGER", nullable: true),
                    IndexerFlags = table.Column<int>(type: "INTEGER", nullable: false),
                    PublishDate = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    Quality = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    QualityId = table.Column<int>(type: "INTEGER", nullable: true),
                    RevisionVersion = table.Column<int>(type: "INTEGER", nullable: true),
                    ReleaseGroup = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    Languages = table.Column<string>(type: "TEXT", nullable: false),
                    CustomFormats = table.Column<string>(type: "TEXT", nullable: false),
                    CustomFormatScore = table.Column<int>(type: "INTEGER", nullable: false),
                    RadarrView = table.Column<string>(type: "TEXT", nullable: true),
                    RadarrViewAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShadowPicks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ShadowPicks_Indexers_IndexerId",
                        column: x => x.IndexerId,
                        principalTable: "Indexers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ShadowPicks_MovieVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "MovieVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ShadowPicks_Movies_MovieId",
                        column: x => x.MovieId,
                        principalTable: "Movies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Episodes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SeriesId = table.Column<int>(type: "INTEGER", nullable: false),
                    SeasonId = table.Column<int>(type: "INTEGER", nullable: false),
                    TvdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    TmdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    SeasonNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    EpisodeNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    AbsoluteEpisodeNumber = table.Column<int>(type: "INTEGER", nullable: true),
                    SceneSeasonNumber = table.Column<int>(type: "INTEGER", nullable: true),
                    SceneEpisodeNumber = table.Column<int>(type: "INTEGER", nullable: true),
                    SceneAbsoluteEpisodeNumber = table.Column<int>(type: "INTEGER", nullable: true),
                    UnverifiedSceneNumbering = table.Column<bool>(type: "INTEGER", nullable: false),
                    AirDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    AirDateUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    Overview = table.Column<string>(type: "TEXT", nullable: true),
                    Runtime = table.Column<int>(type: "INTEGER", nullable: true),
                    ImageUrl = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    OrderSeasonNumber = table.Column<int>(type: "INTEGER", nullable: true),
                    OrderEpisodeNumber = table.Column<int>(type: "INTEGER", nullable: true),
                    OrderAbsoluteNumber = table.Column<int>(type: "INTEGER", nullable: true),
                    IsMovie = table.Column<bool>(type: "INTEGER", nullable: false),
                    AirsAfterSeason = table.Column<int>(type: "INTEGER", nullable: true),
                    AirsBeforeSeason = table.Column<int>(type: "INTEGER", nullable: true),
                    AirsBeforeEpisode = table.Column<int>(type: "INTEGER", nullable: true),
                    MovieTmdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    MovieImdbId = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    MovieMatch = table.Column<int>(type: "INTEGER", nullable: false),
                    MovieCheckedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    MovieTitle = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    MovieYear = table.Column<int>(type: "INTEGER", nullable: true),
                    MovieDismissedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Episodes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Episodes_Seasons_SeasonId",
                        column: x => x.SeasonId,
                        principalTable: "Seasons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Episodes_Series_SeriesId",
                        column: x => x.SeriesId,
                        principalTable: "Series",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "HeldReleases",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    VersionId = table.Column<int>(type: "INTEGER", nullable: false),
                    SeriesId = table.Column<int>(type: "INTEGER", nullable: false),
                    EpisodeIds = table.Column<string>(type: "TEXT", nullable: false),
                    Episodes = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    Guid = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                    IndexerId = table.Column<int>(type: "INTEGER", nullable: true),
                    IndexerName = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    DownloadUrl = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                    MagnetUrl = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                    InfoHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    InfoUrl = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                    Size = table.Column<long>(type: "INTEGER", nullable: false),
                    Seeders = table.Column<int>(type: "INTEGER", nullable: true),
                    Flags = table.Column<int>(type: "INTEGER", nullable: false),
                    Protocol = table.Column<int>(type: "INTEGER", nullable: false),
                    PublishDate = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    Quality = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    CustomFormatScore = table.Column<int>(type: "INTEGER", nullable: false),
                    Numbering = table.Column<int>(type: "INTEGER", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    Source = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    HeldAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    DismissedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HeldReleases", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HeldReleases_SeriesVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "SeriesVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SeriesShadowPicks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    VersionId = table.Column<int>(type: "INTEGER", nullable: true),
                    SeriesId = table.Column<int>(type: "INTEGER", nullable: true),
                    TvdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    SeriesTitle = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    VersionName = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Trigger = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PickedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastPickedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Picks = table.Column<int>(type: "INTEGER", nullable: false),
                    ReleaseTitle = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    ReleaseGuid = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    InfoHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    IndexerId = table.Column<int>(type: "INTEGER", nullable: true),
                    IndexerName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Size = table.Column<long>(type: "INTEGER", nullable: false),
                    Seeders = table.Column<int>(type: "INTEGER", nullable: true),
                    IndexerFlags = table.Column<int>(type: "INTEGER", nullable: false),
                    PublishDate = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    Quality = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    QualityId = table.Column<int>(type: "INTEGER", nullable: true),
                    RevisionVersion = table.Column<int>(type: "INTEGER", nullable: true),
                    RevisionReal = table.Column<int>(type: "INTEGER", nullable: true),
                    IsRepack = table.Column<bool>(type: "INTEGER", nullable: false),
                    ReleaseGroup = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    SeasonGroup = table.Column<string>(type: "TEXT", nullable: true),
                    SeasonGroupRealigned = table.Column<bool>(type: "INTEGER", nullable: false),
                    Languages = table.Column<string>(type: "TEXT", nullable: false),
                    CustomFormats = table.Column<string>(type: "TEXT", nullable: false),
                    CustomFormatScore = table.Column<int>(type: "INTEGER", nullable: false),
                    FullSeason = table.Column<bool>(type: "INTEGER", nullable: false),
                    Numbering = table.Column<int>(type: "INTEGER", nullable: true),
                    SonarrView = table.Column<string>(type: "TEXT", nullable: true),
                    SonarrViewAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeriesShadowPicks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SeriesShadowPicks_Indexers_IndexerId",
                        column: x => x.IndexerId,
                        principalTable: "Indexers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SeriesShadowPicks_SeriesVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "SeriesVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SeriesShadowPicks_Series_SeriesId",
                        column: x => x.SeriesId,
                        principalTable: "Series",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "SeriesVersionOrderSeasons",
                columns: table => new
                {
                    VersionId = table.Column<int>(type: "INTEGER", nullable: false),
                    SeasonNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    KeepReleaseGroups = table.Column<bool>(type: "INTEGER", nullable: false),
                    PinnedReleaseGroup = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeriesVersionOrderSeasons", x => new { x.VersionId, x.SeasonNumber });
                    table.ForeignKey(
                        name: "FK_SeriesVersionOrderSeasons_SeriesVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "SeriesVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SeriesVersionSeasons",
                columns: table => new
                {
                    VersionId = table.Column<int>(type: "INTEGER", nullable: false),
                    SeasonId = table.Column<int>(type: "INTEGER", nullable: false),
                    Monitored = table.Column<bool>(type: "INTEGER", nullable: false),
                    KeepReleaseGroups = table.Column<bool>(type: "INTEGER", nullable: false),
                    PinnedReleaseGroup = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeriesVersionSeasons", x => new { x.VersionId, x.SeasonId });
                    table.ForeignKey(
                        name: "FK_SeriesVersionSeasons_Seasons_SeasonId",
                        column: x => x.SeasonId,
                        principalTable: "Seasons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SeriesVersionSeasons_SeriesVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "SeriesVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SeriesVersionTags",
                columns: table => new
                {
                    VersionId = table.Column<int>(type: "INTEGER", nullable: false),
                    TagId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeriesVersionTags", x => new { x.VersionId, x.TagId });
                    table.ForeignKey(
                        name: "FK_SeriesVersionTags_SeriesVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "SeriesVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SeriesVersionTags_Tags_TagId",
                        column: x => x.TagId,
                        principalTable: "Tags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SonarrGrabs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    FollowedSonarrId = table.Column<int>(type: "INTEGER", nullable: false),
                    SonarrHistoryId = table.Column<int>(type: "INTEGER", nullable: false),
                    SonarrSeriesId = table.Column<int>(type: "INTEGER", nullable: false),
                    TvdbId = table.Column<int>(type: "INTEGER", nullable: false),
                    SeriesId = table.Column<int>(type: "INTEGER", nullable: true),
                    VersionId = table.Column<int>(type: "INTEGER", nullable: true),
                    SeriesTitle = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    VersionName = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    GrabbedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ReleaseTitle = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    ReleaseGuid = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    InfoHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    DownloadId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    IndexerName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Size = table.Column<long>(type: "INTEGER", nullable: false),
                    PublishedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ReleaseSource = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    ReleaseType = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    DownloadClient = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Quality = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    QualityId = table.Column<int>(type: "INTEGER", nullable: true),
                    RevisionVersion = table.Column<int>(type: "INTEGER", nullable: true),
                    ReleaseGroup = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    Languages = table.Column<string>(type: "TEXT", nullable: false),
                    CustomFormats = table.Column<string>(type: "TEXT", nullable: false),
                    CustomFormatScore = table.Column<int>(type: "INTEGER", nullable: true),
                    FullSeason = table.Column<bool>(type: "INTEGER", nullable: false),
                    State = table.Column<int>(type: "INTEGER", nullable: false),
                    ResolvedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    BigarrVerdict = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SonarrGrabs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SonarrGrabs_FollowedSonarrs_FollowedSonarrId",
                        column: x => x.FollowedSonarrId,
                        principalTable: "FollowedSonarrs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SonarrGrabs_SeriesVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "SeriesVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SonarrGrabs_Series_SeriesId",
                        column: x => x.SeriesId,
                        principalTable: "Series",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "UnmatchedEpisodeFiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SeriesId = table.Column<int>(type: "INTEGER", nullable: false),
                    VersionId = table.Column<int>(type: "INTEGER", nullable: false),
                    RelativePath = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    Size = table.Column<long>(type: "INTEGER", nullable: false),
                    Reason = table.Column<int>(type: "INTEGER", nullable: false),
                    Detail = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    DiscoveredAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UnmatchedEpisodeFiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UnmatchedEpisodeFiles_SeriesVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "SeriesVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_UnmatchedEpisodeFiles_Series_SeriesId",
                        column: x => x.SeriesId,
                        principalTable: "Series",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ExtraFiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    MediaFileId = table.Column<int>(type: "INTEGER", nullable: false),
                    RelativePath = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    Extension = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Language = table.Column<string>(type: "TEXT", maxLength: 8, nullable: true),
                    Forced = table.Column<bool>(type: "INTEGER", nullable: false),
                    HearingImpaired = table.Column<bool>(type: "INTEGER", nullable: false),
                    DateAdded = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExtraFiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExtraFiles_MediaFiles_MediaFileId",
                        column: x => x.MediaFileId,
                        principalTable: "MediaFiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "History",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TargetId = table.Column<int>(type: "INTEGER", nullable: true),
                    MovieId = table.Column<int>(type: "INTEGER", nullable: true),
                    TmdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    MovieTitle = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    SeriesId = table.Column<int>(type: "INTEGER", nullable: true),
                    TvdbId = table.Column<int>(type: "INTEGER", nullable: true),
                    SeriesTitle = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    VersionName = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    EventType = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceTitle = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    IndexerId = table.Column<int>(type: "INTEGER", nullable: true),
                    IndexerName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    MediaFileId = table.Column<int>(type: "INTEGER", nullable: true),
                    Data = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_History", x => x.Id);
                    table.ForeignKey(
                        name: "FK_History_AcquisitionTargets_TargetId",
                        column: x => x.TargetId,
                        principalTable: "AcquisitionTargets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_History_Indexers_IndexerId",
                        column: x => x.IndexerId,
                        principalTable: "Indexers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_History_MediaFiles_MediaFileId",
                        column: x => x.MediaFileId,
                        principalTable: "MediaFiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_History_Movies_MovieId",
                        column: x => x.MovieId,
                        principalTable: "Movies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_History_Series_SeriesId",
                        column: x => x.SeriesId,
                        principalTable: "Series",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "PlaybackSessions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    MediaServerId = table.Column<int>(type: "INTEGER", nullable: false),
                    SessionKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ServerSessionId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    RatingKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    State = table.Column<int>(type: "INTEGER", nullable: false),
                    StartOffsetMs = table.Column<long>(type: "INTEGER", nullable: false),
                    ViewOffsetMs = table.Column<long>(type: "INTEGER", nullable: false),
                    MaxOffsetMs = table.Column<long>(type: "INTEGER", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PausedSince = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PausedSeconds = table.Column<int>(type: "INTEGER", nullable: false),
                    Details = table.Column<string>(type: "TEXT", nullable: false),
                    FilePath = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    MovieId = table.Column<int>(type: "INTEGER", nullable: true),
                    VersionId = table.Column<int>(type: "INTEGER", nullable: true),
                    VersionName = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlaybackSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlaybackSessions_MediaServerItems_ItemId",
                        column: x => x.ItemId,
                        principalTable: "MediaServerItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlaybackSessions_MediaServerUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "MediaServerUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlaybackSessions_MediaServers_MediaServerId",
                        column: x => x.MediaServerId,
                        principalTable: "MediaServers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Plays",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    StoppedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PlayedSeconds = table.Column<int>(type: "INTEGER", nullable: false),
                    PausedSeconds = table.Column<int>(type: "INTEGER", nullable: false),
                    MaxOffsetMs = table.Column<long>(type: "INTEGER", nullable: false),
                    DurationMs = table.Column<long>(type: "INTEGER", nullable: true),
                    Watched = table.Column<bool>(type: "INTEGER", nullable: false),
                    Source = table.Column<int>(type: "INTEGER", nullable: false),
                    MovieId = table.Column<int>(type: "INTEGER", nullable: true),
                    VersionId = table.Column<int>(type: "INTEGER", nullable: true),
                    VersionName = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plays", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Plays_MediaServerItems_ItemId",
                        column: x => x.ItemId,
                        principalTable: "MediaServerItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Plays_MediaServerUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "MediaServerUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Plays_MovieVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "MovieVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Plays_Movies_MovieId",
                        column: x => x.MovieId,
                        principalTable: "Movies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "SeriesMovieLinks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SeriesId = table.Column<int>(type: "INTEGER", nullable: false),
                    EpisodeId = table.Column<int>(type: "INTEGER", nullable: false),
                    MovieId = table.Column<int>(type: "INTEGER", nullable: false),
                    AfterSeason = table.Column<int>(type: "INTEGER", nullable: true),
                    BeforeSeason = table.Column<int>(type: "INTEGER", nullable: true),
                    PlacementSource = table.Column<int>(type: "INTEGER", nullable: false),
                    AutoAdded = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LinkError = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    LinkErrorAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    KeepSpecialFile = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeriesMovieLinks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SeriesMovieLinks_Episodes_EpisodeId",
                        column: x => x.EpisodeId,
                        principalTable: "Episodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SeriesMovieLinks_Movies_MovieId",
                        column: x => x.MovieId,
                        principalTable: "Movies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SeriesMovieLinks_Series_SeriesId",
                        column: x => x.SeriesId,
                        principalTable: "Series",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SeriesShadowPickEpisodes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PickId = table.Column<int>(type: "INTEGER", nullable: false),
                    TargetId = table.Column<int>(type: "INTEGER", nullable: true),
                    EpisodeId = table.Column<int>(type: "INTEGER", nullable: true),
                    SeasonNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    EpisodeNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    AbsoluteEpisodeNumber = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeriesShadowPickEpisodes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SeriesShadowPickEpisodes_AcquisitionTargets_TargetId",
                        column: x => x.TargetId,
                        principalTable: "AcquisitionTargets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SeriesShadowPickEpisodes_Episodes_EpisodeId",
                        column: x => x.EpisodeId,
                        principalTable: "Episodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SeriesShadowPickEpisodes_SeriesShadowPicks_PickId",
                        column: x => x.PickId,
                        principalTable: "SeriesShadowPicks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SonarrGrabEpisodes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    GrabId = table.Column<int>(type: "INTEGER", nullable: false),
                    SonarrHistoryId = table.Column<int>(type: "INTEGER", nullable: false),
                    SonarrEpisodeId = table.Column<int>(type: "INTEGER", nullable: false),
                    EpisodeId = table.Column<int>(type: "INTEGER", nullable: true),
                    SeasonNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    EpisodeNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    AbsoluteEpisodeNumber = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SonarrGrabEpisodes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SonarrGrabEpisodes_Episodes_EpisodeId",
                        column: x => x.EpisodeId,
                        principalTable: "Episodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SonarrGrabEpisodes_SonarrGrabs_GrabId",
                        column: x => x.GrabId,
                        principalTable: "SonarrGrabs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlayStreams",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PlayId = table.Column<int>(type: "INTEGER", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    StoppedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    StartOffsetMs = table.Column<long>(type: "INTEGER", nullable: false),
                    EndOffsetMs = table.Column<long>(type: "INTEGER", nullable: false),
                    PausedSeconds = table.Column<int>(type: "INTEGER", nullable: false),
                    FilePath = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    VersionId = table.Column<int>(type: "INTEGER", nullable: true),
                    ExternalKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    AudioDecision = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    Bandwidth = table.Column<int>(type: "INTEGER", nullable: true),
                    Decision = table.Column<int>(type: "INTEGER", nullable: true),
                    HardwareTranscode = table.Column<bool>(type: "INTEGER", nullable: true),
                    IpAddress = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Local = table.Column<bool>(type: "INTEGER", nullable: true),
                    PlayerDevice = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    PlayerId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    PlayerPlatform = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    PlayerPlatformVersion = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    PlayerProduct = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    PlayerTitle = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    Relayed = table.Column<bool>(type: "INTEGER", nullable: true),
                    Secure = table.Column<bool>(type: "INTEGER", nullable: true),
                    ServerFilePath = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    SourceAudioChannels = table.Column<int>(type: "INTEGER", nullable: true),
                    SourceAudioCodec = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    SourceBitrate = table.Column<int>(type: "INTEGER", nullable: true),
                    SourceContainer = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    SourceDynamicRange = table.Column<string>(type: "TEXT", maxLength: 16, nullable: true),
                    SourceVideoCodec = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    SourceVideoResolution = table.Column<string>(type: "TEXT", maxLength: 16, nullable: true),
                    StreamAudioChannels = table.Column<int>(type: "INTEGER", nullable: true),
                    StreamAudioCodec = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    StreamBitrate = table.Column<int>(type: "INTEGER", nullable: true),
                    StreamContainer = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    StreamVideoCodec = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    StreamVideoResolution = table.Column<string>(type: "TEXT", maxLength: 16, nullable: true),
                    SubtitleDecision = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    VideoDecision = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayStreams", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlayStreams_MovieVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "MovieVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_PlayStreams_Plays_PlayId",
                        column: x => x.PlayId,
                        principalTable: "Plays",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EpisodeFiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    VersionId = table.Column<int>(type: "INTEGER", nullable: false),
                    RelativePath = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    SeasonNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    Size = table.Column<long>(type: "INTEGER", nullable: false),
                    DateAdded = table.Column<DateTime>(type: "TEXT", nullable: false),
                    QualityId = table.Column<int>(type: "INTEGER", nullable: false),
                    RevisionVersion = table.Column<int>(type: "INTEGER", nullable: false),
                    RevisionReal = table.Column<int>(type: "INTEGER", nullable: false),
                    IsRepack = table.Column<bool>(type: "INTEGER", nullable: false),
                    ReleaseGroup = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    Languages = table.Column<string>(type: "TEXT", nullable: false),
                    IndexerFlags = table.Column<int>(type: "INTEGER", nullable: false),
                    GrabId = table.Column<int>(type: "INTEGER", nullable: true),
                    OriginalReleaseTitle = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    MediaInfo = table.Column<string>(type: "TEXT", nullable: true),
                    MediaInfoTriedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    MediaInfoFromArr = table.Column<bool>(type: "INTEGER", nullable: false),
                    SeriesMovieLinkId = table.Column<int>(type: "INTEGER", nullable: true),
                    LinkedFromPath = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    LinkedMediaFileId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EpisodeFiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EpisodeFiles_QualityDefinitions_QualityId",
                        column: x => x.QualityId,
                        principalTable: "QualityDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EpisodeFiles_SeriesMovieLinks_SeriesMovieLinkId",
                        column: x => x.SeriesMovieLinkId,
                        principalTable: "SeriesMovieLinks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_EpisodeFiles_SeriesVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "SeriesVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EpisodeExtraFiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    EpisodeFileId = table.Column<int>(type: "INTEGER", nullable: false),
                    RelativePath = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    Extension = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Language = table.Column<string>(type: "TEXT", maxLength: 8, nullable: true),
                    Forced = table.Column<bool>(type: "INTEGER", nullable: false),
                    HearingImpaired = table.Column<bool>(type: "INTEGER", nullable: false),
                    DateAdded = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EpisodeExtraFiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EpisodeExtraFiles_EpisodeFiles_EpisodeFileId",
                        column: x => x.EpisodeFileId,
                        principalTable: "EpisodeFiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EpisodeTargets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    VersionId = table.Column<int>(type: "INTEGER", nullable: false),
                    EpisodeId = table.Column<int>(type: "INTEGER", nullable: false),
                    EpisodeFileId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EpisodeTargets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EpisodeTargets_AcquisitionTargets_Id",
                        column: x => x.Id,
                        principalTable: "AcquisitionTargets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EpisodeTargets_EpisodeFiles_EpisodeFileId",
                        column: x => x.EpisodeFileId,
                        principalTable: "EpisodeFiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_EpisodeTargets_Episodes_EpisodeId",
                        column: x => x.EpisodeId,
                        principalTable: "Episodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EpisodeTargets_SeriesVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "SeriesVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "DiscoverSliders",
                columns: new[] { "Id", "Enabled", "Kind", "Position", "Title", "Value" },
                values: new object[,]
                {
                    { 1, true, "Trending", 0, null, null },
                    { 2, true, "PopularMovies", 1, null, null },
                    { 3, true, "MovieGenres", 2, null, null },
                    { 4, true, "UpcomingMovies", 3, null, null },
                    { 5, true, "Studios", 4, null, null },
                    { 6, true, "PopularSeries", 5, null, null },
                    { 7, true, "SeriesGenres", 6, null, null },
                    { 8, true, "UpcomingSeries", 7, null, null },
                    { 9, true, "Networks", 8, null, null }
                });

            migrationBuilder.CreateIndex(
                name: "IX_AcquisitionTargets_Kind_Monitored",
                table: "AcquisitionTargets",
                columns: new[] { "Kind", "Monitored" });

            migrationBuilder.CreateIndex(
                name: "IX_ApiKeys_KeyHash",
                table: "ApiKeys",
                column: "KeyHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApiKeys_UserId",
                table: "ApiKeys",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Blocklist_IndexerId",
                table: "Blocklist",
                column: "IndexerId");

            migrationBuilder.CreateIndex(
                name: "IX_Blocklist_InfoHash",
                table: "Blocklist",
                column: "InfoHash");

            migrationBuilder.CreateIndex(
                name: "IX_Blocklist_TargetId_ReleaseGuid",
                table: "Blocklist",
                columns: new[] { "TargetId", "ReleaseGuid" },
                unique: true,
                filter: "\"ReleaseGuid\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Blocklist_TargetId_SourceTitle",
                table: "Blocklist",
                columns: new[] { "TargetId", "SourceTitle" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomFormats_Name",
                table: "CustomFormats",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomFormats_TrashId",
                table: "CustomFormats",
                column: "TrashId",
                unique: true,
                filter: "\"TrashId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DownloadClients_Name",
                table: "DownloadClients",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EpisodeExtraFiles_EpisodeFileId",
                table: "EpisodeExtraFiles",
                column: "EpisodeFileId");

            migrationBuilder.CreateIndex(
                name: "IX_EpisodeFiles_QualityId",
                table: "EpisodeFiles",
                column: "QualityId");

            migrationBuilder.CreateIndex(
                name: "IX_EpisodeFiles_SeriesMovieLinkId",
                table: "EpisodeFiles",
                column: "SeriesMovieLinkId");

            migrationBuilder.CreateIndex(
                name: "IX_EpisodeFiles_VersionId_RelativePath",
                table: "EpisodeFiles",
                columns: new[] { "VersionId", "RelativePath" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Episodes_SeasonId",
                table: "Episodes",
                column: "SeasonId");

            migrationBuilder.CreateIndex(
                name: "IX_Episodes_SeriesId_AbsoluteEpisodeNumber",
                table: "Episodes",
                columns: new[] { "SeriesId", "AbsoluteEpisodeNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_Episodes_SeriesId_AirDate",
                table: "Episodes",
                columns: new[] { "SeriesId", "AirDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Episodes_SeriesId_OrderSeasonNumber_OrderEpisodeNumber",
                table: "Episodes",
                columns: new[] { "SeriesId", "OrderSeasonNumber", "OrderEpisodeNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_Episodes_SeriesId_SceneSeasonNumber_SceneEpisodeNumber",
                table: "Episodes",
                columns: new[] { "SeriesId", "SceneSeasonNumber", "SceneEpisodeNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_Episodes_SeriesId_SeasonNumber_EpisodeNumber",
                table: "Episodes",
                columns: new[] { "SeriesId", "SeasonNumber", "EpisodeNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_Episodes_TmdbId",
                table: "Episodes",
                column: "TmdbId");

            migrationBuilder.CreateIndex(
                name: "IX_Episodes_TvdbId",
                table: "Episodes",
                column: "TvdbId",
                unique: true,
                filter: "\"TvdbId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EpisodeTargets_EpisodeFileId",
                table: "EpisodeTargets",
                column: "EpisodeFileId");

            migrationBuilder.CreateIndex(
                name: "IX_EpisodeTargets_EpisodeId",
                table: "EpisodeTargets",
                column: "EpisodeId");

            migrationBuilder.CreateIndex(
                name: "IX_EpisodeTargets_VersionId_EpisodeId",
                table: "EpisodeTargets",
                columns: new[] { "VersionId", "EpisodeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalLogins_Provider_ExternalId",
                table: "ExternalLogins",
                columns: new[] { "Provider", "ExternalId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalLogins_UserId_Provider",
                table: "ExternalLogins",
                columns: new[] { "UserId", "Provider" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExtraFiles_MediaFileId",
                table: "ExtraFiles",
                column: "MediaFileId");

            migrationBuilder.CreateIndex(
                name: "IX_FollowedRadarrs_Name",
                table: "FollowedRadarrs",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FollowedSonarrs_Name",
                table: "FollowedSonarrs",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Grabs_DownloadClientId",
                table: "Grabs",
                column: "DownloadClientId");

            migrationBuilder.CreateIndex(
                name: "IX_Grabs_DownloadId",
                table: "Grabs",
                column: "DownloadId");

            migrationBuilder.CreateIndex(
                name: "IX_Grabs_IndexerId",
                table: "Grabs",
                column: "IndexerId");

            migrationBuilder.CreateIndex(
                name: "IX_Grabs_State",
                table: "Grabs",
                column: "State");

            migrationBuilder.CreateIndex(
                name: "IX_GrabTargets_TargetId",
                table: "GrabTargets",
                column: "TargetId");

            migrationBuilder.CreateIndex(
                name: "IX_GrabTargets_TargetId_Active",
                table: "GrabTargets",
                column: "TargetId",
                unique: true,
                filter: "\"Active\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_HeldReleases_SeriesId",
                table: "HeldReleases",
                column: "SeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_HeldReleases_VersionId_Guid",
                table: "HeldReleases",
                columns: new[] { "VersionId", "Guid" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_History_CreatedAt",
                table: "History",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_History_EventType",
                table: "History",
                column: "EventType");

            migrationBuilder.CreateIndex(
                name: "IX_History_IndexerId",
                table: "History",
                column: "IndexerId");

            migrationBuilder.CreateIndex(
                name: "IX_History_MediaFileId",
                table: "History",
                column: "MediaFileId");

            migrationBuilder.CreateIndex(
                name: "IX_History_MovieId",
                table: "History",
                column: "MovieId");

            migrationBuilder.CreateIndex(
                name: "IX_History_SeriesId",
                table: "History",
                column: "SeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_History_TargetId",
                table: "History",
                column: "TargetId");

            migrationBuilder.CreateIndex(
                name: "IX_Indexers_Name",
                table: "Indexers",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Indexers_ProwlarrId",
                table: "Indexers",
                column: "ProwlarrId",
                unique: true,
                filter: "\"ProwlarrId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_IndexerTags_TagId",
                table: "IndexerTags",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_IssueComments_AuthorId",
                table: "IssueComments",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_IssueComments_IssueId_CreatedAt",
                table: "IssueComments",
                columns: new[] { "IssueId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_IssueComments_SourceRef",
                table: "IssueComments",
                column: "SourceRef",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Issues_MediaType_TmdbId",
                table: "Issues",
                columns: new[] { "MediaType", "TmdbId" });

            migrationBuilder.CreateIndex(
                name: "IX_Issues_MovieId",
                table: "Issues",
                column: "MovieId");

            migrationBuilder.CreateIndex(
                name: "IX_Issues_ReportedById_CreatedAt",
                table: "Issues",
                columns: new[] { "ReportedById", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Issues_ResolvedById",
                table: "Issues",
                column: "ResolvedById");

            migrationBuilder.CreateIndex(
                name: "IX_Issues_SeriesId",
                table: "Issues",
                column: "SeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_Issues_SourceRef",
                table: "Issues",
                column: "SourceRef",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Issues_Status_CreatedAt",
                table: "Issues",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MediaFiles_QualityId",
                table: "MediaFiles",
                column: "QualityId");

            migrationBuilder.CreateIndex(
                name: "IX_MediaFiles_VersionId",
                table: "MediaFiles",
                column: "VersionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MediaRequests_DecidedById",
                table: "MediaRequests",
                column: "DecidedById");

            migrationBuilder.CreateIndex(
                name: "IX_MediaRequests_MediaType_TmdbId",
                table: "MediaRequests",
                columns: new[] { "MediaType", "TmdbId" });

            migrationBuilder.CreateIndex(
                name: "IX_MediaRequests_RequestedById_CreatedAt",
                table: "MediaRequests",
                columns: new[] { "RequestedById", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MediaRequests_SourceRef",
                table: "MediaRequests",
                column: "SourceRef",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MediaRequests_Status",
                table: "MediaRequests",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_MediaServerItems_LinkedVersionId",
                table: "MediaServerItems",
                column: "LinkedVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_MediaServerItems_MediaServerId_RatingKey",
                table: "MediaServerItems",
                columns: new[] { "MediaServerId", "RatingKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MediaServerItems_MovieId",
                table: "MediaServerItems",
                column: "MovieId");

            migrationBuilder.CreateIndex(
                name: "IX_MediaServerItems_ShowTvdbId",
                table: "MediaServerItems",
                column: "ShowTvdbId");

            migrationBuilder.CreateIndex(
                name: "IX_MediaServerItems_TmdbId",
                table: "MediaServerItems",
                column: "TmdbId");

            migrationBuilder.CreateIndex(
                name: "IX_MediaServers_Name",
                table: "MediaServers",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MediaServerUsers_MediaServerId_ExternalId",
                table: "MediaServerUsers",
                columns: new[] { "MediaServerId", "ExternalId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MovieExclusions_TmdbId",
                table: "MovieExclusions",
                column: "TmdbId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Movies_DefaultRootFolderId",
                table: "Movies",
                column: "DefaultRootFolderId");

            migrationBuilder.CreateIndex(
                name: "IX_Movies_ImdbId",
                table: "Movies",
                column: "ImdbId");

            migrationBuilder.CreateIndex(
                name: "IX_Movies_SortTitle",
                table: "Movies",
                column: "SortTitle");

            migrationBuilder.CreateIndex(
                name: "IX_Movies_TmdbId",
                table: "Movies",
                column: "TmdbId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MovieTags_TagId",
                table: "MovieTags",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_MovieVersions_MovieId_IsDefault",
                table: "MovieVersions",
                column: "MovieId",
                unique: true,
                filter: "\"IsDefault\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_MovieVersions_MovieId_Name",
                table: "MovieVersions",
                columns: new[] { "MovieId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MovieVersions_QualityProfileId",
                table: "MovieVersions",
                column: "QualityProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_MovieVersions_RootFolderId",
                table: "MovieVersions",
                column: "RootFolderId");

            migrationBuilder.CreateIndex(
                name: "IX_MovieVersionTags_TagId",
                table: "MovieVersionTags",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_NotificationEndpoints_Name",
                table: "NotificationEndpoints",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NotificationEndpointTags_TagId",
                table: "NotificationEndpointTags",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxEvents_DispatchedAt",
                table: "OutboxEvents",
                column: "DispatchedAt");

            migrationBuilder.CreateIndex(
                name: "IX_PlaybackSessions_ItemId",
                table: "PlaybackSessions",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_PlaybackSessions_MediaServerId_SessionKey",
                table: "PlaybackSessions",
                columns: new[] { "MediaServerId", "SessionKey" });

            migrationBuilder.CreateIndex(
                name: "IX_PlaybackSessions_UserId",
                table: "PlaybackSessions",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Plays_ItemId_UserId",
                table: "Plays",
                columns: new[] { "ItemId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_Plays_MovieId_StartedAt",
                table: "Plays",
                columns: new[] { "MovieId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Plays_MovieId_VersionId_StoppedAt",
                table: "Plays",
                columns: new[] { "MovieId", "VersionId", "StoppedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Plays_StartedAt",
                table: "Plays",
                column: "StartedAt");

            migrationBuilder.CreateIndex(
                name: "IX_Plays_UserId_StartedAt",
                table: "Plays",
                columns: new[] { "UserId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Plays_VersionId_StartedAt",
                table: "Plays",
                columns: new[] { "VersionId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PlayStreams_ExternalKey",
                table: "PlayStreams",
                column: "ExternalKey",
                unique: true,
                filter: "\"ExternalKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PlayStreams_PlayId",
                table: "PlayStreams",
                column: "PlayId");

            migrationBuilder.CreateIndex(
                name: "IX_PlayStreams_VersionId",
                table: "PlayStreams",
                column: "VersionId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileFormatScores_CustomFormatId",
                table: "ProfileFormatScores",
                column: "CustomFormatId");

            migrationBuilder.CreateIndex(
                name: "IX_QualityDefinitions_Name",
                table: "QualityDefinitions",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_QualityProfiles_Name",
                table: "QualityProfiles",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RadarrGrabs_DownloadId",
                table: "RadarrGrabs",
                column: "DownloadId");

            migrationBuilder.CreateIndex(
                name: "IX_RadarrGrabs_FollowedRadarrId_RadarrHistoryId",
                table: "RadarrGrabs",
                columns: new[] { "FollowedRadarrId", "RadarrHistoryId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RadarrGrabs_GrabbedAt",
                table: "RadarrGrabs",
                column: "GrabbedAt");

            migrationBuilder.CreateIndex(
                name: "IX_RadarrGrabs_MovieId",
                table: "RadarrGrabs",
                column: "MovieId");

            migrationBuilder.CreateIndex(
                name: "IX_RadarrGrabs_TmdbId_VersionName",
                table: "RadarrGrabs",
                columns: new[] { "TmdbId", "VersionName" });

            migrationBuilder.CreateIndex(
                name: "IX_RadarrGrabs_VersionId",
                table: "RadarrGrabs",
                column: "VersionId");

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseSightings_Guid",
                table: "ReleaseSightings",
                column: "Guid");

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseSightings_IndexerName_Guid",
                table: "ReleaseSightings",
                columns: new[] { "IndexerName", "Guid" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseSightings_InfoHash",
                table: "ReleaseSightings",
                column: "InfoHash");

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseSightings_Title",
                table: "ReleaseSightings",
                column: "Title");

            migrationBuilder.CreateIndex(
                name: "IX_RootFolders_Path",
                table: "RootFolders",
                column: "Path",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SceneNames_CleanTitle",
                table: "SceneNames",
                column: "CleanTitle");

            migrationBuilder.CreateIndex(
                name: "IX_SceneNames_TvdbId",
                table: "SceneNames",
                column: "TvdbId");

            migrationBuilder.CreateIndex(
                name: "IX_Seasons_SeriesId_SeasonNumber",
                table: "Seasons",
                columns: new[] { "SeriesId", "SeasonNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Series_DefaultRootFolderId",
                table: "Series",
                column: "DefaultRootFolderId");

            migrationBuilder.CreateIndex(
                name: "IX_Series_SortTitle",
                table: "Series",
                column: "SortTitle");

            migrationBuilder.CreateIndex(
                name: "IX_Series_TmdbId",
                table: "Series",
                column: "TmdbId",
                unique: true,
                filter: "\"TmdbId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Series_TvdbId",
                table: "Series",
                column: "TvdbId",
                unique: true,
                filter: "\"TvdbId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SeriesExclusions_TvdbId",
                table: "SeriesExclusions",
                column: "TvdbId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SeriesMovieLinks_EpisodeId",
                table: "SeriesMovieLinks",
                column: "EpisodeId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SeriesMovieLinks_MovieId",
                table: "SeriesMovieLinks",
                column: "MovieId");

            migrationBuilder.CreateIndex(
                name: "IX_SeriesMovieLinks_SeriesId",
                table: "SeriesMovieLinks",
                column: "SeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_SeriesOrderChanges_SeriesId_AppliedAt",
                table: "SeriesOrderChanges",
                columns: new[] { "SeriesId", "AppliedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SeriesShadowPickEpisodes_EpisodeId",
                table: "SeriesShadowPickEpisodes",
                column: "EpisodeId");

            migrationBuilder.CreateIndex(
                name: "IX_SeriesShadowPickEpisodes_PickId",
                table: "SeriesShadowPickEpisodes",
                column: "PickId");

            migrationBuilder.CreateIndex(
                name: "IX_SeriesShadowPickEpisodes_TargetId",
                table: "SeriesShadowPickEpisodes",
                column: "TargetId");

            migrationBuilder.CreateIndex(
                name: "IX_SeriesShadowPicks_IndexerId",
                table: "SeriesShadowPicks",
                column: "IndexerId");

            migrationBuilder.CreateIndex(
                name: "IX_SeriesShadowPicks_PickedAt",
                table: "SeriesShadowPicks",
                column: "PickedAt");

            migrationBuilder.CreateIndex(
                name: "IX_SeriesShadowPicks_SeriesId",
                table: "SeriesShadowPicks",
                column: "SeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_SeriesShadowPicks_TvdbId_VersionName",
                table: "SeriesShadowPicks",
                columns: new[] { "TvdbId", "VersionName" });

            migrationBuilder.CreateIndex(
                name: "IX_SeriesShadowPicks_VersionId_ReleaseGuid",
                table: "SeriesShadowPicks",
                columns: new[] { "VersionId", "ReleaseGuid" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SeriesTags_TagId",
                table: "SeriesTags",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_SeriesVersions_QualityProfileId",
                table: "SeriesVersions",
                column: "QualityProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_SeriesVersions_RootFolderId",
                table: "SeriesVersions",
                column: "RootFolderId");

            migrationBuilder.CreateIndex(
                name: "IX_SeriesVersions_SeriesId_IsDefault",
                table: "SeriesVersions",
                column: "SeriesId",
                unique: true,
                filter: "\"IsDefault\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_SeriesVersions_SeriesId_Name",
                table: "SeriesVersions",
                columns: new[] { "SeriesId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SeriesVersionSeasons_SeasonId",
                table: "SeriesVersionSeasons",
                column: "SeasonId");

            migrationBuilder.CreateIndex(
                name: "IX_SeriesVersionTags_TagId",
                table: "SeriesVersionTags",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_ShadowPicks_IndexerId",
                table: "ShadowPicks",
                column: "IndexerId");

            migrationBuilder.CreateIndex(
                name: "IX_ShadowPicks_MovieId",
                table: "ShadowPicks",
                column: "MovieId");

            migrationBuilder.CreateIndex(
                name: "IX_ShadowPicks_PickedAt",
                table: "ShadowPicks",
                column: "PickedAt");

            migrationBuilder.CreateIndex(
                name: "IX_ShadowPicks_TmdbId_VersionName",
                table: "ShadowPicks",
                columns: new[] { "TmdbId", "VersionName" });

            migrationBuilder.CreateIndex(
                name: "IX_ShadowPicks_VersionId_ReleaseGuid",
                table: "ShadowPicks",
                columns: new[] { "VersionId", "ReleaseGuid" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SonarrGrabEpisodes_EpisodeId",
                table: "SonarrGrabEpisodes",
                column: "EpisodeId");

            migrationBuilder.CreateIndex(
                name: "IX_SonarrGrabEpisodes_GrabId",
                table: "SonarrGrabEpisodes",
                column: "GrabId");

            migrationBuilder.CreateIndex(
                name: "IX_SonarrGrabs_DownloadId",
                table: "SonarrGrabs",
                column: "DownloadId");

            migrationBuilder.CreateIndex(
                name: "IX_SonarrGrabs_FollowedSonarrId_SonarrHistoryId",
                table: "SonarrGrabs",
                columns: new[] { "FollowedSonarrId", "SonarrHistoryId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SonarrGrabs_GrabbedAt",
                table: "SonarrGrabs",
                column: "GrabbedAt");

            migrationBuilder.CreateIndex(
                name: "IX_SonarrGrabs_SeriesId",
                table: "SonarrGrabs",
                column: "SeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_SonarrGrabs_TvdbId_VersionName",
                table: "SonarrGrabs",
                columns: new[] { "TvdbId", "VersionName" });

            migrationBuilder.CreateIndex(
                name: "IX_SonarrGrabs_VersionId",
                table: "SonarrGrabs",
                column: "VersionId");

            migrationBuilder.CreateIndex(
                name: "IX_Tags_Label",
                table: "Tags",
                column: "Label",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UnmappedFolders_RootFolderId_RelativePath",
                table: "UnmappedFolders",
                columns: new[] { "RootFolderId", "RelativePath" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UnmatchedEpisodeFiles_SeriesId",
                table: "UnmatchedEpisodeFiles",
                column: "SeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_UnmatchedEpisodeFiles_VersionId_RelativePath",
                table: "UnmatchedEpisodeFiles",
                columns: new[] { "VersionId", "RelativePath" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_SourceRef",
                table: "Users",
                column: "SourceRef",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_Username",
                table: "Users",
                column: "Username",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WebhookDeliveries_DeliveredAt_NextAttemptAt",
                table: "WebhookDeliveries",
                columns: new[] { "DeliveredAt", "NextAttemptAt" });

            migrationBuilder.CreateIndex(
                name: "IX_WebhookDeliveries_EndpointId_CreatedAt",
                table: "WebhookDeliveries",
                columns: new[] { "EndpointId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_WebhookDeliveries_EndpointId_GroupKey",
                table: "WebhookDeliveries",
                columns: new[] { "EndpointId", "GroupKey" });

            migrationBuilder.CreateIndex(
                name: "IX_WebhookDeliveries_EventId",
                table: "WebhookDeliveries",
                column: "EventId");

            // The decision filter of the Plays page. Outside the model: EF cannot index a complex property's column.
            migrationBuilder.CreateIndex(
                name: "IX_PlayStreams_Decision_PlayId",
                table: "PlayStreams",
                columns: new[] { "Decision", "PlayId" });

            // Queues the repair of plays that opened on a stale position: a startup task does it and removes the row.
            migrationBuilder.Sql($"INSERT INTO \"PendingRepairs\" (\"Name\") VALUES ('{Features.Playback.Persistence.StaleStartRepair.Name}');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApiKeys");

            migrationBuilder.DropTable(
                name: "Blocklist");

            migrationBuilder.DropTable(
                name: "DiscoverSliders");

            migrationBuilder.DropTable(
                name: "EpisodeExtraFiles");

            migrationBuilder.DropTable(
                name: "EpisodeTargets");

            migrationBuilder.DropTable(
                name: "ExternalLoginProviders");

            migrationBuilder.DropTable(
                name: "ExternalLogins");

            migrationBuilder.DropTable(
                name: "ExtraFiles");

            migrationBuilder.DropTable(
                name: "GrabTargets");

            migrationBuilder.DropTable(
                name: "HeldReleases");

            migrationBuilder.DropTable(
                name: "History");

            migrationBuilder.DropTable(
                name: "IndexerTags");

            migrationBuilder.DropTable(
                name: "InstanceSettings");

            migrationBuilder.DropTable(
                name: "IssueComments");

            migrationBuilder.DropTable(
                name: "MediaManagement");

            migrationBuilder.DropTable(
                name: "MediaRequests");

            migrationBuilder.DropTable(
                name: "MovieExclusions");

            migrationBuilder.DropTable(
                name: "MovieTags");

            migrationBuilder.DropTable(
                name: "MovieVersionTags");

            migrationBuilder.DropTable(
                name: "NotificationEndpointTags");

            migrationBuilder.DropTable(
                name: "PendingRepairs");

            migrationBuilder.DropTable(
                name: "PlaybackSessions");

            migrationBuilder.DropTable(
                name: "PlaybackSettings");

            migrationBuilder.DropTable(
                name: "PlayStreams");

            migrationBuilder.DropTable(
                name: "ProfileFormatScores");

            migrationBuilder.DropTable(
                name: "RadarrGrabs");

            migrationBuilder.DropTable(
                name: "ReleaseSightings");

            migrationBuilder.DropTable(
                name: "SceneNames");

            migrationBuilder.DropTable(
                name: "ScheduledJobs");

            migrationBuilder.DropTable(
                name: "SeriesExclusions");

            migrationBuilder.DropTable(
                name: "SeriesOrderChanges");

            migrationBuilder.DropTable(
                name: "SeriesShadowPickEpisodes");

            migrationBuilder.DropTable(
                name: "SeriesTags");

            migrationBuilder.DropTable(
                name: "SeriesVersionOrderSeasons");

            migrationBuilder.DropTable(
                name: "SeriesVersionSeasons");

            migrationBuilder.DropTable(
                name: "SeriesVersionTags");

            migrationBuilder.DropTable(
                name: "ShadowPicks");

            migrationBuilder.DropTable(
                name: "SonarrGrabEpisodes");

            migrationBuilder.DropTable(
                name: "StandingHealthIssues");

            migrationBuilder.DropTable(
                name: "UnmappedFolders");

            migrationBuilder.DropTable(
                name: "UnmatchedEpisodeFiles");

            migrationBuilder.DropTable(
                name: "WebhookDeliveries");

            migrationBuilder.DropTable(
                name: "EpisodeFiles");

            migrationBuilder.DropTable(
                name: "Grabs");

            migrationBuilder.DropTable(
                name: "MediaFiles");

            migrationBuilder.DropTable(
                name: "Issues");

            migrationBuilder.DropTable(
                name: "Plays");

            migrationBuilder.DropTable(
                name: "CustomFormats");

            migrationBuilder.DropTable(
                name: "FollowedRadarrs");

            migrationBuilder.DropTable(
                name: "SeriesShadowPicks");

            migrationBuilder.DropTable(
                name: "Tags");

            migrationBuilder.DropTable(
                name: "SonarrGrabs");

            migrationBuilder.DropTable(
                name: "NotificationEndpoints");

            migrationBuilder.DropTable(
                name: "OutboxEvents");

            migrationBuilder.DropTable(
                name: "SeriesMovieLinks");

            migrationBuilder.DropTable(
                name: "DownloadClients");

            migrationBuilder.DropTable(
                name: "QualityDefinitions");

            migrationBuilder.DropTable(
                name: "Users");

            migrationBuilder.DropTable(
                name: "MediaServerItems");

            migrationBuilder.DropTable(
                name: "MediaServerUsers");

            migrationBuilder.DropTable(
                name: "Indexers");

            migrationBuilder.DropTable(
                name: "FollowedSonarrs");

            migrationBuilder.DropTable(
                name: "SeriesVersions");

            migrationBuilder.DropTable(
                name: "Episodes");

            migrationBuilder.DropTable(
                name: "MovieVersions");

            migrationBuilder.DropTable(
                name: "MediaServers");

            migrationBuilder.DropTable(
                name: "Seasons");

            migrationBuilder.DropTable(
                name: "AcquisitionTargets");

            migrationBuilder.DropTable(
                name: "Movies");

            migrationBuilder.DropTable(
                name: "QualityProfiles");

            migrationBuilder.DropTable(
                name: "Series");

            migrationBuilder.DropTable(
                name: "RootFolders");
        }
    }
}
