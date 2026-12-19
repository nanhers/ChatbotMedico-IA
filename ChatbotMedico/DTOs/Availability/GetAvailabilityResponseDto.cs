namespace ChatbotMedico.DTOs.Availability;

public sealed class GetAvailabilityResponseDto
{
    public string TimeZone { get; set; } = string.Empty;
    public List<AvailabilitySuggestionDto> Suggestions { get; set; } = new();
}
