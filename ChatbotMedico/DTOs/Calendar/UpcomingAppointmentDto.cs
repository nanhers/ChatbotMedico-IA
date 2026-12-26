using System.Text.Json.Serialization;

namespace ChatbotMedico.DTOs.Calendar;

public sealed class UpcomingAppointmentDto
{
    [JsonIgnore]
    public string EventId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string StartTime { get; set; } = string.Empty;

    public string EndTime { get; set; } = string.Empty;
}
