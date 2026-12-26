namespace Bigarr.Api.Infrastructure;

/// <summary>Bound from the <c>Bigarr</c> configuration section (env: <c>Bigarr__ConfigDirectory</c>…).</summary>
public sealed class BigarrOptions
{
    public const string Section = "Bigarr";

    /// <summary>Holds the SQLite database, backups, image cache and session keys. <c>/config</c> in Docker.</summary>
    public string ConfigDirectory { get; set; } = "config";

    /// <summary>Password of the seeded admin on first start. When absent a random one is generated and logged once.</summary>
    public string? InitialAdminPassword { get; set; }

    public string DatabasePath => Path.Combine(ConfigDirectory, "bigarr.db");

    /// <summary>Whoever reads these keys can forge a session. Backups leave them out.</summary>
    public string SessionKeysDirectory => Path.Combine(ConfigDirectory, "keys");
}
