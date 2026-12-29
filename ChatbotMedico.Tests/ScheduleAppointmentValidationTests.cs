using System.Text.Json;
using ChatbotMedico.Application;
using ChatbotMedico.Client.LLMClient.Interfaces;
using ChatbotMedico.DTOs.AI;
using ChatbotMedico.DTOs.Calendar;
using ChatbotMedico.DTOs.LLM;
using ChatbotMedico.DTOs.Messaging;
using ChatbotMedico.Repository.Interfaces;
using ChatbotMedico.Services;
using ChatbotMedico.Services.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace ChatbotMedico.Tests;

public sealed class ScheduleAppointmentValidationTests
{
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
        medicosRepo.Setup(x => x.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatbotMedico.DTOs.Medicos.MedicoDto { DuracionConsultaMinutos = 30 });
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

    private static Mock<ILlmClient> SetupScheduleAppointmentThenReplyMessage(string argsJson)
{
    var llm = new Mock<ILlmClient>(MockBehavior.Strict);
    llm.SetupSequence(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()))
        .ReturnsAsync(new LlmResponseDto
        {
            Provider = "fake",
            ToolCalls =
            [
                new LlmToolCallDto { Name = "schedule_appointment", ArgumentsJson = argsJson }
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
    return llm;
}

    private static Mock<IChatHistoryService> SetupEmptyHistory()
    {
        // Para schedule_appointment ahora se requiere que el historial indique que el asistente
        // envió el resumen con la pregunta de confirmación, antes de poder agendar.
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
        return chatHistory;
    }

    private static JsonDocument ParseErrorsFromSecondRequest(Mock<ILlmClient> llm)
{
    llm.Verify(x => x.GetResponseAsync(It.IsAny<LlmRequestDto>(), It.IsAny<CancellationToken>()), Times.Exactly(2));

    object? arg0 = llm.Invocations[1].Arguments[0];
    Assert.NotNull(arg0);
    var secondRequest = (LlmRequestDto)arg0!;

    LlmMessageDto? toolMsg = secondRequest.Messages.LastOrDefault(m => m.ToolName == "schedule_appointment");
    Assert.NotNull(toolMsg);
    Assert.NotNull(toolMsg!.ToolResponse);

    string json = JsonSerializer.Serialize(toolMsg.ToolResponse);
    JsonDocument doc = JsonDocument.Parse(json);
    Assert.False(doc.RootElement.GetProperty("success").GetBoolean());
    Assert.True(doc.RootElement.GetProperty("validation_errors").ValueKind == JsonValueKind.Array);
    return doc;
}

    private static void AssertHasError(JsonDocument doc, string field, string code)
    {
        JsonElement errs = doc.RootElement.GetProperty("validation_errors");
        Assert.Contains(errs.EnumerateArray(), e =>
            e.GetProperty("field").GetString() == field &&
            e.GetProperty("code").GetString() == code);
    }

    [Fact]
    public async Task MissingName_ReturnsRequiredName()
    {
        var llm = SetupScheduleAppointmentThenReplyMessage(
            "{\"name\":\"\",\"startTime\":\"2099-10-16T10:00:00-06:00\",\"followUpPhone\":\"525555000000\",\"consultationType\":\"SUBS\",\"dateOfBirth\":\"1990-01-01\"}");

        var chatHistory = SetupEmptyHistory();
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, calendar: calendar);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "agendar" },
            CancellationToken.None);

        using JsonDocument doc = ParseErrorsFromSecondRequest(llm);
        AssertHasError(doc, "name", "REQUIRED");

        calendar.Verify(x => x.ValidateNoConflictAsync(It.IsAny<CreateCalendarEventRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.Never);
    }

