using ChatbotMedico.Client.CalendarClient.Interfaces;
using ChatbotMedico.DTOs.Availability;
using ChatbotMedico.DTOs.Medicos;
using ChatbotMedico.Repository.Interfaces;
using ChatbotMedico.Services.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace ChatbotMedico.Services;

public sealed class AvailabilityService : IAvailabilityService
{
    private readonly ICalendarClient _calendarClient;
    private readonly IMedicosRepository _medicosRepository;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AvailabilityService> _logger;

    private readonly string _calendarId;
    private readonly int _maxSuggestionCount;

    public AvailabilityService(
        ICalendarClient calendarClient,
        IMedicosRepository medicosRepository,
        IConfiguration configuration,
        ILogger<AvailabilityService> logger)
    {
        _calendarClient = calendarClient;
        _medicosRepository = medicosRepository;
        _configuration = configuration;
        _logger = logger;

        _calendarId = configuration["Calendar:CalendarId"]?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(_calendarId))
        {
            throw new InvalidOperationException("Falta configuración obligatoria: Calendar:CalendarId");
        }

        string? maxSuggestionRaw = configuration["Availability:MaxSuggestionCount"]?.Trim();
        if (!int.TryParse(maxSuggestionRaw, out _maxSuggestionCount) || _maxSuggestionCount <= 0)
        {
            throw new InvalidOperationException("Falta configuración obligatoria o inválida: Availability:MaxSuggestionCount");
        }
    }

    public async Task<GetAvailabilityResponseDto> GetSuggestionsAsync(CancellationToken ct)
    {
        MedicoDto? medico = await _medicosRepository.GetSingleAsync(ct);
        if (medico is null)
        {
            throw new InvalidOperationException("No se pudo leer médico.");
        }

        if (medico.VentanaAgendamientoDias is null || medico.VentanaAgendamientoDias <= 0)
        {
            throw new InvalidOperationException("Dato obligatorio faltante o inválido: medicos.VentanaAgendamientoDias");
        }

        if (medico.DuracionConsultaMinutos is null || medico.DuracionConsultaMinutos <= 0)
        {
            throw new InvalidOperationException("Dato obligatorio faltante o inválido: medicos.DuracionConsultaMinutos");
        }

        string calendarTimeZone = await ResolveCalendarTimeZoneOrDefaultAsync(_calendarId);

        DateTimeOffset windowStart = DateTimeOffset.UtcNow;
        DateTimeOffset windowEnd = windowStart.AddDays(medico.VentanaAgendamientoDias.Value);
        TimeSpan minDuration = TimeSpan.FromMinutes(medico.DuracionConsultaMinutos.Value);

        _logger.LogInformation(
            "Availability: calendarId={CalendarId} windowStart={WindowStart} windowEnd={WindowEnd} maxSuggestionCount={MaxSuggestionCount}",
            _calendarId,
            windowStart,
            windowEnd,
            _maxSuggestionCount);

        IReadOnlyList<CalendarEventInterval> busy = await _calendarClient.QueryFreeBusyAsync(
            _calendarId,
            windowStart,
            windowEnd,
            calendarTimeZone);

        IReadOnlyList<CalendarEventInterval> free = AvailabilityCalculator.CalculateFreeIntervals(
            windowStart,
            windowEnd,
            busy,
            minDuration);

        List<AvailabilitySuggestionDto> suggestions = new();

        TimeZoneInfo tz;
        try
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById(calendarTimeZone);
        }
        catch
        {
            // Requisito: si no se puede resolver la timezone del calendario -> throw.
            throw new InvalidOperationException($"No se pudo resolver la zona horaria del calendario '{_calendarId}' en el host.");
        }

        foreach (var it in free.OrderBy(i => i.Start))
        {
            if (suggestions.Count >= _maxSuggestionCount)
                break;

            DateTimeOffset localStart = TimeZoneInfo.ConvertTime(it.Start, tz);
            DateTimeOffset localEnd = TimeZoneInfo.ConvertTime(it.End, tz);

            suggestions.Add(new AvailabilitySuggestionDto
            {
                Date = localStart.ToString("yyyy-MM-dd"),
                Start = localStart.ToString("O"),
                End = localEnd.ToString("O")
            });
        }

        _logger.LogInformation(
            "Availability: sugerencias={SuggestionCount} calendarId={CalendarId}",
            suggestions.Count,
            _calendarId);

        return new GetAvailabilityResponseDto
        {
            Suggestions = suggestions
        };
    }

    private const string DefaultTimeZoneId = "America/Mexico_City";

    private async Task<string> ResolveCalendarTimeZoneOrDefaultAsync(string calendarId)
    {
        try
        {
            string tz = await _calendarClient.GetCalendarTimeZoneAsync(calendarId);
            if (string.IsNullOrWhiteSpace(tz))
            {
                _logger.LogWarning(
                    "Zona horaria vacía al consultar calendario. Usando default. calendarId={CalendarId} defaultTimeZone={DefaultTimeZone}",
                    calendarId,
                    DefaultTimeZoneId);

                return DefaultTimeZoneId;
            }

            return tz;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "No se pudo resolver la zona horaria del calendario. Usando default. calendarId={CalendarId} defaultTimeZone={DefaultTimeZone}",
                calendarId,
                DefaultTimeZoneId);

            return DefaultTimeZoneId;
        }
    }

    public sealed class ValidationProblemException : Exception
    {
        public ValidationProblemException(Dictionary<string, string[]> errors)
            : base("Datos inválidos")
        {
            Errors = errors;
        }

        public Dictionary<string, string[]> Errors { get; }
    }
}
