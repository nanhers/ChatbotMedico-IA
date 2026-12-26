using ChatbotMedico.Application;
using ChatbotMedico.Client.LLMClient.Interfaces;
using ChatbotMedico.DTOs.AI;
using ChatbotMedico.DTOs.Calendar;
using ChatbotMedico.DTOs.LLM;
using ChatbotMedico.DTOs.Medicos;
using ChatbotMedico.DTOs.Messaging;
using ChatbotMedico.DTOs.Sedes;
using ChatbotMedico.Repository.Interfaces;
using ChatbotMedico.Services.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace ChatbotMedico.Tests;

public sealed class LlmToolOrchestratorUpcomingAppointmentsTests
{
    [Fact]
    public async Task InterpretAsync_WhenGetUpcomingAppointmentsToolCall_HappyPath_ReturnsDeterministicReplyMessage()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);

        // El backend debe responder directo con reply_message (sin segundo step)
        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "get_upcoming_appointments", ArgumentsJson = "{}" }
                ]
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto { Messages = [] });

        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        calendar.Setup(x => x.GetUpcomingAppointmentsByPhoneAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<UpcomingAppointmentDto>
            {
                new UpcomingAppointmentDto
                {
                    EventId = "evt-123",
                    Name = "Juan Perez",
                    StartTime = "2026-12-20T10:00:00-06:00",
                    EndTime = "2026-12-20T10:45:00-06:00"
                }
            });

        var availability = new Mock<IAvailabilityService>(MockBehavior.Strict);

        var sedesRepo = new Mock<ISedesRepository>(MockBehavior.Strict);
        sedesRepo.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SedeDto
            {
                Id = 1,
                GoogleMapsUrl = "https://maps.example.invalid"
            });

        var medicosRepo = new Mock<IMedicosRepository>(MockBehavior.Strict);
        medicosRepo.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MedicoDto
            {
                Id = 10,
                SedeId = 1,
                Nombre = "Dra. Geraldine",
                DescripcionConsultorio = "Consultorio 1"
            });

        var personalAdministrativoRepo = new Mock<IPersonalAdministrativoRepository>(MockBehavior.Strict);

        var sut = CreateSut(
            llm: llm,
            chatHistory: chatHistory,
            calendar: calendar,
            availability: availability,
            sedesRepo: sedesRepo,
            medicosRepo: medicosRepo,
            personalAdministrativoRepo: personalAdministrativoRepo);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "mis citas" },
            CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);

        Assert.Equal(
            "Aquí tienes la próxima cita agendada con la Dra. Geraldine: ✅\r\n\r\n" +
            "1. 👤 Juan Perez\r\n" +
            " 📅 Domingo 20 de diciembre de 2026\r\n" +
            " ⏰ 10:00 hrs.\r\n\r\n" +
            "📍 Ubicación: Consultorio 1.\r\n" +
            "🗺️ Cómo llegar: https://maps.example.invalid\r\n" +
            "Nota importante: Para aprovechar al máximo la consulta en Endocrinología, recuerda acudir con tus estudios de laboratorio recientes *impresos* y tus recetas médicas anteriores.",
            result.ReplyMessage);

        Assert.DoesNotContain("evt-123", result.ReplyMessage);

        calendar.Verify(x => x.GetUpcomingAppointmentsByPhoneAsync("525555000000", It.IsAny<CancellationToken>()), Times.Once);

        // Solo debe llamarse al LLM una vez (no hay segundo step)
        llm.Verify(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task InterpretAsync_WhenGetUpcomingAppointmentsToolCall_ReturnsPluralHeaderAndEnumeration()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);

        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "get_upcoming_appointments", ArgumentsJson = "{}" }
                ]
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto { Messages = [] });

        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        calendar.Setup(x => x.GetUpcomingAppointmentsByPhoneAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<UpcomingAppointmentDto>
            {
                new UpcomingAppointmentDto
                {
                    EventId = "evt-123",
                    Name = "Juan Perez",
                    StartTime = "2026-12-20T10:00:00-06:00",
                    EndTime = "2026-12-20T10:45:00-06:00"
                },
                new UpcomingAppointmentDto
                {
                    EventId = "evt-456",
                    Name = "Maria Lopez",
                    StartTime = "2026-12-21T11:00:00-06:00",
                    EndTime = "2026-12-21T11:45:00-06:00"
                }
            });

        var availability = new Mock<IAvailabilityService>(MockBehavior.Strict);

        var sedesRepo = new Mock<ISedesRepository>(MockBehavior.Strict);
        sedesRepo.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SedeDto
            {
                Id = 1,
                GoogleMapsUrl = "https://maps.example.invalid"
            });

        var medicosRepo = new Mock<IMedicosRepository>(MockBehavior.Strict);
        medicosRepo.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MedicoDto
            {
                Id = 10,
                SedeId = 1,
                Nombre = "Dra. Geraldine",
                DescripcionConsultorio = "Consultorio 1"
            });

        var personalAdministrativoRepo = new Mock<IPersonalAdministrativoRepository>(MockBehavior.Strict);

        var sut = CreateSut(
            llm: llm,
            chatHistory: chatHistory,
            calendar: calendar,
            availability: availability,
            sedesRepo: sedesRepo,
            medicosRepo: medicosRepo,
            personalAdministrativoRepo: personalAdministrativoRepo);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "mis citas" },
            CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);

        Assert.StartsWith("Aquí tienes las próximas 2 citas agendadas con la Dra. Geraldine: ✅", result.ReplyMessage);
        Assert.Contains("\r\n\r\n1. 👤 Juan Perez\r\n", result.ReplyMessage);
        Assert.Contains("\r\n\r\n2. 👤 Maria Lopez\r\n", result.ReplyMessage);

        Assert.DoesNotContain("evt-123", result.ReplyMessage);
        Assert.DoesNotContain("evt-456", result.ReplyMessage);

        calendar.Verify(x => x.GetUpcomingAppointmentsByPhoneAsync("525555000000", It.IsAny<CancellationToken>()), Times.Once);
        llm.Verify(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task InterpretAsync_WhenGetUpcomingAppointmentsReturnsEmpty_ReturnsMensajeSinCitas()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "get_upcoming_appointments", ArgumentsJson = "{}" }
                ]
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto { Messages = [] });

        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        calendar.Setup(x => x.GetUpcomingAppointmentsByPhoneAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<UpcomingAppointmentDto>());

        var availability = new Mock<IAvailabilityService>(MockBehavior.Strict);

        var sedesRepo = new Mock<ISedesRepository>(MockBehavior.Strict);
        sedesRepo.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SedeDto { Id = 1 });

        var medicosRepo = new Mock<IMedicosRepository>(MockBehavior.Strict);
        medicosRepo.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MedicoDto { Id = 10, SedeId = 1 });

        var personalAdministrativoRepo = new Mock<IPersonalAdministrativoRepository>(MockBehavior.Strict);
        personalAdministrativoRepo.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatbotMedico.DTOs.PersonalAdministrativo.PersonalAdministrativoDto
            {
                Nombre = "Ana",
                DescripcionTelefonosAtencion = "55 1234 5678",
                DescripcionHorario = "L-V 9:00 a 18:00"
            });

        var sut = CreateSut(
            llm: llm,
            chatHistory: chatHistory,
            calendar: calendar,
            availability: availability,
            sedesRepo: sedesRepo,
            medicosRepo: medicosRepo,
            personalAdministrativoRepo: personalAdministrativoRepo);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "mis citas" },
            CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal(
            "No encontré una cita vigente a tu número, por lo que no puedo continuar con esta solicitud. " +
            "Si necesitas asistencia o requieres validar tus datos, puedes comunicarte directamente con nuestra asistente *Ana* al *55 1234 5678* (L-V 9:00 a 18:00).",
            result.ReplyMessage);

        calendar.Verify(x => x.GetUpcomingAppointmentsByPhoneAsync("525555000000", It.IsAny<CancellationToken>()), Times.Once);
        personalAdministrativoRepo.Verify(x => x.GetSingleAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task InterpretAsync_WhenGetUpcomingAppointmentsToolCallHasInvalidJson_ReturnsSafeFallbackReply()
    {
        var llm = new Mock<ILlmClient>(MockBehavior.Strict);
        llm.Setup(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LlmResponseDto
            {
                Provider = "fake",
                ToolCalls =
                [
                    new LlmToolCallDto { Name = "get_upcoming_appointments", ArgumentsJson = "{not-json" }
                ]
            });

        var chatHistory = new Mock<IChatHistoryService>(MockBehavior.Strict);
        chatHistory.Setup(x => x.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatHistoryConversationDto { Messages = [] });

        var availability = new Mock<IAvailabilityService>(MockBehavior.Strict);
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, calendar: calendar, availability: availability);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "mis citas" },
            CancellationToken.None);

        Assert.Equal("reply_message", result.ToolName);
        Assert.Equal("No pude interpretar tu mensaje.", result.ReplyMessage);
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
