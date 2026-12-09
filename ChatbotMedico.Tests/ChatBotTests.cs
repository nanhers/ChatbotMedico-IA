using System.Text;
using System.Text.Json;
using ChatbotMedico.Application;
using ChatbotMedico.Client.LLMClient.Interfaces;
using ChatbotMedico.Client.MessageClient.Interfaces;
using ChatbotMedico.DTOs.AI;
using ChatbotMedico.DTOs.Calendar;
using ChatbotMedico.DTOs.LLM;
using ChatbotMedico.DTOs.Messaging;
using ChatbotMedico.Services.Interfaces;
using ChatbotMedico.Tests.TestDoubles;
using Microsoft.Extensions.Logging;
using Moq;

namespace ChatbotMedico.Tests;

public sealed class ChatBotTests
{
    private static byte[] ToRawBody(string json) => Encoding.UTF8.GetBytes(json);

    private static byte[] BuildWebhookPayload(params string[] messageBodies)
    {
        var messagesJson = string.Join(",",
            messageBodies.Select((b, i) =>
                $"{{\"from\":\"user{i + 1}\",\"type\":\"text\",\"text\":{{\"body\":{JsonSerializer.Serialize(b)} }} }}"));

        string json = $"{{\"entry\":[{{\"changes\":[{{\"value\":{{\"messages\":[{messagesJson}]}}}}]}}]}}";
        return ToRawBody(json);
    }

    private static byte[] BuildWebhookPayloadWithMessagesJson(string messagesJson)
    {
        string json = $"{{\"entry\":[{{\"changes\":[{{\"value\":{{\"messages\":[{messagesJson}]}}}}]}}]}}";
        return ToRawBody(json);
    }

    private static LlmResponseDto ToolCallResponse(
        string name = "Juan Perez",
        string startTime = "2026-10-16T10:00:00-06:00",
        string followUpPhone = "5551112222",
        string consultationType = "SUBS",
        string dateOfBirth = "1990-01-01")
        => new LlmResponseDto
        {
            Provider = "fake",
            ToolCalls =
            [
                new LlmToolCallDto
                {
                    Name = "schedule_appointment",
                    ArgumentsJson = $"{{\"name\":\"{name}\",\"startTime\":\"{startTime}\",\"followUpPhone\":\"{followUpPhone}\",\"consultationType\":\"{consultationType}\",\"dateOfBirth\":\"{dateOfBirth}\"}}"
                }
            ]
        };

    private static LlmResponseDto GetOfficialFaqToolCallResponse()
        => new LlmResponseDto
        {
            Provider = "fake",
            ToolCalls =
            [
                new LlmToolCallDto
                {
                    Name = "get_official_faq",
                    ArgumentsJson = "{}"
                }
            ]
        };

    private static CreateCalendarEventResponseDto CalendarOk(string eventId, string startTime, string endTime)
        => new CreateCalendarEventResponseDto
        {
            EventId = eventId,
            StartTime = startTime,
            EndTime = endTime,
            TimeZone = "America/Mexico_City"
        };

    // ---------------------------------------------------------------
    // InterpretAndScheduleAsync
    // ---------------------------------------------------------------

