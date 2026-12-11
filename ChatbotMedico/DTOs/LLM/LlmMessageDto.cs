namespace ChatbotMedico.DTOs.LLM;

public sealed class LlmMessageDto
{
    /// <summary>
    /// Texto normal: role=user/assistant/system.
    /// Tool-result: dejar Role vacío y setear ToolName + ToolResponse.
    /// </summary>
    public string Role { get; set; } = string.Empty;

    /// <summary>
    /// Contenido de texto (cuando Role no está vacío).
    /// </summary>
    public string Content { get; set; } = string.Empty;

    /// <summary>
    /// Nombre del tool para un function response (tool-result).
    /// </summary>
    public string? ToolName { get; set; }

    /// <summary>
    /// Payload para Part.FromFunctionResponse(...). Se recomienda usar claves "output"/"error".
    /// </summary>
    public Dictionary<string, object>? ToolResponse { get; set; }

    public bool IsToolResult => !string.IsNullOrWhiteSpace(ToolName);
}
