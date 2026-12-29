using ChatbotMedico.Application;
using ChatbotMedico.Client.LLMClient.Interfaces;
using ChatbotMedico.DTOs.AI;
using ChatbotMedico.DTOs.Calendar;
using ChatbotMedico.DTOs.LLM;
using ChatbotMedico.DTOs.Messaging;
using ChatbotMedico.Repository.Interfaces;
using ChatbotMedico.Services.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using System.Text.Json;
using Xunit;

namespace ChatbotMedico.Tests;

public sealed class LlmToolOrchestratorCancelAppointmentTests
{
    [Fact]
    public async Task InterpretAsync_WhenCancelAppointmentHappyPath_CallsCalendarCancelOnce()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);

        // Step 1: LLM calls cancel_appointment
        llm.SetupSequence(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "cancel_appointment", ArgumentsJson = "{\"eventId\":\"evt_123\"}" }
                ]
            })
            // Step 2: LLM final reply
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
                        Text = "Resumen de cancelación. ¿Confirmas que quieres cancelar esta cita?"
                    },
                    new ChatHistoryMessageDto
                    {
                        Role = "user",
                        Text = "sí"
                    }
                ]
            });

        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        calendar.Setup(x => x.CancelEventAsync("evt_123", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, calendar: calendar);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "cancela" },
            CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        calendar.Verify(x => x.CancelEventAsync("evt_123", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task InterpretAsync_WhenCancelAppointmentWithoutConfirmation_DoesNotCallCalendarCancel()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);

        // Step 1: LLM calls cancel_appointment (but backend should block)
        // Step 2: LLM replies
        llm.SetupSequence(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "cancel_appointment", ArgumentsJson = "{\"eventId\":\"evt_123\"}" }
                ]
            })
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "reply_message", ArgumentsJson = "{\"message\":\"pide confirmación\"}" }
                ]
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto
            {
                Messages =
                [
                    new ChatHistoryMessageDto { Role = "model", Text = "otro mensaje" },
                    new ChatHistoryMessageDto { Role = "user", Text = "sí" }
                ]
            });

        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, calendar: calendar);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "cancela" },
            CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        calendar.Verify(x => x.CancelEventAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);

        // Verify LLM got a tool-result with validation error
        Assert.True(llm.Invocations.Count >= 2);
        object? secondReqObj = llm.Invocations[1].Arguments[0];
        Assert.NotNull(secondReqObj);
        var secondReq = (LlmRequestDto)secondReqObj!;
        LlmMessageDto toolMsg = Assert.Single(secondReq.Messages, m => m.ToolName == "cancel_appointment");
        string json = JsonSerializer.Serialize(toolMsg.ToolResponse);
        Assert.Contains("CONFIRMATION_REQUIRED", json);
    }

    [Fact]
    public async Task InterpretAsync_WhenGetUpcomingAppointments_AppendsPayloadWithEventId()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);

        // Step 1: LLM calls get_upcoming_appointments
        // Step 2: LLM replies
        llm.SetupSequence(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "get_upcoming_appointments", ArgumentsJson = "{}" }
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
            .ReturnsAsync(new ChatHistoryConversationDto { Messages = [] });

        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        calendar.Setup(x => x.GetUpcomingAppointmentsByPhoneAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<UpcomingAppointmentDto>
            {
                new UpcomingAppointmentDto { EventId = "evt_1", Name = "Juan", StartTime = "2026-12-20T10:00:00-06:00", EndTime = "2026-12-20T10:45:00-06:00" },
                new UpcomingAppointmentDto { EventId = "evt_2", Name = "Ana", StartTime = "2026-12-21T10:00:00-06:00", EndTime = "2026-12-21T10:45:00-06:00" }
            });

        // PersonalAdministrativo not used when there are appointments, but keep strict mocks for ctor.
        var personalRepo = new Mock<IPersonalAdministrativoRepository>(MockBehavior.Strict);
        var sedesRepo = new Mock<ISedesRepository>(MockBehavior.Strict);
        var medicosRepo = new Mock<IMedicosRepository>(MockBehavior.Strict);

        var sut = CreateSut(
            llm: llm,
            chatHistory: chatHistory,
            calendar: calendar,
            personalAdministrativoRepo: personalRepo,
            sedesRepo: sedesRepo,
            medicosRepo: medicosRepo);

        await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "mis citas" },
            CancellationToken.None);

        // Buscar el request que YA trae el tool-result de get_upcoming_appointments
        var reqWithTool = llm.Invocations
            .Select(i => i.Arguments[0])
            .OfType<LlmRequestDto>()
            .FirstOrDefault(r => r.Messages.Any(m => m.ToolName == "get_upcoming_appointments"));

        Assert.NotNull(reqWithTool);
        LlmMessageDto toolMsg = Assert.Single(reqWithTool!.Messages, m => m.ToolName == "get_upcoming_appointments");
        string json = JsonSerializer.Serialize(toolMsg.ToolResponse);

        Assert.Contains("\"eventId\":\"evt_1\"", json);
        Assert.Contains("\"eventId\":\"evt_2\"", json);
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
}
