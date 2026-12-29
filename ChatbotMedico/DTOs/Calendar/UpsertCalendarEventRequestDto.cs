namespace ChatbotMedico.DTOs.Calendar;

public sealed class UpsertCalendarEventRequestDto
{
    public string? EventId { get; set; }

    public string? Name { get; set; }
    public string? Phone { get; set; }
    public string? FollowUpPhone { get; set; }
    public string? ConsultationType { get; set; }
    public string? ConsultationReason { get; set; }
    public string? DateOfBirth { get; set; }

    public string? StartTime { get; set; }
    public string? EndTime { get; set; }

    public string? TimeZone { get; set; }
}
