namespace ChatbotMedico.DTOs.Availability;

public sealed class GetAvailabilityResponseDto
{
    public List<AvailabilitySuggestionDto> Suggestions { get; set; } = new();
}
