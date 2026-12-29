namespace ChatbotMedico.Client.CalendarClient.Interfaces;

public sealed record CalendarEventInterval(DateTimeOffset Start, DateTimeOffset End);

public sealed record CalendarEventInfo(
    string EventId,
    string CalendarId,
    string? Summary,
    string? HtmlLink,
    CalendarEventInterval Interval,
    string? Description);

public interface ICalendarClient
{
    Task<string> GetCalendarTimeZoneAsync(string calendarId);

    Task DeleteEventAsync(string calendarId, string eventId, bool sendNotifications, CancellationToken ct);

    Task<CalendarEventInfo> PatchEventAsync(
        string calendarId,
        string eventId,
        DateTimeOffset start,
        DateTimeOffset end,
        string timeZone,
        bool sendNotifications,
        CancellationToken ct);

    Task<IReadOnlyList<CalendarEventInfo>> ListEventsAsync(
        string calendarId,
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        string timeZone);

    Task<IReadOnlyList<CalendarEventInterval>> QueryFreeBusyAsync(
        string calendarId,
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        string timeZone);

    Task<CalendarEventInfo> CreateEventAsync(
        string calendarId,
        string summary,
        string? description,
        DateTimeOffset start,
        DateTimeOffset end,
        string timeZone);

    Task<CalendarEventInfo?> GetEventAsync(
        string calendarId,
        string eventId,
        string timeZone);
}
