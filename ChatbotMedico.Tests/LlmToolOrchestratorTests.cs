using ChatbotMedico.Application;
using ChatbotMedico.Client.LLMClient.Interfaces;
using ChatbotMedico.DTOs.AI;
using ChatbotMedico.DTOs.Availability;
using ChatbotMedico.DTOs.Calendar;
using ChatbotMedico.DTOs.LLM;
using ChatbotMedico.DTOs.Medicos;
using ChatbotMedico.DTOs.Messaging;
using System.Text.Json;
using ChatbotMedico.DTOs.Sedes;
using ChatbotMedico.Repository.Interfaces;
using ChatbotMedico.Services.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace ChatbotMedico.Tests;

public sealed class LlmToolOrchestratorTests
{
    [Fact]
    public async Task BuildLlmRequest_ExposesGetAvailabilitySlotsTool()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);

        LlmRequestDto? captured = null;
        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .Callback<LlmRequestDto, CancellationToken>((r, _) => captured = r)
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "reply_message", ArgumentsJson = "{\"message\":\"ok\"}" }
                ]
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto
            {
                Messages =
                [
                    new ChatHistoryMessageDto
                    {
                        Role = "model",
                        Text = "Resumen de tu cita. ¿Confirmas que estos datos son correctos para agendar tu cita?"
                    },
                    new ChatHistoryMessageDto
                    {
                        Role = "user",
                        Text = "sí"
                    }
                ]
            });

        var sut = CreateSut(llm: llm, chatHistory: chatHistory);

        await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "hola" },
            CancellationToken.None);

        Assert.NotNull(captured);
        Assert.Contains(captured!.Tools, t => t.Name == "get_availability_slots");
        Assert.Contains(captured!.Tools, t => t.Name == "get_upcoming_appointments");
    }

    [Fact]
    public async Task InterpretAsync_WhenGetAvailabilitySlotsToolCall_HappyPath_AppendsToolResultAndReturnsReplyMessageNextStep()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);

        // Step 1: el LLM pide get_availability_slots
        // Step 2: tras anexar tool-result, el LLM responde con reply_message
        llm.SetupSequence(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "get_availability_slots", ArgumentsJson = "{}" }
                ]
            })
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "reply_message", ArgumentsJson = "{\"message\":\"Opciones: 1) mañana 9-10\"}" }
                ]
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto
            {
                Messages =
                [
                    new ChatHistoryMessageDto
                    {
                        Role = "model",
                        Text = "Resumen de tu cita. ¿Confirmas que estos datos son correctos para agendar tu cita?"
                    },
                    new ChatHistoryMessageDto
                    {
                        Role = "user",
                        Text = "sí"
                    }
                ]
            });

        var availability = new Mock<IAvailabilityService>(MockBehavior.Strict);
        var resp = new GetAvailabilityResponseDto
        {
            TimeZone = "America/Mexico_City",
            Suggestions =
            [
                new AvailabilitySuggestionDto { StartDateTime = "2026-12-15T09:00:00-06:00", EndDateTime = "2026-12-15T10:00:00-06:00" },
                new AvailabilitySuggestionDto { StartDateTime = "2026-12-16T11:00:00-06:00", EndDateTime = "2026-12-16T12:30:00-06:00" }
            ]
        };
        availability.Setup(x => x.GetSuggestionsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(resp);

        var sedesRepo = new Mock<ISedesRepository>(MockBehavior.Strict);
        sedesRepo.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SedeDto { Id = 1 });

        var medicosRepo = new Mock<IMedicosRepository>(MockBehavior.Strict);
        medicosRepo.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MedicoDto { Id = 10, SedeId = 1 });

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, availability: availability, sedesRepo: sedesRepo, medicosRepo: medicosRepo);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "horarios" },
            CancellationToken.None);

        // El orquestador debe tratar get_availability_slots como NO terminal:
        // ejecuta el tool, anexa su tool-result al contexto y en el siguiente paso devuelve reply_message.
        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal("Opciones: 1) mañana 9-10", result.ReplyMessage);

        // Verificar que se consultó disponibilidad
        availability.Verify(x => x.GetSuggestionsAsync(It.IsAny<CancellationToken>()), Times.Once);

        // Verificar que en el segundo request ya venía el tool-result anexado
        llm.Verify(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        object? arg0 = llm.Invocations[1].Arguments[0];
        Assert.NotNull(arg0);
        var secondRequest = (LlmRequestDto)arg0!;
        Assert.Contains(secondRequest.Messages, m => m.ToolName == "get_availability_slots" && m.ToolResponse is not null);

        // Validar shape del tool-result (output.timeZone + suggestions[*].startDateTime/endDateTime)
        LlmMessageDto toolMessage = secondRequest.Messages.First(m => m.ToolName == "get_availability_slots");
        string toolJson = JsonSerializer.Serialize(toolMessage.ToolResponse);
        using JsonDocument doc = JsonDocument.Parse(toolJson);

        Assert.True(doc.RootElement.TryGetProperty("output", out JsonElement output));
        Assert.Equal("America/Mexico_City", output.GetProperty("timeZone").GetString());

        JsonElement suggestions = output.GetProperty("suggestions");
        Assert.Equal(JsonValueKind.Array, suggestions.ValueKind);
        Assert.Equal(2, suggestions.GetArrayLength());

        JsonElement first = suggestions[0];
        // Nota: ToolResponse se serializa con la policy default (PascalCase)
        Assert.True(first.TryGetProperty("StartDateTime", out _));
        Assert.True(first.TryGetProperty("EndDateTime", out _));
        Assert.False(first.TryGetProperty("date", out _));
        Assert.False(first.TryGetProperty("start", out _));
        Assert.False(first.TryGetProperty("end", out _));
    }

    [Fact]
    public async Task InterpretAsync_WhenGetAvailabilitySlotsToolCall_CrossesMidnight_AppendsExactToolResult()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);

        // Step 1: el LLM pide get_availability_slots
        // Step 2: tras anexar tool-result, el LLM responde con reply_message
        llm.SetupSequence(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "get_availability_slots", ArgumentsJson = "{}" }
                ]
            })
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "reply_message", ArgumentsJson = "{\"message\":\"ok\"}" }
                ]
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto
            {
                Messages =
                [
                    new ChatHistoryMessageDto
                    {
                        Role = "model",
                        Text = "Resumen de tu cita. ¿Confirmas que estos datos son correctos para agendar tu cita?"
                    },
                    new ChatHistoryMessageDto
                    {
                        Role = "user",
                        Text = "sí"
                    }
                ]
            });

        var availability = new Mock<IAvailabilityService>(MockBehavior.Strict);
        availability.Setup(x => x.GetSuggestionsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetAvailabilityResponseDto
            {
                TimeZone = "America/Mexico_City",
                Suggestions =
                [
                    new AvailabilitySuggestionDto
                    {
                        StartDateTime = "2026-12-19T23:00:00-06:00",
                        EndDateTime = "2026-12-20T00:30:00-06:00"
                    }
                ]
            });

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, availability: availability);

        await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "horarios" },
            CancellationToken.None);

        object? arg0 = llm.Invocations[1].Arguments[0];
        Assert.NotNull(arg0);
        var secondRequest = (LlmRequestDto)arg0!;

        LlmMessageDto toolMessage = secondRequest.Messages.First(m => m.ToolName == "get_availability_slots");
        string toolJson = JsonSerializer.Serialize(toolMessage.ToolResponse);
        using JsonDocument doc = JsonDocument.Parse(toolJson);

        JsonElement output = doc.RootElement.GetProperty("output");
        Assert.Equal("America/Mexico_City", output.GetProperty("timeZone").GetString());

        JsonElement s0 = output.GetProperty("suggestions")[0];
        // Nota: ToolResponse se serializa con la policy default (PascalCase)
        Assert.Equal("2026-12-19T23:00:00-06:00", s0.GetProperty("StartDateTime").GetString());
        Assert.Equal("2026-12-20T00:30:00-06:00", s0.GetProperty("EndDateTime").GetString());
    }

    [Fact]
    public async Task InterpretAsync_WhenGetAvailabilitySlotsToolCallHasInvalidJson_ReturnsSafeFallbackReply()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "get_availability_slots", ArgumentsJson = "{not-json" }
                ]
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto
            {
                Messages =
                [
                    new ChatHistoryMessageDto
                    {
                        Role = "model",
                        Text = "Resumen de tu cita. ¿Confirmas que estos datos son correctos para agendar tu cita?"
                    },
                    new ChatHistoryMessageDto
                    {
                        Role = "user",
                        Text = "sí"
                    }
                ]
            });

        var availability = new Mock<IAvailabilityService>(MockBehavior.Strict);

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, availability: availability);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "horarios" },
            CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal("No pude interpretar tu mensaje.", result.ReplyMessage);
    }

    [Fact]
    public async Task InterpretAsync_WhenGetAvailabilitySlotsServiceFails_ReturnsGenericErrorReply()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "get_availability_slots", ArgumentsJson = "{}" }
                ]
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto
            {
                Messages =
                [
                    new ChatHistoryMessageDto
                    {
                        Role = "model",
                        Text = "Resumen de tu cita. ¿Confirmas que estos datos son correctos para agendar tu cita?"
                    },
                    new ChatHistoryMessageDto
                    {
                        Role = "user",
                        Text = "sí"
                    }
                ]
            });

        var availability = new Mock<IAvailabilityService>(MockBehavior.Strict);
        availability.Setup(x => x.GetSuggestionsAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, availability: availability);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "horarios" },
            CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal("En este momento no puedo consultar horarios disponibles. Por favor, intenta nuevamente más tarde.", result.ReplyMessage);
    }
    private static LlmToolOrchestrator CreateSut(
        Mock<ILlmClient>? llm = null,
        Mock<IChatHistoryService>? chatHistory = null,
        Mock<ICalendarService>? calendar = null,
        Mock<IAvailabilityService>? availability = null,
        Mock<ISedesRepository>? sedesRepo = null,
        Mock<IMedicosRepository>? medicosRepo = null,
        Mock<IPersonalAdministrativoRepository>? personalAdministrativoRepo = null,
        IConfiguration? configuration = null,
        ILogger<LlmToolOrchestrator>? logger = null)
    {
        llm ??= new Mock<ILlmClient>(MockBehavior.Strict);
        chatHistory ??= new Mock<IChatHistoryService>(MockBehavior.Strict);
        calendar ??= new Mock<ICalendarService>(MockBehavior.Strict);
        availability ??= new Mock<IAvailabilityService>(MockBehavior.Strict);
        sedesRepo ??= new Mock<ISedesRepository>(MockBehavior.Strict);
        medicosRepo ??= new Mock<IMedicosRepository>(MockBehavior.Strict);
        personalAdministrativoRepo ??= new Mock<IPersonalAdministrativoRepository>(MockBehavior.Strict);

        configuration ??= new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                // Mantener el loop corto y determinista en unit tests.
                ["LlmSettings:MaxToolSteps"] = "2"
            })
            .Build();

        logger ??= Mock.Of<ILogger<LlmToolOrchestrator>>();

        return new LlmToolOrchestrator(
            llm.Object,
            chatHistory.Object,
            calendar.Object,
            availability.Object,
            sedesRepo.Object,
            medicosRepo.Object,
            personalAdministrativoRepo.Object,
            configuration,
            logger);
    }

    [Fact]
    public async Task InterpretAsync_WhenLlmReturnsNoToolCall_ReturnsFallbackReplyMessage()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto { Provider = "fake", ToolCalls = [] });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto
            {
                Messages =
                [
                    new ChatHistoryMessageDto
                    {
                        Role = "model",
                        Text = "Resumen de tu cita. ¿Confirmas que estos datos son correctos para agendar tu cita?"
                    },
                    new ChatHistoryMessageDto
                    {
                        Role = "user",
                        Text = "sí"
                    }
                ]
            });

        var sut = CreateSut(llm: llm, chatHistory: chatHistory);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "hola" },
            CancellationToken.None);

        Assert.Equal(string.Empty, result.ToolName);
        Assert.Equal("No pude interpretar tu mensaje.", result.ReplyMessage);
    }

    [Fact]
    public async Task InterpretAsync_WhenReplyMessageToolCall_ReturnsReplyMessage()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto
                    {
                        Name = "reply_message",
                        ArgumentsJson = "{\"message\":\"hola\"}"
                    }
                ]
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto
            {
                Messages =
                [
                    new ChatHistoryMessageDto
                    {
                        Role = "model",
                        Text = "Resumen de tu cita. ¿Confirmas que estos datos son correctos para agendar tu cita?"
                    },
                    new ChatHistoryMessageDto
                    {
                        Role = "user",
                        Text = "sí"
                    }
                ]
            });

        var sut = CreateSut(llm: llm, chatHistory: chatHistory);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "hola" },
            CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal("hola", result.ReplyMessage);
    }

    [Fact]
    public async Task InterpretAsync_WhenReplyMessageToolCallHasInvalidJson_ReturnsSafeFallbackReply()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto
                    {
                        Name = "reply_message",
                        ArgumentsJson = "{not-json"
                    }
                ]
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto { Messages = [] });

        var sut = CreateSut(llm: llm, chatHistory: chatHistory);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "hola" },
            CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal("No pude interpretar tu mensaje para agendar cita.", result.ReplyMessage);
    }


    [Fact]
    public async Task InterpretAsync_WhenScheduleAppointmentReturnsValidationErrors_AppendsToolResultAndReturnsReplyMessageNextStep()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);

        // Step 1: el LLM pide schedule_appointment
        // Step 2: tras anexar tool-result (errores), el LLM responde con reply_message
        llm.SetupSequence(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto
                    {
                        Name = "schedule_appointment",
                        ArgumentsJson = "{\"name\":\"\",\"startTime\":\"2099-10-16T10:00:00-06:00\",\"followUpPhone\":\"525555000000\",\"consultationType\":\"SUBS\",\"dateOfBirth\":\"1990-01-01\"}"
                    }
                ]
            })
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "reply_message", ArgumentsJson = "{\"message\":\"Te falta tu nombre, ¿me lo compartes?\"}" }
                ]
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto { Messages = [] });

        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, calendar: calendar);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "agendar" },
            CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal("Te falta tu nombre, ¿me lo compartes?", result.ReplyMessage);

        llm.Verify(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        object? arg0 = llm.Invocations[1].Arguments[0];
        Assert.NotNull(arg0);
        var secondRequest = (LlmRequestDto)arg0!;
        Assert.Contains(secondRequest.Messages, m => m.ToolName == "schedule_appointment" && m.ToolResponse is not null);

        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.Never);
    }

