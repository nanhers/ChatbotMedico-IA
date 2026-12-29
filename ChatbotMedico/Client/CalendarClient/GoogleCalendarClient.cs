using ChatbotMedico.Client.CalendarClient.Interfaces;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Calendar.v3;
using Google.Apis.Calendar.v3.Data;
using Google.Apis.Services;
using System.Net;

namespace ChatbotMedico.Client.CalendarClient;

public sealed class GoogleCalendarClient : ICalendarClient
{
    private readonly ILogger<GoogleCalendarClient> _logger;

    public GoogleCalendarClient(ILogger<GoogleCalendarClient> logger)
    {
        _logger = logger;
    }

    private async Task<CalendarService> CreateCalendarServiceAsync()
    {
        // ADC (Application Default Credentials): en Cloud Run usa Workload Identity.
        GoogleCredential credential = await GoogleCredential.GetApplicationDefaultAsync();
        if (credential.IsCreateScopedRequired)
        {
            credential = credential.CreateScoped(CalendarService.Scope.Calendar);
        }

        return new CalendarService(new BaseClientService.Initializer
        {
            HttpClientInitializer = credential,
            ApplicationName = "ChatbotMedico"
        });
    }

    public async Task<string> GetCalendarTimeZoneAsync(string calendarId)
    {
        if (string.IsNullOrWhiteSpace(calendarId))
        {
            throw new ArgumentException("calendarId es obligatorio.", nameof(calendarId));
        }

        CalendarService svc = await CreateCalendarServiceAsync();

        // Calendars.Get: obtiene el recurso calendario por ID y expone TimeZone.
        // Nota: CalendarList.* depende de que el calendario esté en la lista del usuario (suscrito/visible),
        // lo cual no siempre aplica para identidades sin UI (p. ej. service accounts en Cloud Run).
        Calendar cal = await svc.Calendars.Get(calendarId).ExecuteAsync();
        string tz = cal.TimeZone?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(tz))
        {
            throw new InvalidOperationException($"No se pudo resolver la zona horaria del calendario '{calendarId}'.");
        }