    [Fact]
    public async Task InterpretAndScheduleAsync_WhenGetOfficialFaqToolCallAndToolOk_PersistsSystemCatalogAndRetries()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        // 1) Primer LLM call pide el tool get_official_faq
        // 2) Segundo LLM call (reintento) responde con reply_message
        llm.SetupSequence(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(GetOfficialFaqToolCallResponse())
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "reply_message", ArgumentsJson = "{\"message\":\"OK FAQ\"}" }
                ]
            });

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);

        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistoryService.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto { Messages = [] });

        ChatHistoryMessageDto? appendedSystem = null;
        chatHistoryService.Setup(x => x.AppendAsync(
                It.IsAny<string>(),
                It.Is<ChatHistoryMessageDto>(m => m.Role == "system"),
                It.IsAny<CancellationToken>()))
            .Callback<string, ChatHistoryMessageDto, CancellationToken>((_, m, _) => appendedSystem = m)
            .Returns(Task.CompletedTask);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Strict);
        sedesRepository.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatbotMedico.DTOs.Sedes.SedeDto
            {
                Id = 1,
                Name = "Sede A",
                Address = "Addr",
                GoogleMapsUrl = "https://maps.example"
            });

        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Strict);
        medicosRepository.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatbotMedico.DTOs.Medicos.MedicoDto
            {
                Id = 10,
                SedeId = 1,
                Nombre = "Dra X",
                Especialidad = "Endocrino",
                DescripcionHorario = "L-V",
                MetodosPago = "Efectivo",
                DescripcionConsultorio = "Cons"
            });

        var sut = new ChatBot(
            llm.Object,
            calendar.Object,
            messageClient.Object,
            chatHistoryService.Object,
            new AlwaysValidWebhookSignatureValidator(),
            sedesRepository.Object,
            medicosRepository.Object,
            logger);

        var req = new AiInterpretRequestDto { PhoneNumber = "user1", Text = "¿Dónde está el consultorio?" };
        AiToolActionResultDto result = await sut.InterpretAndScheduleAsync(req, CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal("OK FAQ", result.ReplyMessage);

        // Persistió el catálogo como system y con el tag raíz esperado
        Assert.NotNull(appendedSystem);
        Assert.StartsWith("<official_faq_catalog", appendedSystem!.Text);

        // Se llamó dos veces al LLM (tool + reintento)
        llm.Verify(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task InterpretAndScheduleAsync_WhenGetOfficialFaqToolCallAndToolFails_ReturnsContingencyAndDoesNotPersist()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(GetOfficialFaqToolCallResponse());

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);

        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistoryService.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto { Messages = [] });

        // No debe persistir nada en caso FAIL
        chatHistoryService.Setup(x => x.AppendAsync(It.IsAny<string>(), It.IsAny<ChatHistoryMessageDto>(), It.IsAny<CancellationToken>()))
            .Throws(new Exception("Append no esperado"));

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Strict);
        sedesRepository.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("repo fail"));

        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Strict);
        medicosRepository.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("repo fail"));

        var sut = new ChatBot(
            llm.Object,
            calendar.Object,
            messageClient.Object,
            chatHistoryService.Object,
            new AlwaysValidWebhookSignatureValidator(),
            sedesRepository.Object,
            medicosRepository.Object,
            logger);

        var req = new AiInterpretRequestDto { PhoneNumber = "user1", Text = "¿Dónde está el consultorio?" };
        AiToolActionResultDto result = await sut.InterpretAndScheduleAsync(req, CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal("En este momento no tengo disponible esa información. Por favor, intenta nuevamente más tarde.", result.ReplyMessage);

        // No hay reintento
        llm.Verify(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("¿Cuál es el horario de consulta?", "L-V")]
    [InlineData("¿Cuáles son los métodos de pago?", "Efectivo")]
    [InlineData("¿Cuál es la especialidad?", "Endocrino")]
    [InlineData("¿Cuál es el nombre de la doctora?", "Dra X")]
    [InlineData("¿Dónde está la sede?", "https://maps.example")]
    [InlineData("¿Dónde es la consulta?", "Cons")]
    public async Task InterpretAndScheduleAsync_WhenGetOfficialFaqToolCallAndToolOk_RetriesAndReturnsReplyMessage_ForSupportedFaqTopics(string userText, string expectedSnippet)
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        llm.SetupSequence(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(GetOfficialFaqToolCallResponse())
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "reply_message", ArgumentsJson = $"{{\"message\":\"INFO: {expectedSnippet}\"}}" }
                ]
            });

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);

        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistoryService.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto { Messages = [] });

        ChatHistoryMessageDto? appendedSystem = null;
        chatHistoryService.Setup(x => x.AppendAsync(
                It.IsAny<string>(),
                It.Is<ChatHistoryMessageDto>(m => m.Role == "system"),
                It.IsAny<CancellationToken>()))
            .Callback<string, ChatHistoryMessageDto, CancellationToken>((_, m, _) => appendedSystem = m)
            .Returns(Task.CompletedTask);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Strict);
        sedesRepository.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatbotMedico.DTOs.Sedes.SedeDto
            {
                Id = 1,
                Name = "Sede A",
                Address = "Addr",
                GoogleMapsUrl = "https://maps.example"
            });

        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Strict);
        medicosRepository.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatbotMedico.DTOs.Medicos.MedicoDto
            {
                Id = 10,
                SedeId = 1,
                Nombre = "Dra X",
                Especialidad = "Endocrino",
                DescripcionHorario = "L-V",
                MetodosPago = "Efectivo",
                DescripcionConsultorio = "Cons"
            });

        var sut = new ChatBot(
            llm.Object,
            calendar.Object,
            messageClient.Object,
            chatHistoryService.Object,
            new AlwaysValidWebhookSignatureValidator(),
            sedesRepository.Object,
            medicosRepository.Object,
            logger);

        AiToolActionResultDto result = await sut.InterpretAndScheduleAsync(new AiInterpretRequestDto { PhoneNumber = "user1", Text = userText }, CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Contains(expectedSnippet, result.ReplyMessage);

        Assert.NotNull(appendedSystem);
        Assert.StartsWith("<official_faq_catalog", appendedSystem!.Text);

        llm.Verify(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task InterpretAndScheduleAsync_WhenFaqTopicNotRecognized_RespondsWithExactSpecMessage()
    {
        const string expected = "Disculpa, por ahora solo puedo ayudarte a agendar, cancelar o reprogramar una cita, y responder consultas sobre horario, consultorio, ubicación/sedes, doctora, especialidad y métodos de pago. ¿En qué te puedo apoyar?";

        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "reply_message", ArgumentsJson = $"{{\"message\":\"{expected}\"}}" }
                ]
            });

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(
            llm.Object,
            calendar.Object,
            messageClient.Object,
            chatHistoryService.Object,
            new AlwaysValidWebhookSignatureValidator(),
            sedesRepository.Object,
            medicosRepository.Object,
            logger);

        AiToolActionResultDto result = await sut.InterpretAndScheduleAsync(new AiInterpretRequestDto { PhoneNumber = "user1", Text = "¿Me puedes decir el clima de hoy?" }, CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal(expected, result.ReplyMessage);
    }

    [Fact]
    public async Task InterpretAndScheduleAsync_WhenHistoryHasSystemMessage_IncludesSystemRoleInLlmRequest()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        LlmRequestDto? captured = null;
        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .Callback<LlmRequestDto, CancellationToken>((r, _) => captured = r)
            .ReturnsAsync(new LlmResponseDto { Provider = "fake", ToolCalls = [] });

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);

        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistoryService.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto
            {
                Messages =
                [
                    new ChatHistoryMessageDto { Role = "system", Text = "<official_faq_catalog version=\"v1\" generated_at=\"2026-12-06\"></official_faq_catalog>" },
                    new ChatHistoryMessageDto { Role = "user", Text = "hola" },
                ]
            });

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(
            llm.Object,
            calendar.Object,
            messageClient.Object,
            chatHistoryService.Object,
            new AlwaysValidWebhookSignatureValidator(),
            sedesRepository.Object,
            medicosRepository.Object,
            logger);

        await sut.InterpretAndScheduleAsync(new AiInterpretRequestDto { PhoneNumber = "user1", Text = "hola" }, CancellationToken.None);

        Assert.NotNull(captured);
        Assert.Contains(captured!.Messages, m => m.Role == "system" && m.Content.Contains("official_faq_catalog"));
    }

    [Fact]
    public async Task InterpretAndScheduleAsync_WhenLlmFails_PropagatesMessageAsInvalidOperationException()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("429"));

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var signatureValidator = new Mock<ChatbotMedico.Services.Interfaces.IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.InterpretAndScheduleAsync(new AiInterpretRequestDto
            {
                PhoneNumber = "user1",
                Text = "Hola soy Juan Perez quiero agendar una cita para el 16 de octubre del 2026 a las 10:00 am en el calendario fake-calendar@invalid."
            }, CancellationToken.None));

        Assert.Equal("429", ex.Message);
    }

    [Fact]
    public async Task InterpretAndScheduleAsync_WhenNoToolCall_ReturnsFallbackReplyMessage()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto { Provider = "fake" });

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var signatureValidator = new Mock<ChatbotMedico.Services.Interfaces.IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object,  logger);

        AiToolActionResultDto result = await sut.InterpretAndScheduleAsync(new AiInterpretRequestDto
        {
            PhoneNumber = "user1",
            Text = "Hola soy Juan Perez quiero agendar una cita para el 16 de octubre del 2026 a las 10:00 am en el calendario fake-calendar@invalid."
        }, CancellationToken.None);

        Assert.Equal("No pude interpretar tu mensaje para agendar cita.", result.ReplyMessage);
    }

    [Fact]
    public async Task InterpretAndScheduleAsync_WhenToolCallPresent_SchedulesEvent()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto
                    {
                        Name = "schedule_appointment",
                        ArgumentsJson = "{\"name\":\"Juan Perez\",\"startTime\":\"2026-10-16T10:00:00-06:00\",\"followUpPhone\":\"5551112222\",\"consultationType\":\"SUBS\",\"dateOfBirth\":\"1990-01-01\"}"
                    }
                ]
            });

        calendar.Setup(x => x.CreateEventAsync(It.Is<CreateCalendarEventRequestDto>(r =>
                r.Name == "Juan Perez" &&
                r.Phone == "1" &&
                string.IsNullOrWhiteSpace(r.TimeZone) &&
                !string.IsNullOrWhiteSpace(r.DateOfBirth) &&
                r.StartTime.StartsWith("2026-10-16T10:00:00") &&
                r.EndTime.StartsWith("2026-10-16T10:45:00"))))
            .ReturnsAsync(new CreateCalendarEventResponseDto
            {
                EventId = "evt1",
                StartTime = "2026-10-16T10:00:00-06:00",
                EndTime = "2026-10-16T10:45:00-06:00",
                TimeZone = "America/Mexico_City"
            });

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, new AlwaysValidWebhookSignatureValidator(), sedesRepository.Object, medicosRepository.Object,  logger);

        var result = await sut.InterpretAndScheduleAsync(new AiInterpretRequestDto
        {
            PhoneNumber = "user1",
            Text = "Hola soy Juan Perez quiero agendar una cita para el 16 de octubre del 2026 a las 10:00 am en el calendario fake-calendar@invalid."
        }, CancellationToken.None);

        Assert.NotNull(result.CalendarEventResponse);
        Assert.Equal("evt1", result.CalendarEventResponse!.EventId);
        calendar.VerifyAll();
    }

    [Fact]
    public async Task InterpretAndScheduleAsync_WhenCalendarThrowsScheduleConflictException_ReturnsSpecificReplyMessage()
    {
        const string expected = "Lo siento, ese horario ya está ocupado en nuestra agenda. 📅 Para poder ayudarte, ¿qué otra hora o día te quedaría bien? Dime una nueva opción e intentamos agendarla de inmediato.";

        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto
                    {
                        Name = "schedule_appointment",
                        ArgumentsJson = "{\"name\":\"Juan Perez\",\"startTime\":\"2026-10-16T10:00:00-06:00\",\"followUpPhone\":\"5551112222\",\"consultationType\":\"SUBS\",\"dateOfBirth\":\"1990-01-01\"}"
                    }
                ]
            });

        calendar.Setup(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()))
            .ThrowsAsync(new ChatbotMedico.Services.CalendarService.ScheduleConflictException("overlap"));

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, new AlwaysValidWebhookSignatureValidator(), sedesRepository.Object, medicosRepository.Object,  logger);

        AiToolActionResultDto result = await sut.InterpretAndScheduleAsync(new AiInterpretRequestDto
        {
            PhoneNumber = "user1",
            Text = "Hola soy Juan Perez quiero agendar una cita para el 16 de octubre del 2026 a las 10:00 am."
        }, CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal(expected, result.ReplyMessage);
        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.Once);
    }

    [Fact]
    public async Task InterpretAndScheduleAsync_WhenGeminiFlashToolCallPresent_SchedulesEvent()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "gemini-3.6-flash",
                ToolCalls =
                [
                    new LlmToolCallDto
                    {
                        Name = "schedule_appointment",
                        ArgumentsJson = "{\"startTime\":\"2026-10-25T10:00:00-06:00\",\"name\":\"Juan Perez\",\"followUpPhone\":\"5551112222\",\"consultationType\":\"SUBS\",\"dateOfBirth\":\"1990-01-01\"}"
                    }
                ]
            });

        calendar.Setup(x => x.CreateEventAsync(It.Is<CreateCalendarEventRequestDto>(r =>
                r.Name == "Juan Perez" &&
                string.IsNullOrWhiteSpace(r.TimeZone) &&
                !string.IsNullOrWhiteSpace(r.DateOfBirth) &&
                r.StartTime.StartsWith("2026-10-25T10:00:00") &&
                r.EndTime.StartsWith("2026-10-25T10:45:00"))))
            .ReturnsAsync(new CreateCalendarEventResponseDto
            {
                EventId = "evt2",
                StartTime = "2026-10-25T10:00:00-06:00",
                EndTime = "2026-10-25T10:45:00-06:00",
                TimeZone = "America/Mexico_City"
            });

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, new AlwaysValidWebhookSignatureValidator(), sedesRepository.Object, medicosRepository.Object,  logger);

        var result = await sut.InterpretAndScheduleAsync(new AiInterpretRequestDto
        {
            PhoneNumber = "user1",
            Text = "Hola soy Juan Perez quiero agendar una cita para el 25 de octubre del 2026 a las 10:00 am en el calendario fake-calendar@invalid."
        }, CancellationToken.None);

        Assert.NotNull(result.CalendarEventResponse);
        Assert.Equal("evt2", result.CalendarEventResponse!.EventId);
        calendar.VerifyAll();
    }

    // ---------------------------------------------------------------
    // ProcessWhatsAppWebhookAsync(byte[] rawBody, CancellationToken)
    // ---------------------------------------------------------------

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenPayloadIsNotObject_Returns0()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, new AlwaysValidWebhookSignatureValidator(), sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = ToRawBody("[]");
        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(0, processed);
        llm.VerifyNoOtherCalls();
        calendar.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenJsonIsInvalid_Returns0()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, new AlwaysValidWebhookSignatureValidator(), sedesRepository.Object, medicosRepository.Object,  logger);

        byte[] rawBody = ToRawBody("esto no es json");
        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(0, processed);
        llm.VerifyNoOtherCalls();
        calendar.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenBodyIsEmpty_Returns0()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, new AlwaysValidWebhookSignatureValidator(), sedesRepository.Object, medicosRepository.Object, logger);

        int processed = await sut.ProcessWhatsAppWebhookAsync(Array.Empty<byte>(), CancellationToken.None);

        Assert.Equal(0, processed);
        llm.VerifyNoOtherCalls();
        calendar.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenMissingEntryArray_Returns0()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, new AlwaysValidWebhookSignatureValidator(), sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = ToRawBody("{}");
        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(0, processed);
        llm.VerifyNoOtherCalls();
        calendar.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenMessageTypeIsNotText_IgnoresMessage()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, new AlwaysValidWebhookSignatureValidator(), sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = BuildWebhookPayloadWithMessagesJson("{\"from\":\"user1\",\"type\":\"image\"}");
        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(0, processed);
        llm.VerifyNoOtherCalls();
        calendar.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenTextObjectMissing_IgnoresMessage()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, new AlwaysValidWebhookSignatureValidator(), sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = BuildWebhookPayloadWithMessagesJson("{\"from\":\"user1\",\"type\":\"text\"}");
        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(0, processed);
        llm.VerifyNoOtherCalls();
        calendar.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ProcessWhatsAppWebhookAsync_WhenTextBodyIsEmptyOrWhitespace_IgnoresMessage(string body)
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, new AlwaysValidWebhookSignatureValidator(), sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = BuildWebhookPayload(body);
        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(0, processed);
        llm.VerifyNoOtherCalls();
        calendar.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenSingleValidTextMessage_ProcessesAndReturns1()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ToolCallResponse());

        calendar.Setup(x => x.CreateEventAsync(It.Is<CreateCalendarEventRequestDto>(r =>
                r.Name == "Juan Perez" &&
                r.Phone == "" &&
                string.IsNullOrWhiteSpace(r.TimeZone) &&
                !string.IsNullOrWhiteSpace(r.DateOfBirth) &&
                r.StartTime.StartsWith("2026-10-16T10:00:00") &&
                r.EndTime.StartsWith("2026-10-16T10:45:00"))))
            .ReturnsAsync(CalendarOk(
                eventId: "evt_webhook_1",
                startTime: "2026-10-16T10:00:00-06:00",
                endTime: "2026-10-16T10:45:00-06:00"));

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, new AlwaysValidWebhookSignatureValidator(), sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = BuildWebhookPayload("Hola quiero una cita para el 16 de octubre del 2026 a las 10:00 am en el calendario fake-calendar@invalid");
        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(1, processed);
        llm.Verify(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()), Times.Once);
        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.Once);
        llm.VerifyNoOtherCalls();
        calendar.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenMultipleValidTextMessages_ProcessesAllAndReturnsCount()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        llm.SetupSequence(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ToolCallResponse(startTime: "2026-10-16T10:00:00-06:00"))
            .ReturnsAsync(ToolCallResponse(startTime: "2026-10-16T11:00:00-06:00"));

        calendar.SetupSequence(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()))
            .ReturnsAsync(CalendarOk(
                eventId: "evt_webhook_2a",
                startTime: "2026-10-16T10:00:00-06:00",
                endTime: "2026-10-16T10:45:00-06:00"))
            .ReturnsAsync(CalendarOk(
                eventId: "evt_webhook_2b",
                startTime: "2026-10-16T11:00:00-06:00",
                endTime: "2026-10-16T11:45:00-06:00"));

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, new AlwaysValidWebhookSignatureValidator(), sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = BuildWebhookPayload(
            "Mensaje 1",
            "Mensaje 2");

        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(2, processed);
        llm.Verify(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.Exactly(2));
        llm.VerifyNoOtherCalls();
        calendar.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenOneMessageThrows_ContinuesAndReturnsOnlySuccessfulCount()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        llm.SetupSequence(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("boom"))
            .ReturnsAsync(ToolCallResponse(startTime: "2026-10-16T10:00:00-06:00"));

        calendar.Setup(x => x.CreateEventAsync(It.Is<CreateCalendarEventRequestDto>(r =>
                string.IsNullOrWhiteSpace(r.TimeZone))))
            .ReturnsAsync(CalendarOk(
                eventId: "evt_webhook_3",
                startTime: "2026-10-16T10:00:00-06:00",
                endTime: "2026-10-16T10:45:00-06:00"));

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, new AlwaysValidWebhookSignatureValidator(), sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = BuildWebhookPayload(
            "Mensaje que truena",
            "Mensaje que sí agenda");

        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(1, processed);
        llm.Verify(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.Once);
        llm.VerifyNoOtherCalls();
        calendar.VerifyNoOtherCalls();
    }

    // ---------------------------------------------------------------
    // ProcessWhatsAppWebhookAsync(byte[] rawBody, string? signatureHeader, CancellationToken)
    // ---------------------------------------------------------------

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenSignatureIsInvalid_ReturnsFalseAndDoesNotProcess()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Strict);
        var signatureValidator = new Mock<IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(false);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = BuildWebhookPayload("Hola quiero una cita");
        bool ok = await sut.ProcessWhatsAppWebhookAsync(rawBody, "sha256=firma-invalida", CancellationToken.None);

        Assert.False(ok);
        signatureValidator.Verify(x => x.IsValid(rawBody, "sha256=firma-invalida"), Times.Once);
        llm.VerifyNoOtherCalls();
        calendar.VerifyNoOtherCalls();
        messageClient.VerifyNoOtherCalls();
        chatHistoryService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenSignatureIsValidAndJsonIsInvalid_ReturnsTrue()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var signatureValidator = new Mock<IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = ToRawBody("esto no es json");
        bool ok = await sut.ProcessWhatsAppWebhookAsync(rawBody, "sha256=firma-valida", CancellationToken.None);

        // Se responde true (200) para que Cloud Tasks no reintente un payload que nunca va a ser válido.
        Assert.True(ok);
        llm.VerifyNoOtherCalls();
        calendar.VerifyNoOtherCalls();
        messageClient.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenSignatureIsValidAndPayloadIsValid_ReturnsTrueAndProcessesMessage()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ToolCallResponse());

        calendar.Setup(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()))
            .ReturnsAsync(CalendarOk(
                eventId: "evt_webhook_4",
                startTime: "2026-10-16T10:00:00-06:00",
                endTime: "2026-10-16T10:45:00-06:00"));

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var signatureValidator = new Mock<IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(llm.Object, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = BuildWebhookPayload("Hola quiero una cita para el 16 de octubre del 2026 a las 10:00 am");
        bool ok = await sut.ProcessWhatsAppWebhookAsync(rawBody, "sha256=firma-valida", CancellationToken.None);

        Assert.True(ok);
        llm.Verify(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()), Times.Once);
        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.Once);
    }
}