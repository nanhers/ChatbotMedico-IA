namespace ChatbotMedico.DTOs.Calendar;

public sealed class UpcomingAppointmentDto
{
    public string Name { get; set; } = string.Empty;

    public string StartTime { get; set; } = string.Empty;

    public string EndTime { get; set; } = string.Empty;
}
