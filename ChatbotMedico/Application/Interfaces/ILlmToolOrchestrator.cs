using ChatbotMedico.DTOs.AI;

namespace ChatbotMedico.Application.Interfaces;

public interface ILlmToolOrchestrator
{
    Task<AiToolActionResultDto> InterpretAsync(AiInterpretRequestDto request, CancellationToken ct);
}
