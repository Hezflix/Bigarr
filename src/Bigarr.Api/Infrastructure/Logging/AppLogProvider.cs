namespace Bigarr.Api.Infrastructure.Logging;

/// <summary>
/// Sends what the app logs to <see cref="AppLogStore"/>, next to the console. The <c>Logging:LogLevel</c> settings
/// filter it like the console (alias <c>File</c> for its own levels).
/// </summary>
[ProviderAlias("File")]
public sealed class AppLogProvider(AppLogStore store) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new AppLogger(store, categoryName);

    public void Dispose()
    {
    }

    private sealed class AppLogger(AppLogStore store, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var message = formatter(state, exception);
            if (string.IsNullOrEmpty(message) && exception is null)
            {
                return;
            }

            var run = TaskLogScope.Current;
            store.Write(new AppLogEntry(store.Now, (AppLogLevel)(int)logLevel, category, message, exception?.ToString(), run?.Task, run?.RunId));
        }
    }
}
