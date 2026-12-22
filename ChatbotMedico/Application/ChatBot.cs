using System.Text.Json;
using ChatbotMedico.Application.Interfaces;
using ChatbotMedico.Client.MessageClient.Interfaces;
using ChatbotMedico.DTOs.AI;
using ChatbotMedico.DTOs.Calendar;
using ChatbotMedico.DTOs.LLM;
using ChatbotMedico.DTOs.Messaging;
using ChatbotMedico.Services.Interfaces;

using Google.Cloud.Firestore;
using ChatbotMedico.Client.LLMClient.Interfaces;

namespace ChatbotMedico.Application;

public class ChatBot
{
   
    private static readonly TimeZoneInfo CachedTimeZone = InitializeTimeZone();

    private readonly ILlmToolOrchestrator _llmToolOrchestrator;
    
    private readonly IMessageClient _messageClient;
    private readonly IChatHistoryService _chatHistoryService;
    private readonly IWebhookSignatureValidator _signatureValidator;
    private readonly ChatbotMedico.Repository.Interfaces.ISedesRepository _sedesRepository;
    private readonly ChatbotMedico.Repository.Interfaces.IMedicosRepository _medicosRepository;

    private readonly ILogger<ChatBot> _logger;


    public ChatBot(
        ILlmToolOrchestrator llmToolOrchestrator,
        ICalendarService calendarService,
        IMessageClient messageClient,
        IChatHistoryService chatHistoryService,
        IWebhookSignatureValidator signatureValidator,
        ChatbotMedico.Repository.Interfaces.ISedesRepository sedesRepository,
        ChatbotMedico.Repository.Interfaces.IMedicosRepository medicosRepository,

        ILogger<ChatBot> logger)
    {
        _llmToolOrchestrator = llmToolOrchestrator;
        _messageClient = messageClient;
        _chatHistoryService = chatHistoryService;
        _signatureValidator = signatureValidator;
        _sedesRepository = sedesRepository;
        _medicosRepository = medicosRepository;

        _logger = logger;
    }

    public async Task<bool> ProcessWhatsAppWebhookAsync(byte[] rawBody, string? signatureHeader, CancellationToken ct)
    {
        if (!_signatureValidator.IsValid(rawBody, signatureHeader))
        {
            _logger.LogWarning("[WEBHOOK POST] Firma inválida. Respondiendo 401.");
            return false;
        }

        await ProcessWhatsAppWebhookAsync(rawBody, ct);
        return true;
    }


