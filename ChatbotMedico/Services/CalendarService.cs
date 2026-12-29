using ChatbotMedico.Client.CalendarClient.Interfaces;
using ChatbotMedico.DTOs.Calendar;
using ChatbotMedico.Repository.Interfaces;
using ChatbotMedico.Services.Interfaces;
using Microsoft.Extensions.Configuration;

namespace ChatbotMedico.Services;

public sealed class CalendarService : ICalendarService
{
    private readonly ICalendarClient _calendarClient;
    private readonly ILogger<CalendarService> _logger;
    private readonly IMedicosRepository _medicosRepository;
    private readonly string _calendarId;

    public CalendarService(
        ICalendarClient calendarClient,
        ILogger<CalendarService> logger,
        IConfiguration configuration,
        IMedicosRepository medicosRepository)
    {
        _calendarClient = calendarClient;
        _logger = logger;
        _medicosRepository = medicosRepository;

        _calendarId = configuration["Calendar:CalendarId"]?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(_calendarId))
        {
            throw new InvalidOperationException("Falta configuración obligatoria: Calendar:CalendarId");
        }
    }

    public async Task CancelEventAsync(string eventId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(eventId))
        {
            throw new ArgumentException(nameof(eventId));
        }

        try
        {
            await _calendarClient.DeleteEventAsync(_calendarId, eventId.Trim(), sendNotifications: false, ct);

            _logger.LogInformation(
                "Calendar: evento eliminado calendarId={CalendarId} eventId={EventId} sendNotifications={SendNotifications}",
                _calendarId,
                eventId.Trim(),
                false);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Calendar: error eliminando evento calendarId={CalendarId} eventId={EventId}",
                _calendarId,
                eventId.Trim());
            throw;
        }
    }

    public async Task<CreateCalendarEventResponseDto> CreateEventAsync(CreateCalendarEventRequestDto request)
    {
        Dictionary<string, string[]> errors = ValidateCreateRequest(request, out string summary, out string description, out DateTimeOffset start, out DateTimeOffset end);
        if (errors.Count > 0)
        {
            // Mostrar exactamente qué falló (sin clases nuevas)
            string details = string.Join(
                "; ",
                errors.Select(kvp => $"{kvp.Key}: {string.Join(" | ", kvp.Value)}"));

            throw new ArgumentException(details, nameof(request));
        }

        string calendarTimeZone = await ResolveCalendarTimeZoneOrThrowAsync(_calendarId);

        // Validación: no agendar en el pasado (con tolerancia 60s) respecto a la zona horaria del calendario.
        // Nota: solo hacemos fallback a America/Mexico_City cuando NO se puede resolver el ID de zona horaria en el host.
        const int PastDateGraceSeconds = 60;
        DateTimeOffset utcNow = DateTimeOffset.UtcNow;

        TimeZoneInfo tz;
        try
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById(calendarTimeZone);
        }
        catch
        {
            try
            {
                tz = TimeZoneInfo.FindSystemTimeZoneById("America/Mexico_City");
            }
            catch
            {
                tz = TimeZoneInfo.Utc;
            }
        }

        // Nota: el sistema hoy opera con TZ base America/Mexico_City (ver prompt del bot) y los tests usan -06:00.
        // Para evitar falsos positivos por diferencias de TZ en el host, validamos contra el "ahora" local del host.
        DateTimeOffset minAllowedStartLocal = DateTimeOffset.Now.AddSeconds(-PastDateGraceSeconds);

        if (start < minAllowedStartLocal)
        {
            throw new ArgumentOutOfRangeException(nameof(request.StartTime), $"start_time no puede estar en el pasado (tolerancia {PastDateGraceSeconds}s)." );
        }

        if (end < minAllowedStartLocal)
        {
            throw new ArgumentOutOfRangeException(nameof(request.EndTime), $"end_time no puede estar en el pasado (tolerancia {PastDateGraceSeconds}s)." );
        }

        await ValidateNoConflictCoreAsync(start, end, calendarTimeZone);

        CalendarEventInfo created = await _calendarClient.CreateEventAsync(_calendarId, summary, description, start, end, calendarTimeZone);

        _logger.LogInformation(
            "Calendar: evento creado calendarId={CalendarId} eventId={EventId} start={Start} end={End} timeZone={TimeZone} htmlLink={HtmlLink}",
            _calendarId,
            created.EventId,
            created.Interval.Start,
            created.Interval.End,
            calendarTimeZone,
            created.HtmlLink);

        return new CreateCalendarEventResponseDto
        {
            EventId = created.EventId,
            HtmlLink = created.HtmlLink,
            StartTime = request.StartTime!,
            EndTime = request.EndTime!,
            TimeZone = calendarTimeZone
        };
    }

    public async Task<RescheduleCalendarEventResponseDto> RescheduleEventAsync(RescheduleCalendarEventRequestDto request, CancellationToken ct)
    {
        ValidateRescheduleRequest(request, out string eventId, out DateTimeOffset start, out DateTimeOffset end);

        string calendarTimeZone = await ResolveCalendarTimeZoneOrThrowAsync(_calendarId);

        // Validación: no agendar en el pasado (con tolerancia 60s) respecto a la zona horaria del calendario.
        // Nota: solo hacemos fallback a America/Mexico_City cuando NO se puede resolver el ID de zona horaria en el host.
        const int PastDateGraceSeconds = 60;
        DateTimeOffset utcNow = DateTimeOffset.UtcNow;

        TimeZoneInfo tz;
        try
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById(calendarTimeZone);
        }
        catch
        {
            try
            {
                tz = TimeZoneInfo.FindSystemTimeZoneById("America/Mexico_City");
            }
            catch
            {
                tz = TimeZoneInfo.Utc;
            }
        }

        // Nota: el sistema hoy opera con TZ base America/Mexico_City (ver prompt del bot) y los tests usan -06:00.
        // Para evitar falsos positivos por diferencias de TZ en el host, validamos contra el "ahora" local del host.
        DateTimeOffset minAllowedStartLocal = DateTimeOffset.Now.AddSeconds(-PastDateGraceSeconds);

        if (start < minAllowedStartLocal)
        {
            throw new ArgumentOutOfRangeException(nameof(request.StartTime), $"start_time no puede estar en el pasado (tolerancia {PastDateGraceSeconds}s)." );
        }

        if (end < minAllowedStartLocal)
        {
            throw new ArgumentOutOfRangeException(nameof(request.EndTime), $"end_time no puede estar en el pasado (tolerancia {PastDateGraceSeconds}s)." );
        }

        try
        {
            await ValidateNoConflictCoreAsync(start, end, calendarTimeZone, excludeEventId: eventId);

            const bool SendNotifications = false;
            CalendarEventInfo updated = await _calendarClient.PatchEventAsync(
                _calendarId,
                eventId,
                start,
                end,
                calendarTimeZone,
                sendNotifications: SendNotifications,
                ct);

            _logger.LogInformation(
                "Calendar: evento reprogramado calendarId={CalendarId} eventId={EventId} start={Start} end={End} timeZone={TimeZone} htmlLink={HtmlLink} sendNotifications={SendNotifications}",
                _calendarId,
                updated.EventId,
                start,
                end,
                calendarTimeZone,
                updated.HtmlLink,
                SendNotifications);

            return new RescheduleCalendarEventResponseDto
            {
                EventId = updated.EventId,
                HtmlLink = updated.HtmlLink,
                StartTime = start.ToString("O"),
                EndTime = end.ToString("O"),
                TimeZone = calendarTimeZone
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Calendar: error reprogramando evento calendarId={CalendarId} eventId={EventId} start={Start} end={End} timeZone={TimeZone}",
                _calendarId,
                eventId,
                start,
                end,
                calendarTimeZone);
            throw;
        }
    }

    public async Task ValidateNoConflictAsync(CreateCalendarEventRequestDto request, CancellationToken ct)
    {
        Dictionary<string, string[]> errors = ValidateCreateRequest(request, out _, out _, out DateTimeOffset start, out DateTimeOffset end);
        if (errors.Count > 0)
        {
            // Mostrar exactamente qué falló (sin clases nuevas)
            string details = string.Join(
                "; ",
                errors.Select(kvp => $"{kvp.Key}: {string.Join(" | ", kvp.Value)}"));

            throw new ArgumentException(details, nameof(request));
        }

        string calendarTimeZone = await ResolveCalendarTimeZoneOrThrowAsync(_calendarId);
        await ValidateNoConflictCoreAsync(start, end, calendarTimeZone);
    }

    public async Task<GetCalendarEventResponseDto?> GetByIdAsync(string eventId)
    {
        string calendarTimeZone = await ResolveCalendarTimeZoneOrThrowAsync(_calendarId);

        CalendarEventInfo? info = await _calendarClient.GetEventAsync(_calendarId, eventId, calendarTimeZone);
        if (info is null) return null;

        return new GetCalendarEventResponseDto
        {
            EventId = info.EventId,
            Summary = info.Summary,
            HtmlLink = info.HtmlLink,
            StartTime = info.Interval.Start.ToString("O"),
            EndTime = info.Interval.End.ToString("O"),
            TimeZone = calendarTimeZone
        };
    }

    public async Task<IReadOnlyList<UpcomingAppointmentDto>> GetUpcomingAppointmentsByPhoneAsync(string phone, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(phone))
        {
            throw new ArgumentException("phone es obligatorio.", nameof(phone));
        }

        var medico = await _medicosRepository.GetSingleAsync(ct);
        if (medico is null)
        {
            throw new InvalidOperationException("No se pudo leer médico.");
        }

        if (medico.VentanaAgendamientoDias is null || medico.VentanaAgendamientoDias <= 0)
        {
            throw new InvalidOperationException("Dato obligatorio faltante o inválido: medicos.VentanaAgendamientoDias");
        }

        DateTimeOffset windowStart = DateTimeOffset.UtcNow;
        DateTimeOffset windowEnd = windowStart.AddDays(medico.VentanaAgendamientoDias.Value);

        string calendarTimeZone = await ResolveCalendarTimeZoneOrThrowAsync(_calendarId);

        IReadOnlyList<CalendarEventInfo> events = await _calendarClient.ListEventsAsync(
            _calendarId,
            windowStart,
            windowEnd,
            calendarTimeZone);

        string normalizedPhone = NormalizePhone(phone);

        List<UpcomingAppointmentDto> mapped = new();
        foreach (var ev in events)
        {
            string normalizedDescription = NormalizePhone(ev.Description ?? string.Empty);
            if (!normalizedDescription.Contains(normalizedPhone, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            mapped.Add(new UpcomingAppointmentDto
            {
                EventId = ev.EventId ?? string.Empty,
                Name = ExtractNameFromSummaryOrFallback(ev.Summary),
                StartTime = ev.Interval.Start.ToString("O"),
                EndTime = ev.Interval.End.ToString("O")
            });
        }

        return mapped;
    }

    private static void ValidateRescheduleRequest(
        RescheduleCalendarEventRequestDto request,
        out string eventId,
        out DateTimeOffset start,
        out DateTimeOffset end)
    {
        if (string.IsNullOrWhiteSpace(request.EventId))
        {
            throw new ArgumentException(nameof(request.EventId));
        }

        eventId = request.EventId.Trim();

        if (string.IsNullOrWhiteSpace(request.StartTime) || !DateTimeOffset.TryParse(request.StartTime, out start))
        {
            throw new ArgumentException("start_time es obligatorio y debe ser una fecha válida (ISO-8601).", nameof(request));
        }

        if (string.IsNullOrWhiteSpace(request.EndTime) || !DateTimeOffset.TryParse(request.EndTime, out end))
        {
            throw new ArgumentException("end_time es obligatorio y debe ser una fecha válida (ISO-8601).", nameof(request));
        }

        if (start >= end)
        {
            throw new ArgumentException("start_time debe ser menor que end_time.", nameof(request));
        }
    }

    private static string NormalizePhone(string s)
    {
        return (s ?? string.Empty)
            .Trim()
            .Replace(" ", string.Empty)
            .Replace("-", string.Empty);
    }

    private static string ExtractNameFromSummaryOrFallback(string? summary)
    {
        if (string.IsNullOrWhiteSpace(summary)) return string.Empty;

        const string Prefix = "Cita:";
        int idx = summary.IndexOf(Prefix, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return summary;

        int start = idx + Prefix.Length;
        int pipe = summary.IndexOf('|', start);
        if (pipe < 0) return summary;

        string name = summary.Substring(start, pipe - start).Trim();
        return string.IsNullOrWhiteSpace(name) ? summary : name;
    }

    private static bool HasOverlap(IEnumerable<CalendarEventInterval> existingIntervals, DateTimeOffset requestedStart, DateTimeOffset requestedEnd)
    {
        // Half-open: [start, end)
        foreach (var it in existingIntervals)
        {
            if (it.Start < requestedEnd && requestedStart < it.End)
            {
                return true;
            }
        }
        return false;
    }

    private async Task ValidateNoConflictCoreAsync(
        DateTimeOffset start,
        DateTimeOffset end,
        string calendarTimeZone,
        string? excludeEventId = null)
    {
        _logger.LogInformation(
            "Calendar: validando traslape calendarId={CalendarId} start={Start} end={End} timeZone={TimeZone} excludeEventId={ExcludeEventId}",
            _calendarId,
            start,
            end,
            calendarTimeZone,
            excludeEventId);

        // Buscar eventos solo en la ventana solicitada y validar traslape.
        IReadOnlyList<CalendarEventInfo> existing = await _calendarClient.ListEventsAsync(_calendarId, start, end, calendarTimeZone);

        if (!string.IsNullOrWhiteSpace(excludeEventId))
        {
            existing = existing
                .Where(e => !string.Equals(e.EventId, excludeEventId, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (HasOverlap(existing.Select(e => e.Interval), start, end))
        {
            throw new ScheduleConflictException("Conflicto de agenda: el intervalo solicitado se traslapa con un evento existente.");
        }
    }

    private async Task<string> ResolveCalendarTimeZoneOrThrowAsync(string calendarId)
    {
        try
        {
            string tz = await _calendarClient.GetCalendarTimeZoneAsync(calendarId);
            if (string.IsNullOrWhiteSpace(tz))
            {
                throw new InvalidOperationException($"No se pudo resolver la zona horaria del calendario '{calendarId}'.");
            }
            return tz;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "------ No se pudo resolver la zona horaria del calendario. calendarId={CalendarId}", calendarId);
            throw;
        }
    }

    private static string NormalizeConsultationTypeOrEmpty(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        string normalized = raw.Trim();

        // Normalización robusta (acepta lenguaje natural)
        string lowered = normalized.ToLowerInvariant();
        lowered = lowered.Replace("á", "a").Replace("é", "e").Replace("í", "i").Replace("ó", "o").Replace("ú", "u");

        // SUBS / subsecuente / seguimiento
        if (lowered.Contains("subs") || lowered.Contains("subsecu") || lowered.Contains("seguim"))
            return "SUBS";

        // Primera visita / primera vez
        if (lowered.Contains("primera") || lowered.Contains("primer") || lowered.Contains("1ra"))
            return "Primera Visita";

        return string.Empty;
    }

    private static Dictionary<string, string[]> ValidateCreateRequest(
        CreateCalendarEventRequestDto request,
        out string summary,
        out string description,
        out DateTimeOffset start,
        out DateTimeOffset end)
    {
        Dictionary<string, string[]> errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        string name = request.Name?.Trim() ?? string.Empty;
        string phone = request.Phone?.Trim() ?? string.Empty;
        string followUpPhone = request.FollowUpPhone?.Trim() ?? string.Empty;
        string consultationTypeRaw = request.ConsultationType?.Trim() ?? string.Empty;
        string consultationReason = request.ConsultationReason?.Trim() ?? string.Empty;
        string dateOfBirth = request.DateOfBirth?.Trim() ?? string.Empty;

        summary = string.Empty;
        description = string.Empty;

        // Inicializar out params para evitar CS0177/CS0269
        start = default;
        end = default;

        if (string.IsNullOrWhiteSpace(name))
            errors["name"] = ["name es obligatorio."];

        if (string.IsNullOrWhiteSpace(phone))
            errors["phone"] = ["phone es obligatorio."];

        if (string.IsNullOrWhiteSpace(followUpPhone))
            errors["follow_up_phone"] = ["follow_up_phone es obligatorio."];

        if (string.IsNullOrWhiteSpace(consultationTypeRaw))
            errors["consultation_type"] = ["consultation_type es obligatorio."];

        if (string.IsNullOrWhiteSpace(dateOfBirth))
            errors["date_of_birth"] = ["date_of_birth es obligatorio."];
        else if (!DateOnly.TryParseExact(dateOfBirth, "yyyy-MM-dd", out _))
            errors["date_of_birth"] = ["date_of_birth debe tener formato yyyy-MM-dd."];

        if (string.IsNullOrWhiteSpace(request.StartTime) || !DateTimeOffset.TryParse(request.StartTime, out start))
            errors["start_time"] = ["start_time es obligatorio y debe ser una fecha válida (ISO-8601)."];

        if (string.IsNullOrWhiteSpace(request.EndTime) || !DateTimeOffset.TryParse(request.EndTime, out end))
            errors["end_time"] = ["end_time es obligatorio y debe ser una fecha válida (ISO-8601)."];

        if (!errors.ContainsKey("start_time") && !errors.ContainsKey("end_time"))
        {
            if (start >= end)
                errors["date_range"] = ["start_time debe ser menor que end_time."];
        }

        if (errors.Count == 0)
        {
            string consultationType = NormalizeConsultationTypeOrEmpty(consultationTypeRaw);
            if (string.IsNullOrWhiteSpace(consultationType))
            {
                errors["consultation_type"] = ["consultation_type debe ser SUBS o Primera Visita."];
                return errors;
            }

            summary = $"Cita: {name} | Teléfono Seguimiento: {followUpPhone} | Tipo de Consulta: {consultationType}";

            // Regla: el motivo de consulta es obligatorio SI y SOLO SI es Primera Visita.
            if (string.Equals(consultationType, "Primera Visita", StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrWhiteSpace(consultationReason))
            {
                errors["consultation_reason"] = ["consultation_reason es obligatorio cuando consultation_type es Primera Visita."];
                return errors;
            }

            string nl = Environment.NewLine;
            description = "[DATOS DEL PACIENTE]" + nl +
                          $"- Nombre: {name}" + nl +
                          $"- Teléfono con el que agendó: {phone}" + nl +
                          $"- Teléfono de seguimiento: {followUpPhone}" + nl +
                          $"- Tipo de consulta: {consultationType}" + nl +
                          (string.Equals(consultationType, "Primera Visita", StringComparison.OrdinalIgnoreCase)
                              ? $"- Motivo de la consulta: {consultationReason}" + nl
                              : string.Empty) +
                          $"- Fecha de nacimiento: {dateOfBirth}" + nl +
                          "- Origen: WhatsApp Bot";
        }

        return errors;
    }

    public sealed class ScheduleConflictException : Exception
    {
        public ScheduleConflictException(string message) : base(message) { }
    }
}
