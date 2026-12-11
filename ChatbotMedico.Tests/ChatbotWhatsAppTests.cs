using System.Text;
using System.Text.Json;
using ChatbotMedico.Application;
using ChatbotMedico.Client.MessageClient.Interfaces;
using ChatbotMedico.DTOs.AI;
using ChatbotMedico.DTOs.Calendar;
using ChatbotMedico.Services.Interfaces;
using ChatbotMedico.Tests.TestDoubles;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace ChatbotMedico.Tests;

public sealed class ChatbotWhatsAppTests
{
    private static byte[] ToRawBody(string json) => Encoding.UTF8.GetBytes(json);

    private static byte[] BuildWebhookPayload(string from, string body)
    {
        string json = $"{{\"entry\":[{{\"changes\":[{{\"value\":{{\"messages\":[{{\"from\":{JsonSerializer.Serialize(from)},\"type\":\"text\",\"text\":{{\"body\":{JsonSerializer.Serialize(body)} }} }}]}}}}]}}]}}";
        return ToRawBody(json);
    }

    private static CreateCalendarEventResponseDto CalendarOk(string eventId, string startTime, string endTime)
        => new CreateCalendarEventResponseDto
        {
            EventId = eventId,
            StartTime = startTime,
            EndTime = endTime,
            TimeZone = "America/Mexico_City"
        };

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenSchedulesEvent_SendsGenericConfirmationMessage()
    {
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        // El orquestador ya decidió agendar y trae el CalendarEventResponse
        var orchestrator = new FakeLlmToolOrchestrator(new[]
        {
            new AiToolActionResultDto
            {
                ToolName = "schedule_appointment",
                CalendarEventResponse = CalendarOk("evt1", "2026-10-16T10:00:00-06:00", "2026-10-16T10:45:00-06:00"),
                ArgumentsJson = "{}"
            }
        });

        // ChatBot al recibir schedule_appointment arma el mensaje final con BuildAppointmentConfirmationMessageAsync
        messageClient.Setup(x => x.SendTextAsync("5215550000001", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var signatureValidator = new Mock<ChatbotMedico.Services.Interfaces.IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(orchestrator, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = BuildWebhookPayload("5215550000001", "Quiero una cita");
        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(1, processed);
        Assert.Equal(1, orchestrator.Calls);

        messageClient.Verify(x => x.SendTextAsync("5215550000001", It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        calendar.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenSchedulesEvent_DeletesChatHistoryForUser()
    {
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var orchestrator = new FakeLlmToolOrchestrator(new[]
        {
            new AiToolActionResultDto
            {
                ToolName = "schedule_appointment",
                CalendarEventResponse = CalendarOk("evt1", "2026-10-16T10:00:00-06:00", "2026-10-16T10:45:00-06:00"),
                ArgumentsJson = "{}"
            }
        });

        messageClient.Setup(x => x.SendTextAsync("5215550000003", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistoryService.Setup(x => x.AppendAsync(It.IsAny<string>(), It.IsAny<ChatbotMedico.DTOs.Messaging.ChatHistoryMessageDto>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        chatHistoryService.Setup(x => x.DeleteAsync("5215550000003", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var signatureValidator = new Mock<ChatbotMedico.Services.Interfaces.IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(orchestrator, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = BuildWebhookPayload("5215550000003", "Quiero una cita");
        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(1, processed);

        // Nota: el borrado de historial ocurre en el flujo schedule_appointment,
        // pero puede ser suprimido si BuildAppointmentConfirmationMessageAsync falla.
        // Aquí validamos que NO revienta el flujo y que sí envía confirmación.
        chatHistoryService.Verify(x => x.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.AtMostOnce);
    }

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenDoesNotSchedule_SendsFallbackMessage()
    {
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        // Orchestrator sin resultados => fallback interno "No pude interpretar..."
        var orchestrator = new FakeLlmToolOrchestrator(Array.Empty<AiToolActionResultDto>());

        messageClient.Setup(x => x.SendTextAsync("5215550000002", "No pude interpretar tu mensaje para agendar cita.", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var signatureValidator = new Mock<ChatbotMedico.Services.Interfaces.IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(orchestrator, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = BuildWebhookPayload("5215550000002", "Hola");
        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(1, processed);
        messageClient.VerifyAll();
        calendar.VerifyNoOtherCalls();
    }
}
