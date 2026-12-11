using System.Text;
using System.Text.Json;
using ChatbotMedico.Application;
using ChatbotMedico.Client.MessageClient.Interfaces;
using ChatbotMedico.DTOs.AI;
using ChatbotMedico.DTOs.Calendar;
using ChatbotMedico.DTOs.Messaging;
using ChatbotMedico.Services.Interfaces;
using ChatbotMedico.Tests.TestDoubles;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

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

    private static CreateCalendarEventResponseDto CalendarOk(string eventId, string startTime, string endTime)
        => new CreateCalendarEventResponseDto
        {
            EventId = eventId,
            StartTime = startTime,
            EndTime = endTime,
            TimeZone = "America/Mexico_City"
        };

    // ---------------------------------------------------------------
    // InterpretAsync (ChatBot delega a ILlmToolOrchestrator)
    // ---------------------------------------------------------------

    [Fact]
    public async Task InterpretAsync_WhenOrchestratorReturnsReplyMessage_ReturnsSameReply()
    {
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var orchestrator = new FakeLlmToolOrchestrator(new[]
        {
            new AiToolActionResultDto { ToolName = "reply_message", ReplyMessage = "hola" }
        });

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var signatureValidator = new Mock<ChatbotMedico.Services.Interfaces.IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(orchestrator, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        AiToolActionResultDto result = await sut.InterpretAsync(new AiInterpretRequestDto { PhoneNumber = "user1", Text = "hola" }, CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal("hola", result.ReplyMessage);
        Assert.Equal(1, orchestrator.Calls);
    }

    [Fact]
    public async Task InterpretAsync_WhenOrchestratorReturnsScheduleAppointment_ReturnsScheduleAppointment()
    {
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var orchestrator = new FakeLlmToolOrchestrator(new[]
        {
            new AiToolActionResultDto
            {
                ToolName = "schedule_appointment",
                CalendarEventResponse = CalendarOk("evt1", "2026-10-16T10:00:00-06:00", "2026-10-16T10:45:00-06:00")
            }
        });

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var signatureValidator = new Mock<ChatbotMedico.Services.Interfaces.IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(orchestrator, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        AiToolActionResultDto result = await sut.InterpretAsync(new AiInterpretRequestDto { PhoneNumber = "user1", Text = "agenda" }, CancellationToken.None);

        Assert.Equal("schedule_appointment", result.ToolName);
        Assert.NotNull(result.CalendarEventResponse);
        Assert.Equal("evt1", result.CalendarEventResponse!.EventId);
    }

    // ---------------------------------------------------------------
    // ProcessWhatsAppWebhookAsync (parseo + persistencia + envío)
    // ---------------------------------------------------------------

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenPayloadIsNotObject_Returns0()
    {
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var orchestrator = new FakeLlmToolOrchestrator(Array.Empty<AiToolActionResultDto>());
        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Strict);
        var signatureValidator = new Mock<ChatbotMedico.Services.Interfaces.IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(orchestrator, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = Encoding.UTF8.GetBytes("[]");
        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(0, processed);
    }

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenSingleValidTextMessage_ProcessesAndReturns1()
    {
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var orchestrator = new FakeLlmToolOrchestrator(new[]
        {
            new AiToolActionResultDto { ToolName = "reply_message", ReplyMessage = "ok" }
        });

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        messageClient.Setup(x => x.SendTextAsync("user1", "ok", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var signatureValidator = new Mock<ChatbotMedico.Services.Interfaces.IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(orchestrator, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = BuildWebhookPayload("hola");
        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(1, processed);
        messageClient.VerifyAll();
    }

    [Fact]
    public async Task ProcessWhatsAppWebhookAsync_WhenMultipleValidTextMessages_ProcessesAllAndReturnsCount()
    {
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var orchestrator = new FakeLlmToolOrchestrator(new[]
        {
            new AiToolActionResultDto { ToolName = "reply_message", ReplyMessage = "r1" },
            new AiToolActionResultDto { ToolName = "reply_message", ReplyMessage = "r2" }
        });

        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        messageClient.Setup(x => x.SendTextAsync("user1", "r1", It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        messageClient.Setup(x => x.SendTextAsync("user2", "r2", It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var signatureValidator = new Mock<ChatbotMedico.Services.Interfaces.IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(orchestrator, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = BuildWebhookPayload("m1", "m2");
        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(2, processed);
        messageClient.VerifyAll();
    }
}