    [Fact]
    public async Task MissingFollowUpPhone_ReturnsRequiredFollowUpPhone()
    {
        var llm = SetupScheduleAppointmentThenReplyMessage(
            "{\"name\":\"Juan Perez\",\"startTime\":\"2099-10-16T10:00:00-06:00\",\"followUpPhone\":\"\",\"consultationType\":\"SUBS\",\"dateOfBirth\":\"1990-01-01\"}");

        var chatHistory = SetupEmptyHistory();
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, calendar: calendar);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "agendar" },
            CancellationToken.None);

        using JsonDocument doc = ParseErrorsFromSecondRequest(llm);
        AssertHasError(doc, "followUpPhone", "REQUIRED");

        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.Never);
    }

    [Fact]
    public async Task MissingConsultationType_ReturnsRequiredConsultationType()
    {
        var llm = SetupScheduleAppointmentThenReplyMessage(
            "{\"name\":\"Juan Perez\",\"startTime\":\"2099-10-16T10:00:00-06:00\",\"followUpPhone\":\"525555000000\",\"consultationType\":\"\",\"dateOfBirth\":\"1990-01-01\"}");

        var chatHistory = SetupEmptyHistory();
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, calendar: calendar);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "agendar" },
            CancellationToken.None);

        using JsonDocument doc = ParseErrorsFromSecondRequest(llm);
        AssertHasError(doc, "consultationType", "REQUIRED");

        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.Never);
    }

    [Fact]
    public async Task FirstVisitMissingReason_ReturnsRequiredConsultationReason()
    {
        var llm = SetupScheduleAppointmentThenReplyMessage(
            "{\"name\":\"Juan Perez\",\"startTime\":\"2099-10-16T10:00:00-06:00\",\"followUpPhone\":\"525555000000\",\"consultationType\":\"Primera Visita\",\"consultationReason\":\"\",\"dateOfBirth\":\"1990-01-01\"}");

        var chatHistory = SetupEmptyHistory();
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, calendar: calendar);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "agendar" },
            CancellationToken.None);

        using JsonDocument doc = ParseErrorsFromSecondRequest(llm);
        AssertHasError(doc, "consultationReason", "REQUIRED");

        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.Never);
    }

    [Fact]
    public async Task MissingDateOfBirth_ReturnsRequiredDateOfBirth()
    {
        var llm = SetupScheduleAppointmentThenReplyMessage(
            "{\"name\":\"Juan Perez\",\"startTime\":\"2099-10-16T10:00:00-06:00\",\"followUpPhone\":\"525555000000\",\"consultationType\":\"SUBS\",\"dateOfBirth\":\"\"}");

        var chatHistory = SetupEmptyHistory();
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, calendar: calendar);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "agendar" },
            CancellationToken.None);

        using JsonDocument doc = ParseErrorsFromSecondRequest(llm);
        AssertHasError(doc, "dateOfBirth", "REQUIRED");

        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.Never);
    }

    [Fact]
    public async Task FutureDateOfBirth_ReturnsDobNotInPastOrToday()
    {
        var llm = SetupScheduleAppointmentThenReplyMessage(
            "{\"name\":\"Juan Perez\",\"startTime\":\"2099-10-16T10:00:00-06:00\",\"followUpPhone\":\"525555000000\",\"consultationType\":\"SUBS\",\"dateOfBirth\":\"2999-01-01\"}");

        var chatHistory = SetupEmptyHistory();
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, calendar: calendar);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "agendar" },
            CancellationToken.None);

        using JsonDocument doc = ParseErrorsFromSecondRequest(llm);
        AssertHasError(doc, "dateOfBirth", "DOB_NOT_IN_PAST_OR_TODAY");

        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.Never);
    }

    [Fact]
    public async Task InvalidStartTime_ReturnsStartTimeInvalid()
    {
        var llm = SetupScheduleAppointmentThenReplyMessage(
            "{\"name\":\"Juan Perez\",\"startTime\":\"not-a-date\",\"followUpPhone\":\"525555000000\",\"consultationType\":\"SUBS\",\"dateOfBirth\":\"1990-01-01\"}");

        var chatHistory = SetupEmptyHistory();
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, calendar: calendar);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "agendar" },
            CancellationToken.None);

        using JsonDocument doc = ParseErrorsFromSecondRequest(llm);
        AssertHasError(doc, "startTime", "STARTTIME_INVALID");

        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.Never);
    }

    [Fact]
    public async Task PastStartTime_ReturnsAppointmentInPast()
    {
        // Cualquier fecha en el pasado siempre debe fallar.
        var llm = SetupScheduleAppointmentThenReplyMessage(
            "{\"name\":\"Juan Perez\",\"startTime\":\"2000-01-01T10:00:00-06:00\",\"followUpPhone\":\"525555000000\",\"consultationType\":\"SUBS\",\"dateOfBirth\":\"1990-01-01\"}");

        var chatHistory = SetupEmptyHistory();
        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, calendar: calendar);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "agendar" },
            CancellationToken.None);

        using JsonDocument doc = ParseErrorsFromSecondRequest(llm);
        AssertHasError(doc, "startTime", "APPOINTMENT_IN_PAST");

        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.Never);
    }

    [Fact]
    public async Task ConflictOnValidateNoConflict_ReturnsScheduleConflict()
    {
        var llm = SetupScheduleAppointmentThenReplyMessage(
            "{\"name\":\"Juan Perez\",\"startTime\":\"2099-10-16T10:00:00-06:00\",\"followUpPhone\":\"525555000000\",\"consultationType\":\"SUBS\",\"dateOfBirth\":\"1990-01-01\"}");

        var chatHistory = SetupEmptyHistory();

        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        calendar.Setup(x => x.ValidateNoConflictAsync(It.IsAny<CreateCalendarEventRequestDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CalendarService.ScheduleConflictException("conflict"));

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, calendar: calendar);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "agendar" },
            CancellationToken.None);

        using JsonDocument doc = ParseErrorsFromSecondRequest(llm);
        AssertHasError(doc, "startTime", "SCHEDULE_CONFLICT");

        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.Never);
    }

    [Fact]
    public async Task CreateEventFails_ReturnsCalendarCreateFailed()
    {
        var llm = SetupScheduleAppointmentThenReplyMessage(
            "{\"name\":\"Juan Perez\",\"startTime\":\"2099-10-16T10:00:00-06:00\",\"followUpPhone\":\"525555000000\",\"consultationType\":\"SUBS\",\"dateOfBirth\":\"1990-01-01\"}");

        var chatHistory = SetupEmptyHistory();

        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        calendar.Setup(x => x.ValidateNoConflictAsync(It.IsAny<CreateCalendarEventRequestDto>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        calendar.Setup(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, calendar: calendar);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "agendar" },
            CancellationToken.None);

        using JsonDocument doc = ParseErrorsFromSecondRequest(llm);
        AssertHasError(doc, "calendar", "CALENDAR_CREATE_FAILED");
    }

    [Fact]
    public async Task ValidAppointment_CreatesEventAndReturnsCalendarEventResponse()
    {
        var llm = SetupScheduleAppointmentThenReplyMessage(
            "{\"name\":\"Juan Perez\",\"startTime\":\"2099-10-16T10:00:00-06:00\",\"followUpPhone\":\"525555000000\",\"consultationType\":\"SUBS\",\"dateOfBirth\":\"1990-01-01\"}");

        var chatHistory = SetupEmptyHistory();

        var expected = new CreateCalendarEventResponseDto
        {
            EventId = "event-1",
            HtmlLink = "https://example.com/event/1",
            StartTime = "2099-10-16T10:00:00-06:00",
            EndTime = "2099-10-16T10:30:00-06:00",
            TimeZone = "America/Mexico_City"
        };

        var calendar = new Mock<ICalendarService>(MockBehavior.Strict);
        calendar.Setup(x => x.ValidateNoConflictAsync(It.IsAny<CreateCalendarEventRequestDto>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        calendar.Setup(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()))
            .ReturnsAsync(expected);

        var sut = CreateSut(llm: llm, chatHistory: chatHistory, calendar: calendar);

        AiToolActionResultDto result = await sut.InterpretAsync(
            new AiInterpretRequestDto { PhoneNumber = "525555000000", Text = "agendar" },
            CancellationToken.None);

        Assert.Equal("schedule_appointment", result.ToolName);
        Assert.NotNull(result.CalendarEventResponse);
        Assert.Same(expected, result.CalendarEventResponse);

        // En flujo exitoso, el orquestador puede dejar ArgumentsJson vacío o con payload de éxito.
        // Solo verificamos que NO sea un payload de errores.
        if (!string.IsNullOrWhiteSpace(result.ArgumentsJson))
        {
            using JsonDocument doc = JsonDocument.Parse(result.ArgumentsJson);
            if (doc.RootElement.TryGetProperty("success", out JsonElement success))
            {
                Assert.True(success.GetBoolean());
            }

            Assert.False(doc.RootElement.TryGetProperty("validation_errors", out _));
        }

        calendar.Verify(x => x.ValidateNoConflictAsync(It.IsAny<CreateCalendarEventRequestDto>(), It.IsAny<CancellationToken>()), Times.Once);
        calendar.Verify(x => x.CreateEventAsync(It.IsAny<CreateCalendarEventRequestDto>()), Times.Once);
    }
}
