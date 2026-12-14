using ChatbotMedico.DTOs.Availability;

namespace ChatbotMedico.Services.Interfaces;

public interface IAvailabilityService
{
    Task<GetAvailabilityResponseDto> GetSuggestionsAsync(CancellationToken ct);
}
