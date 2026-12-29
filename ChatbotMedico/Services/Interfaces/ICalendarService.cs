using ChatbotMedico.DTOs.Calendar;

namespace ChatbotMedico.Services.Interfaces;

public interface ICalendarService
{
    Task<CalendarEventDto> CreateEventAsync(UpsertCalendarEventRequestDto request);

    Task<CalendarEventDto> RescheduleEventAsync(UpsertCalendarEventRequestDto request, CancellationToken ct);

    Task CancelEventAsync(string eventId, CancellationToken ct);

    /// <summary>
    /// Valida que el intervalo solicitado no se traslape con eventos existentes.
    /// No crea ningún evento.
    /// </summary>
    /// <exception cref="ChatbotMedico.Services.CalendarService.ScheduleConflictException">Cuando hay conflicto.</exception>
    Task ValidateNoConflictAsync(UpsertCalendarEventRequestDto request, CancellationToken ct);

    Task<CalendarEventDto?> GetByIdAsync(string eventId);

    Task<IReadOnlyList<UpcomingAppointmentDto>> GetUpcomingAppointmentsByPhoneAsync(string phone, CancellationToken ct);
}
