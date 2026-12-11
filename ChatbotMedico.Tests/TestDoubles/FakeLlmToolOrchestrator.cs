using ChatbotMedico.Application.Interfaces;
using ChatbotMedico.DTOs.AI;

namespace ChatbotMedico.Tests.TestDoubles;

public sealed class FakeLlmToolOrchestrator : ILlmToolOrchestrator
{
    private readonly Queue<AiToolActionResultDto> _results;

    public int Calls { get; private set; }

    public FakeLlmToolOrchestrator(IEnumerable<AiToolActionResultDto> results)
    {
        _results = new Queue<AiToolActionResultDto>(results ?? Array.Empty<AiToolActionResultDto>());
    }

    public Task<AiToolActionResultDto> InterpretAsync(AiInterpretRequestDto request, CancellationToken ct)
    {
        Calls++;
        if (_results.Count == 0)
        {
            return Task.FromResult(new AiToolActionResultDto
            {
                ToolName = "reply_message",
                ReplyMessage = "No pude interpretar tu mensaje para agendar cita.",
                ArgumentsJson = string.Empty
            });
        }

        return Task.FromResult(_results.Dequeue());
    }
}