        return tz;
    }

    public async Task<IReadOnlyList<CalendarEventInfo>> ListEventsAsync(
        string calendarId,
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        string timeZone)
    {
        CalendarService svc = await CreateCalendarServiceAsync();

        EventsResource.ListRequest req = svc.Events.List(calendarId);
        req.SingleEvents = true;
        req.OrderBy = EventsResource.ListRequest.OrderByEnum.StartTime;
        req.TimeMinDateTimeOffset = windowStart;
        req.TimeMaxDateTimeOffset = windowEnd;
        req.TimeZone = timeZone;

        _logger.LogInformation(
            "Listando eventos en Google Calendar. calendarId={CalendarId} windowStart={WindowStart} windowEnd={WindowEnd} timeZone={TimeZone}",
            calendarId, windowStart, windowEnd, timeZone);

        Events result = await req.ExecuteAsync();
        IList<Event> items = result.Items ?? new List<Event>();

        List<CalendarEventInfo> mapped = new List<CalendarEventInfo>(items.Count);
        foreach (var ev in items)
        {
            CalendarEventInterval interval = MapEventToInterval(ev, timeZone);
            mapped.Add(new CalendarEventInfo(
                EventId: ev.Id ?? string.Empty,
                CalendarId: calendarId,
                Summary: ev.Summary,
                HtmlLink: ev.HtmlLink,
                Interval: interval,
                Description: ev.Description));
        }

        return mapped;
    }

    public async Task<IReadOnlyList<CalendarEventInterval>> QueryFreeBusyAsync(
        string calendarId,
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        string timeZone)
    {
        if (string.IsNullOrWhiteSpace(calendarId))
        {
            throw new ArgumentException("calendarId es obligatorio.", nameof(calendarId));
        }

        CalendarService svc = await CreateCalendarServiceAsync();

        FreeBusyRequest reqBody = new FreeBusyRequest
        {
            TimeMinDateTimeOffset = windowStart,
            TimeMaxDateTimeOffset = windowEnd,
            TimeZone = timeZone,
            Items = new List<FreeBusyRequestItem>
            {
                new() { Id = calendarId }
            }
        };

        // Inicio log freebussy
        _logger.LogInformation(
            "Consultando FreeBusy en Google Calendar. calendarId={CalendarId} windowStart={WindowStart} windowEnd={WindowEnd} timeZone={TimeZone}",
            calendarId, windowStart, windowEnd, timeZone);

        FreeBusyResponse resp = await svc.Freebusy.Query(reqBody).ExecuteAsync();

        if (resp.Calendars is null || !resp.Calendars.TryGetValue(calendarId, out FreeBusyCalendar? cal) || cal is null)
        {
            _logger.LogWarning(
                "FreeBusy: respuesta sin calendario. calendarId={CalendarId} hasCalendars={HasCalendars}",
                calendarId,
                resp.Calendars is not null);

            // Fin log freebussy
            return Array.Empty<CalendarEventInterval>();
        }

        IList<TimePeriod> busy = cal.Busy ?? new List<TimePeriod>();

        _logger.LogInformation(
            "FreeBusy: calendarId={CalendarId} busyCount={BusyCount}",
            calendarId,
            busy.Count);
        // Fin log freebussy
        List<CalendarEventInterval> mapped = new(busy.Count);

        foreach (TimePeriod p in busy)
        {
            if (p.StartDateTimeOffset is null || p.EndDateTimeOffset is null)
            {
                continue;
            }

            mapped.Add(new CalendarEventInterval(p.StartDateTimeOffset.Value, p.EndDateTimeOffset.Value));
        }

        return mapped;
    }

    public async Task<CalendarEventInfo> CreateEventAsync(
        string calendarId,
        string summary,
        string? description,
        DateTimeOffset start,
        DateTimeOffset end,
        string timeZone)
    {
        var svc = await CreateCalendarServiceAsync();

        Event ev = new Event
        {
            Summary = summary,
            Description = description,
            Start = new EventDateTime { DateTimeDateTimeOffset = start, TimeZone = timeZone },
            End = new EventDateTime { DateTimeDateTimeOffset = end, TimeZone = timeZone }
        };

        _logger.LogInformation(
            "Creando evento en Google Calendar. calendarId={CalendarId} start={Start} end={End} timeZone={TimeZone}",
            calendarId, start, end, timeZone);

        EventsResource.InsertRequest insert = svc.Events.Insert(ev, calendarId);
        Event created = await insert.ExecuteAsync();

        CalendarEventInterval interval = MapEventToInterval(created, timeZone);
        return new CalendarEventInfo(
            EventId: created.Id ?? string.Empty,
            CalendarId: calendarId,
            Summary: created.Summary,
            HtmlLink: created.HtmlLink,
            Interval: interval,
            Description: created.Description);
    }

    public async Task<CalendarEventInfo> PatchEventAsync(
        string calendarId,
        string eventId,
        DateTimeOffset start,
        DateTimeOffset end,
        string timeZone,
        bool sendNotifications,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(calendarId))
        {
            throw new ArgumentException("calendarId es obligatorio.", nameof(calendarId));
        }

        if (string.IsNullOrWhiteSpace(eventId))
        {
            throw new ArgumentException("eventId es obligatorio.", nameof(eventId));
        }

        var svc = await CreateCalendarServiceAsync();

        _logger.LogInformation(
            "Actualizando evento en Google Calendar. calendarId={CalendarId} eventId={EventId} start={Start} end={End} timeZone={TimeZone} sendNotifications={SendNotifications}",
            calendarId, eventId, start, end, timeZone, sendNotifications);

        try
        {
            Event partialEvent = new Event
            {
                Start = new EventDateTime { DateTimeDateTimeOffset = start, TimeZone = timeZone },
                End = new EventDateTime { DateTimeDateTimeOffset = end, TimeZone = timeZone }
            };

            EventsResource.PatchRequest patch = svc.Events.Patch(partialEvent, calendarId, eventId);

            if (!sendNotifications)
            {
                patch.SendUpdates = EventsResource.PatchRequest.SendUpdatesEnum.None;
            }

            Event updated = await patch.ExecuteAsync(ct);

            CalendarEventInterval interval = MapEventToInterval(updated, timeZone);
            return new CalendarEventInfo(
                EventId: updated.Id ?? string.Empty,
                CalendarId: calendarId,
                Summary: updated.Summary,
                HtmlLink: updated.HtmlLink,
                Interval: interval,
                Description: updated.Description);
        }
        catch (Google.GoogleApiException ex) when (ex.HttpStatusCode == HttpStatusCode.NotFound)
        {
            _logger.LogError(
                ex,
                "Evento no encontrado al actualizar en Google Calendar. calendarId={CalendarId} eventId={EventId} sendNotifications={SendNotifications}",
                calendarId, eventId, sendNotifications);

            throw new InvalidOperationException($"No existe el evento '{eventId}'.", ex);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error actualizando evento en Google Calendar. calendarId={CalendarId} eventId={EventId} sendNotifications={SendNotifications}",
                calendarId, eventId, sendNotifications);

            throw;
        }
    }

    public async Task DeleteEventAsync(string calendarId, string eventId, bool sendNotifications, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(calendarId))
        {
            throw new ArgumentException("calendarId es obligatorio.", nameof(calendarId));
        }

        if (string.IsNullOrWhiteSpace(eventId))
        {
            throw new ArgumentException("eventId es obligatorio.", nameof(eventId));
        }

        var svc = await CreateCalendarServiceAsync();

        _logger.LogInformation(
            "Eliminando evento en Google Calendar. calendarId={CalendarId} eventId={EventId} sendNotifications={SendNotifications}",
            calendarId, eventId, sendNotifications);

        try
        {
            EventsResource.DeleteRequest delete = svc.Events.Delete(calendarId, eventId);

            // Requisito: NO notificar.
            // El SDK expone SendUpdates en delete; usamos "none" como equivalente a no emails / no updates.
            if (!sendNotifications)
            {
                delete.SendUpdates = EventsResource.DeleteRequest.SendUpdatesEnum.None;
            }

            await delete.ExecuteAsync(ct);
        }
        catch (Google.GoogleApiException ex) when (ex.HttpStatusCode == System.Net.HttpStatusCode.NotFound)
        {
            _logger.LogError(
                ex,
                "Evento no encontrado al eliminar en Google Calendar. calendarId={CalendarId} eventId={EventId} sendNotifications={SendNotifications}",
                calendarId, eventId, sendNotifications);

            throw new InvalidOperationException($"No existe el evento '{eventId}'.", ex);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error eliminando evento en Google Calendar. calendarId={CalendarId} eventId={EventId} sendNotifications={SendNotifications}",
                calendarId, eventId, sendNotifications);

            throw;
        }
    }

    public async Task<CalendarEventInfo?> GetEventAsync(string calendarId, string eventId, string timeZone)
    {
        var svc = await CreateCalendarServiceAsync();

        _logger.LogInformation(
            "Obteniendo evento de Google Calendar. calendarId={CalendarId} eventId={EventId} timeZone={TimeZone}",
            calendarId, eventId, timeZone);

        try
        {
            EventsResource.GetRequest get = svc.Events.Get(calendarId, eventId);
            get.TimeZone = timeZone;
            Event ev = await get.ExecuteAsync();

            CalendarEventInterval interval = MapEventToInterval(ev, timeZone);
            return new CalendarEventInfo(
                EventId: ev.Id ?? string.Empty,
                CalendarId: calendarId,
                Summary: ev.Summary,
                HtmlLink: ev.HtmlLink,
                Interval: interval,
                Description: ev.Description);
        }
        catch (Google.GoogleApiException ex) when (ex.HttpStatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    private static CalendarEventInterval MapEventToInterval(Event ev, string timeZone)
    {
        // Reglas: cualquier bloqueo cuenta (all-day o con hora).
        // - Si viene dateTime, usamos DateTimeOffset.
        // - Si viene date (all-day), interpretamos [date 00:00, nextDate 00:00) en la zona indicada.

        if (ev.Start?.DateTimeDateTimeOffset is not null && ev.End?.DateTimeDateTimeOffset is not null)
        {
            return new CalendarEventInterval(ev.Start.DateTimeDateTimeOffset.Value, ev.End.DateTimeDateTimeOffset.Value);
        }

        if (!string.IsNullOrWhiteSpace(ev.Start?.Date) && !string.IsNullOrWhiteSpace(ev.End?.Date))
        {
            // Nota: validación mínima de timeZone (sin librerías). Si no se puede resolver, usamos UTC.
            TimeZoneInfo tz;
            try
            {
                tz = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
            }
            catch
            {
                tz = TimeZoneInfo.Utc;
            }

            DateOnly startDate = DateOnly.Parse(ev.Start.Date);
            DateOnly endDate = DateOnly.Parse(ev.End.Date);

            DateTime startLocal = startDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            DateTime endLocal = endDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);

            DateTimeOffset startOffset = new DateTimeOffset(startLocal, tz.GetUtcOffset(startLocal));
            DateTimeOffset endOffset = new DateTimeOffset(endLocal, tz.GetUtcOffset(endLocal));

            return new CalendarEventInterval(startOffset, endOffset);
        }

        // Fallback defensivo si viene incompleto.
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new CalendarEventInterval(now, now);
    }
}
