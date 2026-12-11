using System.Text;
using System.Text.Json;
using ChatbotMedico.Application;
using ChatbotMedico.Client.MessageClient.Interfaces;
using ChatbotMedico.DTOs.AI;
using ChatbotMedico.Services.Interfaces;
using ChatbotMedico.Tests.TestDoubles;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace ChatbotMedico.Tests;

public sealed class ChatbotReplyMessageToolTests
{
    private static byte[] ToRawBody(string json) => Encoding.UTF8.GetBytes(json);

    private static byte[] BuildWebhookPayload(string from, string body)
    {
        string json = $"{{\"entry\":[{{\"changes\":[{{\"value\":{{\"messages\":[{{\"from\":{JsonSerializer.Serialize(from)},\"type\":\"text\",\"text\":{{\"body\":{JsonSerializer.Serialize(body)} }} }}]}}}}]}}]}}";
        return ToRawBody(json);
    }

    [Fact]
    public async Task Chatbot_ReplyMessageTool_WhenOrchestratorReturnsReplyMessage_ReturnsReplyActionWithMessage()
    {
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var orchestrator = new FakeLlmToolOrchestrator(new[]
        {
            new AiToolActionResultDto
            {
                ToolName = "reply_message",
                ReplyMessage = "¿Para qué fecha y hora desea la cita?",
                ArgumentsJson = "{\"message\":\"¿Para qué fecha y hora desea la cita?\"}"
            }
        });

        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var signatureValidator = new Mock<ChatbotMedico.Services.Interfaces.IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(orchestrator, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "user1", Text = "Quiero una cita" },
            CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal("¿Para qué fecha y hora desea la cita?", result.ReplyMessage);
        Assert.Null(result.CalendarEventResponse);

        Assert.Equal(1, orchestrator.Calls);
        calendar.VerifyNoOtherCalls();
        messageClient.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Chatbot_ReplyMessageTool_WhenOrchestratorReturnsFallback_ReturnsFallbackReplyMessage()
    {
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        // FakeLlmToolOrchestrator sin resultados => fallback interno
        var orchestrator = new FakeLlmToolOrchestrator(Array.Empty<AiToolActionResultDto>());

        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var signatureValidator = new Mock<ChatbotMedico.Services.Interfaces.IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(orchestrator, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "user1", Text = "Hola" },
            CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal("No pude interpretar tu mensaje para agendar cita.", result.ReplyMessage);

        Assert.Equal(1, orchestrator.Calls);
        calendar.VerifyNoOtherCalls();
        messageClient.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Chatbot_ReplyMessageTool_Webhook_WhenReplyMessage_SendsReplyToUser()
    {
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var orchestrator = new FakeLlmToolOrchestrator(new[]
        {
            new AiToolActionResultDto
            {
                ToolName = "reply_message",
                ReplyMessage = "Necesito fecha y hora",
                ArgumentsJson = "{\"message\":\"Necesito fecha y hora\"}"
            }
        });

        messageClient.Setup(x => x.SendTextAsync("user1", "Necesito fecha y hora", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var signatureValidator = new Mock<ChatbotMedico.Services.Interfaces.IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(orchestrator, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = BuildWebhookPayload("user1", "Quiero una cita");
        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(1, processed);
        Assert.Equal(1, orchestrator.Calls);

        messageClient.VerifyAll();
        calendar.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Chatbot_ReplyMessageTool_Webhook_WhenFallback_SendsFallbackToUser()
    {
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        var orchestrator = new FakeLlmToolOrchestrator(Array.Empty<AiToolActionResultDto>());

        messageClient.Setup(x => x.SendTextAsync("user1", "No pude interpretar tu mensaje para agendar cita.", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var signatureValidator = new Mock<ChatbotMedico.Services.Interfaces.IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(orchestrator, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = BuildWebhookPayload("user1", "mensaje raro");
        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(1, processed);
        Assert.Equal(1, orchestrator.Calls);

        messageClient.VerifyAll();
        calendar.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Chatbot_ReplyMessageTool_Webhook_WhenReplyMessageIsWhitespace_SendsFallbackToUser()
    {
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        var messageClient = new Mock<IMessageClient>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<ChatBot>>();

        // ChatBot convierte reply whitespace en fallback antes de enviar.
        var orchestrator = new FakeLlmToolOrchestrator(new[]
        {
            new AiToolActionResultDto
            {
                ToolName = "reply_message",
                ReplyMessage = "   ",
                ArgumentsJson = "{\"message\":\"   \"}"
            }
        });

        messageClient.Setup(x => x.SendTextAsync("user1", "No pude interpretar tu mensaje para agendar cita.", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var chatHistoryService = new Mock<IChatHistoryService>(MockBehavior.Loose);
        var signatureValidator = new Mock<ChatbotMedico.Services.Interfaces.IWebhookSignatureValidator>(MockBehavior.Strict);
        signatureValidator.Setup(x => x.IsValid(It.IsAny<byte[]>(), It.IsAny<string?>())).Returns(true);

        var sedesRepository = new Mock<ChatbotMedico.Repository.Interfaces.ISedesRepository>(MockBehavior.Loose);
        var medicosRepository = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Loose);

        var sut = new ChatBot(orchestrator, calendar.Object, messageClient.Object, chatHistoryService.Object, signatureValidator.Object, sedesRepository.Object, medicosRepository.Object, logger);

        byte[] rawBody = BuildWebhookPayload("user1", "Quiero una cita");
        int processed = await sut.ProcessWhatsAppWebhookAsync(rawBody, CancellationToken.None);

        Assert.Equal(1, processed);
        Assert.Equal(1, orchestrator.Calls);

        messageClient.VerifyAll();
        calendar.VerifyNoOtherCalls();
    }
}
