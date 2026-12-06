using Bigarr.Api.Features.Server.Tasks;

namespace Bigarr.Api.Features.Library.Semantic;

public static class SemanticExtensions
{
    public static IServiceCollection AddBigarrSemanticSearch(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<SemanticOptions>(configuration.GetSection(SemanticOptions.Section));
        services.AddSingleton<SemanticIndex>();
        services.AddSingleton<IModelDownloader, HttpModelDownloader>();
        services.AddSingleton<ITextEmbedderLoader, E5EmbedderLoader>();
        services.AddHostedService<SemanticIndexRunner>();
        services.AddScoped<IScheduledJob, SemanticIndexJob>();

        // 120 MB from a CDN: the whole download may take a while on a slow line, but a stalled one must end.
        services.AddHttpClient(HttpModelDownloader.HttpClientName, http =>
        {
            http.Timeout = TimeSpan.FromMinutes(30);
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Bigarr/0.1 (+https://github.com/Hezflix/Bigarr)");
        });
        return services;
    }
}
