namespace ChatbotMedico.DTOs.Calendar;

public sealed class GetUpcomingAppointmentsResponseDto
{
    public IReadOnlyList<UpcomingAppointmentDto> Appointments { get; set; } = Array.Empty<UpcomingAppointmentDto>();
}
