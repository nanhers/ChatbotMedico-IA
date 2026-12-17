using ChatbotMedico.DTOs.Calendar;

namespace ChatbotMedico.Services.Interfaces;

public interface ICalendarService
{
    Task<CreateCalendarEventResponseDto> CreateEventAsync(CreateCalendarEventRequestDto request);

    Task<GetCalendarEventResponseDto?> GetByIdAsync(string eventId);

    Task<IReadOnlyList<UpcomingAppointmentDto>> GetUpcomingAppointmentsByPhoneAsync(string phone, CancellationToken ct);
}