    public async Task<int> ProcessWhatsAppWebhookAsync(byte[] rawBody, CancellationToken ct)
    {
        int processed = 0;
        int failed = 0;

        JsonElement payload;
        try
        {
            payload = JsonDocument.Parse(rawBody).RootElement;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[WEBHOOK POST] JSON inválido con firma válida. Se responderá 200 para evitar reintentos.");
            return 0;
        }

        if (payload.ValueKind != JsonValueKind.Object)
        {
            _logger.LogInformation("[WEBHOOK POST] Payload inválido: ValueKind={ValueKind}", payload.ValueKind);
            return 0;
        }

        if (!payload.TryGetProperty("entry", out JsonElement entryArr) || entryArr.ValueKind != JsonValueKind.Array)
        {
            _logger.LogInformation("[WEBHOOK POST] Payload sin entry[]");
            return 0;
        }

        foreach (JsonElement entry in entryArr.EnumerateArray())
        {
            if (!entry.TryGetProperty("changes", out JsonElement changesArr) || changesArr.ValueKind != JsonValueKind.Array)
                continue;

            foreach (JsonElement change in changesArr.EnumerateArray())
            {
                if (!change.TryGetProperty("value", out JsonElement valueObj) || valueObj.ValueKind != JsonValueKind.Object)
                    continue;

                if (!valueObj.TryGetProperty("messages", out JsonElement messagesArr) || messagesArr.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (JsonElement message in messagesArr.EnumerateArray())
                {
                    string? from = message.TryGetProperty("from", out JsonElement fromEl) ? fromEl.GetString() : null;
                    string? type = message.TryGetProperty("type", out JsonElement typeEl) ? typeEl.GetString() : null;

                    if (!string.Equals(type, "text", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (!message.TryGetProperty("text", out JsonElement textObj) || textObj.ValueKind != JsonValueKind.Object)
                        continue;

                    string? body = textObj.TryGetProperty("body", out JsonElement bodyEl) ? bodyEl.GetString() : null;
                    if (string.IsNullOrWhiteSpace(body))
                        continue;

                    _logger.LogInformation(
                        "[WEBHOOK POST] Incoming text message from={From} bodyLength={BodyLength}",
                        from,
                        body.Length);

                    // Persistir mensaje del usuario (role=user)
                    if (!string.IsNullOrWhiteSpace(from))
                    {
                        string phoneDigits = NormalizePhoneDigits(from);
                        // persistimos siempre el momento de procesamiento.
                        Timestamp incomingTs = Timestamp.FromDateTime(DateTime.UtcNow);
                        await _chatHistoryService.AppendAsync(phoneDigits,
                            new ChatHistoryMessageDto { Role = "user", Text = body, Timestamp = incomingTs },
                            ct);
                    }

                    try
                    {
                        AiInterpretRequestDto req = new AiInterpretRequestDto { PhoneNumber = from, Text = body };
                        AiToolActionResultDto action = await InterpretAsync(req, ct);
                        processed++;

                        if (!string.IsNullOrWhiteSpace(from))
                        {
                            if (string.Equals(action.ToolName, "reply_message", StringComparison.OrdinalIgnoreCase))
                            {
                                string reply = string.IsNullOrWhiteSpace(action.ReplyMessage)
                                    ? "No pude interpretar tu mensaje para agendar cita."
                                    : action.ReplyMessage;

                                if (string.Equals(reply, "No pude interpretar tu mensaje para agendar cita.", StringComparison.Ordinal))
                                {
                                    _logger.LogError(
                                        "No se pudo interpretar el mensaje. Tool={Tool}. Razón={Reason}. phone={Phone}",
                                        action.ToolName,
                                        "Respuesta vacía",
                                        NormalizePhoneDigits(from));
                                }

                                await PersistModelReplyAsync(from, reply, ct);
                                await _messageClient.SendTextAsync(from, reply, ct);
                            }
                            else if (string.Equals(action.ToolName, "schedule_appointment", StringComparison.OrdinalIgnoreCase))
                            {
                                string reply = await BuildAppointmentConfirmationMessageAsync(action, ct);

                                // Borrar historial ANTES de enviar confirmación final.
                                string phoneDigits = NormalizePhoneDigits(from);
                                try
                                {
                                    await _chatHistoryService.DeleteAsync(phoneDigits, ct);
                                }
                                catch (Exception delEx)
                                {
                                    // No bloquear: solo log y continuar.
                                    _logger.LogWarning(delEx, "No se pudo borrar historial tras agendar cita. phone={Phone}", phoneDigits);
                                }

                                await PersistModelReplyAsync(from, reply, ct);
                                await _messageClient.SendTextAsync(from, reply, ct);
                            }
                            else
                            {
                                const string reply = "No pude interpretar tu mensaje para agendar cita.";

                                _logger.LogError(
                                    "No se pudo interpretar el mensaje. Tool={Tool}. Razón={Reason}. phone={Phone}",
                                    action.ToolName,
                                    "Tool no terminal",
                                    NormalizePhoneDigits(from));

                                await PersistModelReplyAsync(from, reply, ct);
                                await _messageClient.SendTextAsync(from, reply, ct);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        _logger.LogError(ex,
                            "[WEBHOOK POST] Error procesando mensaje. from={From} bodyLength={BodyLength}",
                            from,
                            body.Length);

                        if (!string.IsNullOrWhiteSpace(from))
                        {
                            try
                            {
                                const string reply = "Hubo un error al agendar tu cita.";
                                await PersistModelReplyAsync(from, reply, ct);
                                await _messageClient.SendTextAsync(from, reply, ct);
                            }
                            catch (Exception sendEx)
                            {
                                _logger.LogError(sendEx, "[WEBHOOK POST] Error enviando mensaje WhatsApp de error. from={From}", from);
                            }
                        }
                    }
                }
            }
        }

        _logger.LogInformation("[WEBHOOK POST] processedMessages={Processed} failedMessages={Failed}", processed, failed);
        return processed;
    }

    public async Task<AiToolActionResultDto> InterpretAsync(AiInterpretRequestDto request, CancellationToken ct)
    {
        return await _llmToolOrchestrator.InterpretAsync(request, ct);
    }
  
    private static TimeZoneInfo InitializeTimeZone()
    {
        string timeZoneId = "America/Mexico_City";
        if (TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out TimeZoneInfo tz))
        {
            return tz;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Central Standard Time");
        }
        catch
        {
            return TimeZoneInfo.Utc;
        }
    }
    

    private const string ReplyMessageArgsJsonSchema = "{\n" +
        "  \"type\": \"object\",\n" +
        "  \"properties\": {\n" +
        "    \"message\": { \"type\": \"string\", \"description\": \"Mensaje a enviar al usuario\" }\n" +
        "  },\n" +
        "  \"required\": [\"message\" ]\n" +
        "}";

    private const string ScheduleAppointmentArgsJsonSchema = "{\n" +
        "  \"type\": \"object\",\n" +
        "  \"properties\": {\n" +
        "    \"name\": { \"type\": \"string\", \"description\": \"Nombre del paciente\" },\n" +
        "    \"startTime\": { \"type\": \"string\", \"description\": \"Fecha/hora inicio ISO-8601\" },\n" +
        "    \"followUpPhone\": { \"type\": \"string\", \"pattern\": \"^[0-9]{8,15}$\", \"description\": \"Teléfono de seguimiento (puede ser el mismo que el número de WhatsApp)\" },\n" +
        "    \"consultationType\": { \"type\": \"string\", \"description\": \"Tipo de consulta: SUBS o Primera Visita\" },\n" +
        "    \"dateOfBirth\": { \"type\": \"string\", \"pattern\": \"^[0-9]{4}-[0-9]{2}-[0-9]{2}$\", \"description\": \"Fecha de nacimiento del paciente (YYYY-MM-DD)\" },\n" +
        "    \"consultationReason\": { \"type\": \"string\", \"description\": \"Motivo de la consulta (obligatorio solo si consultationType es Primera Visita)\" }\n" +
        "  },\n" +
        "  \"required\": [\"name\", \"startTime\", \"followUpPhone\", \"consultationType\", \"dateOfBirth\" ]\n" +
        "}";

    // Tool get_official_faq no requiere argumentos en MVP.
    private const string GetOfficialFaqArgsJsonSchema = "{\n" +
        "  \"type\": \"object\",\n" +
        "  \"properties\": { },\n" +
        "  \"required\": [ ]\n" +
        "}";

    private sealed class ScheduleAppointmentArgs
    {
        public string Name { get; set; } = string.Empty;
        public string StartTime { get; set; } = string.Empty;
        public string FollowUpPhone { get; set; } = string.Empty;
        public string ConsultationType { get; set; } = string.Empty;
        public string ConsultationReason { get; set; } = string.Empty;
        public string DateOfBirth { get; set; } = string.Empty;
    }


    private static string NormalizePhoneDigits(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;

        Span<char> buffer = stackalloc char[input.Length];
        int idx = 0;
        foreach (char ch in input)
        {
            if (char.IsDigit(ch))
            {
                buffer[idx++] = ch;
            }
        }

        return new string(buffer[..idx]);
    }
    
   

    private async Task<string> BuildAppointmentConfirmationMessageAsync(AiToolActionResultDto action, CancellationToken ct)
    {
        if (action is null) return "Tu cita quedó agendada.";

        ScheduleAppointmentArgs args;
        try
        {
            args = JsonSerializer.Deserialize<ScheduleAppointmentArgs>(action.ArgumentsJson ?? string.Empty, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? new ScheduleAppointmentArgs();
        }
        catch
        {
            args = new ScheduleAppointmentArgs();
        }

        string name = string.IsNullOrWhiteSpace(args.Name) ? string.Empty : args.Name.Trim();

        string startIso = !string.IsNullOrWhiteSpace(action.CalendarEventResponse?.StartTime)
            ? action.CalendarEventResponse!.StartTime
            : (args.StartTime ?? string.Empty);

        if (!DateTimeOffset.TryParse(startIso, out DateTimeOffset start))
        {
            return "Tu cita quedó agendada.";
        }

        // Convertimos a la TZ establecida por el bot (CachedTimeZone) para evitar inconsistencias entre hosts.
        DateTimeOffset localStart = TimeZoneInfo.ConvertTime(start, CachedTimeZone);

        string fecha = localStart.ToString("dd/MM/yyyy");
        string hora = localStart.ToString("HH:mm");

        string followUpPhone = string.IsNullOrWhiteSpace(args.FollowUpPhone)
            ? string.Empty
            : args.FollowUpPhone.Trim();

        string consultationType = string.IsNullOrWhiteSpace(args.ConsultationType) ? string.Empty : args.ConsultationType.Trim();
        string consultationReason = string.IsNullOrWhiteSpace(args.ConsultationReason) ? string.Empty : args.ConsultationReason.Trim();

        string rawDob = args.DateOfBirth?.Trim() ?? string.Empty;
        string dateOfBirth = DateOnly.TryParseExact(rawDob, "yyyy-MM-dd", out DateOnly dob)
            ? dob.ToString("dd/MM/yyyy")
            : rawDob;

        ChatbotMedico.DTOs.Sedes.SedeDto? sede = await _sedesRepository.GetSingleAsync(ct);
        ChatbotMedico.DTOs.Medicos.MedicoDto? medico = await _medicosRepository.GetSingleAsync(ct);

        return
            $"¡Listo, *{name}*! Tu cita con la *Dra. Geraldine Villanueva* ha quedado agendada con éxito. ✅\n\n" +
            $"📅 *Fecha:* {fecha}\n" +
            $"⏰ *Hora:* {hora}\n" +
            $"📞 *Teléfono de seguimiento:* {followUpPhone}\n" +
            $"🩺 *Tipo de consulta:* {consultationType}\n" +
            (string.Equals(consultationType, "Primera Visita", StringComparison.OrdinalIgnoreCase)
                ? $"📝 *Motivo de la consulta:* {consultationReason}\n"
                : string.Empty) +
            $"🎂 *Fecha de nacimiento:* {dateOfBirth}\n" +
            $"📍 *Ubicación:* {sede!.Name}, {medico.DescripcionConsultorio}\n" +
            $"🗺️ *Cómo llegar:* {sede!.GoogleMapsUrl}\n\n" +
            "*Nota importante:* Para aprovechar al máximo tu consulta en Endocrinología, recuerda acudir con tus estudios de laboratorio recientes *impresos* y tus recetas médicas anteriores.";
    }
    
    

    private async Task PersistModelReplyAsync(string to, string reply, CancellationToken ct)
    {
        try
        {
            string phoneDigits = NormalizePhoneDigits(to);
            await _chatHistoryService.AppendAsync(phoneDigits,
                new ChatHistoryMessageDto { Role = "model", Text = reply, Timestamp = Timestamp.FromDateTime(DateTime.UtcNow) },
                ct);
        }
        catch (Exception ex)
        {
            // No bloquear: solo log y continuar.
            _logger.LogWarning(ex, "No se pudo persistir respuesta del modelo. to={To}", to);
        }
    }
    

}