namespace Bigarr.Domain.Notifications;

/// <summary>
/// Which side of the library an endpoint hears about, so films and series can go to different channels. Requests
/// and issues follow what they are about; health and test reach every endpoint.
/// </summary>
public enum NotificationMedia
{
    All = 0,
    Films = 1,
    Series = 2,
}
