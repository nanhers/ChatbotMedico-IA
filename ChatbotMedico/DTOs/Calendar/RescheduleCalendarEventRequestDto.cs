namespace ChatbotMedico.DTOs.Calendar;

public sealed class RescheduleCalendarEventRequestDto
{
    public string? EventId { get; set; }
    public string? StartTime { get; set; }
    public string? EndTime { get; set; }
}