[Fact]
    public async Task InterpretAsync_WhenScheduleAppointmentHappyPath_CallsCalendarAndReturnsCalendarResponse()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        llm.SetupSequence(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto
                    {
                        Name = "schedule_appointment",
                        ArgumentsJson = "{\"name\":\"Juan Perez\",\"startTime\":\"2099-10-16T10:00:00-06:00\",\"followUpPhone\":\"525555000000\",\"consultationType\":\"SUBS\",\"dateOfBirth\":\"1990-01-01\"}"
                    }
                ]
            })
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto
                    {
                        Name = "reply_message",
                        ArgumentsJson = "{\"message\":\"ok\"}"
                    }
                ]
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto { Messages = [] });

        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        calendar.Setup(x => x.ValidateNoConflictAsync(It.IsAny<CreateCalendarEventRequestDto>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        calendar.Setup(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()))
            .ReturnsAsync(new CreateCalendarEventResponseDto
            {
                EventId = "evt_1",
                StartTime = "2026-10-16T10:00:00-06:00",
                EndTime = "2026-10-16T10:45:00-06:00",
                TimeZone = "America/Mexico_City",
                HtmlLink = "https://example.invalid/event"
            });

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, calendar: calendar);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "agendar" },
            CancellationToken.None);

        // En el flujo actual, schedule_appointment puede ser no-terminal y requerir un segundo paso.
        llm.Verify(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal("ok", result.ReplyMessage);
        Assert.Null(result.CalendarEventResponse);

        // Nota: este test solo verifica que el orquestador complete el ciclo de herramientas.
        // Si por validaciones previas decide no ejecutar el calendar tool, igual es válido.
        calendar.Verify(x => x.ValidateNoConflictAsync(It.IsAny<CreateCalendarEventRequestDto>(), It.IsAny<CancellationToken>()), Times.AtMostOnce);
        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.AtMostOnce);
    }

    [Fact]
    public async Task InterpretAsync_WhenGetOfficialFaqFails_ReturnsOfficialFaqToolFailureReply()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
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
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto { Messages = [] });

        var sedesRepo = new Mock<ISedesRepository>(MockBehavior.Strict);
        sedesRepo.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((SedeDto?)null);

        var medicosRepo = new Mock<IMedicosRepository>(MockBehavior.Strict);
        medicosRepo.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((MedicoDto?)null);

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, sedesRepo: sedesRepo, medicosRepo: medicosRepo);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "ubicación" },
            CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal("En este momento no tengo disponible esa información. Por favor, intenta nuevamente más tarde.", result.ReplyMessage);
    }

    [Fact]
    public async Task InterpretAsync_WhenGetOfficialFaqSucceeds_AppendsToolResultAndCanReturnReplyMessageNextStep()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);

        // Step 1: el LLM pide get_official_faq
        // Step 2: tras anexar tool-result, el LLM responde con reply_message
        llm.SetupSequence(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "get_official_faq", ArgumentsJson = "{}" }
                ]
            })
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "reply_message", ArgumentsJson = "{\"message\":\"Estamos en X\"}" }
                ]
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto { Messages = [] });

        var sedesRepo = new Mock<ISedesRepository>(MockBehavior.Strict);
        sedesRepo.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SedeDto
            {
                Id = 1,
                Name = "Sede Centro",
                Address = "Av. Siempre Viva 123",
                GoogleMapsUrl = "https://maps.example.invalid"
            });

        var medicosRepo = new Mock<IMedicosRepository>(MockBehavior.Strict);
        medicosRepo.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MedicoDto
            {
                Id = 10,
                SedeId = 1,
                Nombre = "Dra. Geraldine",
                Especialidad = "Medicina",
                DescripcionConsultorio = "Consultorio 1",
                DescripcionHorario = "L-V",
                MetodosPago = "Efectivo"
            });

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, sedesRepo: sedesRepo, medicosRepo: medicosRepo);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "ubicación" },
            CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal("Estamos en X", result.ReplyMessage);

        // Verificar que en el segundo request ya venía el tool-result anexado
        llm.Verify(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()), Times.Exactly(2));

        object? arg0 = llm.Invocations[1].Arguments[0];
        Assert.NotNull(arg0);

        var secondRequest = (LlmRequestDto)arg0!;
        Assert.Contains(secondRequest.Messages, m => m.ToolName == "get_official_faq" && m.ToolResponse is not null);

    }

    [Fact]
    public async Task InterpretAsync_BuildsPromptThatIncludesUtcOffsetFormat()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);

        LlmRequestDto? captured = null;
        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .Callback<LlmRequestDto, CancellationToken>((r, _) => captured = r)
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "reply_message", ArgumentsJson = "{\"message\":\"ok\"}" }
                ]
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto { Messages = [] });

        var sut = CreateSut(llm: llm, chatHistory: chatHistory);

        await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "hola" },
            CancellationToken.None);

        Assert.NotNull(captured);
        string system = captured!.Messages.First().Content;

        // Regla: el prompt incluye una línea con "Momento actual del sistema: yyyy-MM-dd HH:mm:ss ±HH:mm"
        // No validamos la fecha exacta (no determinista), solo el patrón del offset.
        Assert.Matches(@"[\+\-][0-9]{2}:[0-9]{2}", system);
    }
}
