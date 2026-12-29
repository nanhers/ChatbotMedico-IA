using ChatbotMedico.Client.CalendarClient.Interfaces;
using ChatbotMedico.DTOs.Calendar;
using ChatbotMedico.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;

namespace ChatbotMedico.Tests;

public sealed class CalendarServiceTests
{
    private const string DefaultCalendarId = "primary";
    private const string DefaultTimeZone = "America/Mexico_City";

    [Fact]
    public async Task RescheduleEventAsync_HappyPath_CallsPatchOnce_WithSendNotificationsFalse_AndReturnsEventId()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var sut = CreateSut(clientMock);

        string eventId = "evt123";
        var start = DateTimeOffset.Now.AddMinutes(5);
        var end = start.AddMinutes(45);

        using var cts = new CancellationTokenSource();

        SetupCalendarTimeZone(clientMock);

        clientMock
            .Setup(c => c.ListEventsAsync(DefaultCalendarId, start, end, DefaultTimeZone))
            .ReturnsAsync(Array.Empty<CalendarEventInfo>());

        clientMock
            .Setup(c => c.PatchEventAsync(DefaultCalendarId, eventId, start, end, DefaultTimeZone, false, cts.Token))
            .ReturnsAsync(new CalendarEventInfo(
                EventId: eventId,
                CalendarId: DefaultCalendarId,
                Summary: "Cita",
                HtmlLink: "https://example.invalid",
                Interval: new CalendarEventInterval(start, end),
                Description: null));

        var req = new RescheduleCalendarEventRequestDto
        {
            EventId = eventId,
            StartTime = start.ToString("O"),
            EndTime = end.ToString("O")
        };

        var result = await sut.RescheduleEventAsync(req, cts.Token);

        Assert.Equal(eventId, result.EventId);
        clientMock.Verify(c => c.PatchEventAsync(DefaultCalendarId, eventId, start, end, DefaultTimeZone, false, cts.Token), Times.Once);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task RescheduleEventAsync_WhenEventIdIsInvalid_ThrowsArgumentException_AndDoesNotCallClient(string? eventId)
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var sut = CreateSut(clientMock);

        var req = new RescheduleCalendarEventRequestDto
        {
            EventId = eventId,
            StartTime = DateTimeOffset.Now.AddMinutes(5).ToString("O"),
            EndTime = DateTimeOffset.Now.AddMinutes(50).ToString("O")
        };

        await Assert.ThrowsAsync<ArgumentException>(() => sut.RescheduleEventAsync(req, CancellationToken.None));

        clientMock.Verify(c => c.GetCalendarTimeZoneAsync(It.IsAny<string>()), Times.Never);
        clientMock.Verify(c => c.ListEventsAsync(It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>()), Times.Never);
        clientMock.Verify(c => c.PatchEventAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no-fecha")]
    public async Task RescheduleEventAsync_WhenStartTimeInvalid_ThrowsArgumentException_AndDoesNotCallClient(string? startTime)
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var sut = CreateSut(clientMock);

        var req = new RescheduleCalendarEventRequestDto
        {
            EventId = "evt123",
            StartTime = startTime,
            EndTime = DateTimeOffset.Now.AddMinutes(50).ToString("O")
        };

        await Assert.ThrowsAsync<ArgumentException>(() => sut.RescheduleEventAsync(req, CancellationToken.None));

        clientMock.Verify(c => c.GetCalendarTimeZoneAsync(It.IsAny<string>()), Times.Never);
        clientMock.Verify(c => c.ListEventsAsync(It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>()), Times.Never);
        clientMock.Verify(c => c.PatchEventAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no-fecha")]
    public async Task RescheduleEventAsync_WhenEndTimeInvalid_ThrowsArgumentException_AndDoesNotCallClient(string? endTime)
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var sut = CreateSut(clientMock);

        var req = new RescheduleCalendarEventRequestDto
        {
            EventId = "evt123",
            StartTime = DateTimeOffset.Now.AddMinutes(5).ToString("O"),
            EndTime = endTime
        };

        await Assert.ThrowsAsync<ArgumentException>(() => sut.RescheduleEventAsync(req, CancellationToken.None));

        clientMock.Verify(c => c.GetCalendarTimeZoneAsync(It.IsAny<string>()), Times.Never);
        clientMock.Verify(c => c.ListEventsAsync(It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>()), Times.Never);
        clientMock.Verify(c => c.PatchEventAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RescheduleEventAsync_WhenStartIsAfterOrEqualEnd_ThrowsArgumentException()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var sut = CreateSut(clientMock);

        var start = DateTimeOffset.Now.AddMinutes(5);
        var req = new RescheduleCalendarEventRequestDto
        {
            EventId = "evt123",
            StartTime = start.ToString("O"),
            EndTime = start.ToString("O")
        };

        await Assert.ThrowsAsync<ArgumentException>(() => sut.RescheduleEventAsync(req, CancellationToken.None));

        clientMock.Verify(c => c.GetCalendarTimeZoneAsync(It.IsAny<string>()), Times.Never);
        clientMock.Verify(c => c.ListEventsAsync(It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>()), Times.Never);
        clientMock.Verify(c => c.PatchEventAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RescheduleEventAsync_WhenStartIsInPast_ThrowsArgumentOutOfRangeException_AndDoesNotCallListOrPatch()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);

        var start = DateTimeOffset.UtcNow.AddDays(-10);
        var end = start.AddMinutes(45);

        SetupCalendarTimeZone(clientMock);

        var sut = CreateSut(clientMock);

        var req = new RescheduleCalendarEventRequestDto
        {
            EventId = "evt123",
            StartTime = start.ToString("O"),
            EndTime = end.ToString("O")
        };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => sut.RescheduleEventAsync(req, CancellationToken.None));

        clientMock.Verify(c => c.ListEventsAsync(It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>()), Times.Never);
        clientMock.Verify(c => c.PatchEventAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RescheduleEventAsync_WhenEndIsInPast_ThrowsArgumentOutOfRangeException_AndDoesNotCallListOrPatch()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);

        var end = DateTimeOffset.UtcNow.AddDays(-10);
        var start = end.AddMinutes(-45);

        SetupCalendarTimeZone(clientMock);

        var sut = CreateSut(clientMock);

        var req = new RescheduleCalendarEventRequestDto
        {
            EventId = "evt123",
            StartTime = start.ToString("O"),
            EndTime = end.ToString("O")
        };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => sut.RescheduleEventAsync(req, CancellationToken.None));

        clientMock.Verify(c => c.ListEventsAsync(It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>()), Times.Never);
        clientMock.Verify(c => c.PatchEventAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RescheduleEventAsync_WhenOverlapDetected_ThrowsScheduleConflictException_AndDoesNotPatch()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);

        string eventId = "evt123";
        var start = DateTimeOffset.Now.AddMinutes(5);
        var end = start.AddMinutes(45);

        SetupCalendarTimeZone(clientMock);

        clientMock
            .Setup(c => c.ListEventsAsync(DefaultCalendarId, start, end, DefaultTimeZone))
            .ReturnsAsync(new List<CalendarEventInfo>
            {
                new(
                    EventId: "other",
                    CalendarId: DefaultCalendarId,
                    Summary: "Otro",
                    HtmlLink: null,
                    Interval: new CalendarEventInterval(
                        Start: start.AddMinutes(30),
                        End: start.AddMinutes(60)),
                    Description: null)
            });

        var sut = CreateSut(clientMock);

        var req = new RescheduleCalendarEventRequestDto
        {
            EventId = eventId,
            StartTime = start.ToString("O"),
            EndTime = end.ToString("O")
        };

        await Assert.ThrowsAsync<CalendarService.ScheduleConflictException>(() => sut.RescheduleEventAsync(req, CancellationToken.None));

        clientMock.Verify(c => c.PatchEventAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RescheduleEventAsync_WhenOnlyOverlapIsSameEventId_AllowsPatch()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);

        string eventId = "evt123";
        var start = DateTimeOffset.Now.AddMinutes(5);
        var end = start.AddMinutes(45);

        SetupCalendarTimeZone(clientMock);

        clientMock
            .Setup(c => c.ListEventsAsync(DefaultCalendarId, start, end, DefaultTimeZone))
            .ReturnsAsync(new List<CalendarEventInfo>
            {
                new(
                    EventId: eventId,
                    CalendarId: DefaultCalendarId,
                    Summary: "Mismo",
                    HtmlLink: null,
                    Interval: new CalendarEventInterval(
                        Start: start.AddMinutes(30),
                        End: start.AddMinutes(60)),
                    Description: null)
            });

        clientMock
            .Setup(c => c.PatchEventAsync(DefaultCalendarId, eventId, start, end, DefaultTimeZone, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CalendarEventInfo(
                EventId: eventId,
                CalendarId: DefaultCalendarId,
                Summary: "Cita",
                HtmlLink: "https://example.invalid",
                Interval: new CalendarEventInterval(start, end),
                Description: null));

        var sut = CreateSut(clientMock);

        var req = new RescheduleCalendarEventRequestDto
        {
            EventId = eventId,
            StartTime = start.ToString("O"),
            EndTime = end.ToString("O")
        };

        var result = await sut.RescheduleEventAsync(req, CancellationToken.None);

        Assert.Equal(eventId, result.EventId);
        clientMock.Verify(c => c.PatchEventAsync(DefaultCalendarId, eventId, start, end, DefaultTimeZone, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RescheduleEventAsync_WhenPatchNotFound_RethrowsInvalidOperationException_AndCallsPatchOnce()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var sut = CreateSut(clientMock);

        string eventId = "evt_missing";
        var start = DateTimeOffset.Now.AddMinutes(5);
        var end = start.AddMinutes(45);

        SetupCalendarTimeZone(clientMock);

        clientMock
            .Setup(c => c.ListEventsAsync(DefaultCalendarId, start, end, DefaultTimeZone))
            .ReturnsAsync(Array.Empty<CalendarEventInfo>());

        clientMock
            .Setup(c => c.PatchEventAsync(DefaultCalendarId, eventId, start, end, DefaultTimeZone, false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("missing"));

        var req = new RescheduleCalendarEventRequestDto
        {
            EventId = eventId,
            StartTime = start.ToString("O"),
            EndTime = end.ToString("O")
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.RescheduleEventAsync(req, CancellationToken.None));

        clientMock.Verify(c => c.PatchEventAsync(DefaultCalendarId, eventId, start, end, DefaultTimeZone, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CancelEventAsync_HappyPath_CallsClientOnce_WithSendNotificationsFalse()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var sut = CreateSut(clientMock);

        string eventId = "evt123";
        using var cts = new CancellationTokenSource();

        clientMock
            .Setup(c => c.DeleteEventAsync(DefaultCalendarId, eventId, false, cts.Token))
            .Returns(Task.CompletedTask);

        await sut.CancelEventAsync(eventId, cts.Token);

        clientMock.Verify(c => c.DeleteEventAsync(DefaultCalendarId, eventId, false, cts.Token), Times.Once);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task CancelEventAsync_WhenEventIdIsInvalid_ThrowsArgumentException_AndDoesNotCallClient(string? eventId)
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var sut = CreateSut(clientMock);

        await Assert.ThrowsAsync<ArgumentException>(() => sut.CancelEventAsync(eventId!, CancellationToken.None));

        clientMock.Verify(c => c.DeleteEventAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CancelEventAsync_WhenNotFound_Rethrows_AndCallsClientOnce()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var sut = CreateSut(clientMock);

        string eventId = "evt_missing";

        clientMock
            .Setup(c => c.DeleteEventAsync(DefaultCalendarId, eventId, false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("missing"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.CancelEventAsync(eventId, CancellationToken.None));

        clientMock.Verify(c => c.DeleteEventAsync(DefaultCalendarId, eventId, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CancelEventAsync_WhenUnexpectedError_Rethrows_AndCallsClientOnce()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var sut = CreateSut(clientMock);

        string eventId = "evt_boom";

        clientMock
            .Setup(c => c.DeleteEventAsync(DefaultCalendarId, eventId, false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.CancelEventAsync(eventId, CancellationToken.None));

        clientMock.Verify(c => c.DeleteEventAsync(DefaultCalendarId, eventId, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    private static CalendarService CreateSut(Mock<ICalendarClient> clientMock, string calendarId = DefaultCalendarId)
    {
        var logger = Mock.Of<ILogger<CalendarService>>();

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Calendar:CalendarId"] = calendarId
            })
            .Build();

        var medicosRepo = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Strict);
        return new CalendarService(clientMock.Object, logger, config, medicosRepo.Object);
    }

    private static void SetupCalendarTimeZone(Mock<ICalendarClient> clientMock, string calendarId = DefaultCalendarId, string timeZone = DefaultTimeZone)
    {
        clientMock
            .Setup(c => c.GetCalendarTimeZoneAsync(calendarId))
            .ReturnsAsync(timeZone);
    }

    [Fact]
    public async Task CreateEventAsync_WhenTimeZoneIsEmpty_DoesNotFailValidation_ButResolvesFromCalendarId()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);

        var start = DateTimeOffset.Now.AddMinutes(5);
        var end = start.AddMinutes(45);

        SetupCalendarTimeZone(clientMock);

        clientMock
            .Setup(c => c.ListEventsAsync(DefaultCalendarId, start, end, DefaultTimeZone))
            .ReturnsAsync(Array.Empty<CalendarEventInfo>());

        clientMock
            .Setup(c => c.CreateEventAsync(DefaultCalendarId, "Cita: Juan Perez | Teléfono Seguimiento: 5551112222 | Tipo de Consulta: SUBS", It.IsAny<string?>(), start, end, DefaultTimeZone))
            .ReturnsAsync(new CalendarEventInfo(
                EventId: "evt123",
                CalendarId: DefaultCalendarId,
                Summary: "Cita",
                HtmlLink: "https://example.invalid",
                Interval: new CalendarEventInterval(start, end),
                Description: null));

        var sut = CreateSut(clientMock);

        var req = new CreateCalendarEventRequestDto
        {
            Name = "Juan Perez",
            Phone = "5550000000",
            FollowUpPhone = "5551112222",
            ConsultationType = "SUBS",
            DateOfBirth = "1990-01-01",
            StartTime = start.ToString("O"),
            EndTime = end.ToString("O"),
            TimeZone = " "
        };

        var result = await sut.CreateEventAsync(req);

        Assert.Equal(DefaultTimeZone, result.TimeZone);
        clientMock.VerifyAll();
    }

    [Fact]
    public async Task CreateEventAsync_WhenStartIsAfterOrEqualEnd_ThrowsArgumentException()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var sut = CreateSut(clientMock);

        var req = new CreateCalendarEventRequestDto
        {
            Name = "Juan Perez",
            Phone = "5550000000",
            FollowUpPhone = "5551112222",
            ConsultationType = "SUBS",
            DateOfBirth = "1990-01-01",
            StartTime = "2026-10-09T10:00:00-06:00",
            EndTime = "2026-10-09T10:00:00-06:00",
            TimeZone = null
        };

        await Assert.ThrowsAsync<ArgumentException>(() => sut.CreateEventAsync(req));
    }

    [Fact]
    public async Task CreateEventAsync_WhenFollowUpPhoneIsMissing_ThrowsArgumentException_AndDoesNotCallClient()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var sut = CreateSut(clientMock);

        var start = DateTimeOffset.Now.AddMinutes(5);
        var end = start.AddMinutes(45);

        var req = new CreateCalendarEventRequestDto
        {
            Name = "Juan Perez",
            Phone = "5550000000",
            FollowUpPhone = " ",
            ConsultationType = "SUBS",
            StartTime = start.ToString("O"),
            EndTime = end.ToString("O"),
            TimeZone = null
        };

        await Assert.ThrowsAsync<ArgumentException>(() => sut.CreateEventAsync(req));

        clientMock.Verify(c => c.ListEventsAsync(It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>()), Times.Never);
        clientMock.Verify(c => c.CreateEventAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task CreateEventAsync_WhenStartIsInPast_ThrowsArgumentOutOfRangeException_AndDoesNotCallClient()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);

        // Fecha muy en el pasado para evitar flakiness.
        var start = DateTimeOffset.UtcNow.AddDays(-10);
        var end = start.AddMinutes(45);

        SetupCalendarTimeZone(clientMock);

        var sut = CreateSut(clientMock);

        var req = new CreateCalendarEventRequestDto
        {
            Name = "Juan Perez",
            Phone = "5550000000",
            FollowUpPhone = "5551112222",
            ConsultationType = "SUBS",
            DateOfBirth = "1990-01-01",
            StartTime = start.ToString("O"),
            EndTime = end.ToString("O"),
            TimeZone = null
        };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => sut.CreateEventAsync(req));

        clientMock.Verify(c => c.ListEventsAsync(It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>()), Times.Never);
        clientMock.Verify(c => c.CreateEventAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task CreateEventAsync_WhenStartIsWithinGrace_AllowsFlow()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);

        // Dentro de tolerancia (60s). Usamos 30s para evitar borde.
        var start = DateTimeOffset.UtcNow.AddSeconds(-30);
        var end = start.AddMinutes(45);

        SetupCalendarTimeZone(clientMock);

        clientMock
            .Setup(c => c.ListEventsAsync(DefaultCalendarId, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), DefaultTimeZone))
            .ReturnsAsync(Array.Empty<CalendarEventInfo>());

        clientMock
            .Setup(c => c.CreateEventAsync(DefaultCalendarId, "Cita: Juan Perez | Teléfono Seguimiento: 5551112222 | Tipo de Consulta: SUBS", It.IsAny<string?>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), DefaultTimeZone))
            .ReturnsAsync(new CalendarEventInfo(
                EventId: "evt123",
                CalendarId: DefaultCalendarId,
                Summary: "Cita",
                HtmlLink: "https://example.invalid",
                Interval: new CalendarEventInterval(start, end),
                Description: null));

        var sut = CreateSut(clientMock);

        var createReq = new CreateCalendarEventRequestDto
        {
            Name = "Juan Perez",
            Phone = "5550000000",
            FollowUpPhone = "5551112222",
            ConsultationType = "SUBS",
            DateOfBirth = "1990-01-01",
            StartTime = start.ToString("O"),
            EndTime = end.ToString("O"),
            TimeZone = null
        };

        var result = await sut.CreateEventAsync(createReq);

        Assert.Equal("evt123", result.EventId);
        clientMock.VerifyAll();
    }

    [Fact]
    public async Task CreateEventAsync_WhenOverlapDetected_ThrowsScheduleConflictException_AndDoesNotCreate()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);

        var start = DateTimeOffset.Now.AddMinutes(5);
        var end = start.AddMinutes(45);

        SetupCalendarTimeZone(clientMock);

        clientMock
            .Setup(c => c.ListEventsAsync(DefaultCalendarId, start, end, DefaultTimeZone))
            .ReturnsAsync(new List<CalendarEventInfo>
            {
                new(
                    EventId: "e1",
                    CalendarId: DefaultCalendarId,
                    Summary: "Otro",
                    HtmlLink: null,
                    Interval: new CalendarEventInterval(
                        Start: start.AddMinutes(30),
                        End: start.AddMinutes(60)),
                    Description: null)
            });

        // No debe llamarse CreateEventAsync cuando hay conflicto
        var sut = CreateSut(clientMock);

        var req = new CreateCalendarEventRequestDto
        {
            Name = "Juan Perez",
            Phone = "5550000000",
            FollowUpPhone = "5551112222",
            ConsultationType = "SUBS",
            DateOfBirth = "1990-01-01",
            StartTime = start.ToString("O"),
            EndTime = end.ToString("O"),
            TimeZone = null
        };

        await Assert.ThrowsAsync<CalendarService.ScheduleConflictException>(() => sut.CreateEventAsync(req));

        clientMock.Verify(c => c.CreateEventAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task CreateEventAsync_WhenNoOverlap_CreatesEventOnce_AndReturnsEventId()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);

        var start = DateTimeOffset.Now.AddMinutes(5);
        var end = start.AddMinutes(45);

        SetupCalendarTimeZone(clientMock);

        clientMock
            .Setup(c => c.ListEventsAsync(DefaultCalendarId, start, end, DefaultTimeZone))
            .ReturnsAsync(Array.Empty<CalendarEventInfo>());

        clientMock
            .Setup(c => c.CreateEventAsync(DefaultCalendarId, "Cita: Juan Perez | Teléfono Seguimiento: 5551112222 | Tipo de Consulta: SUBS", It.IsAny<string?>(), start, end, DefaultTimeZone))
            .ReturnsAsync(new CalendarEventInfo(
                EventId: "evt123",
                CalendarId: DefaultCalendarId,
                Summary: "Cita",
                HtmlLink: "https://example.invalid",
                Interval: new CalendarEventInterval(start, end),
                Description: null));

        var sut = CreateSut(clientMock);

        var req = new CreateCalendarEventRequestDto
        {
            Name = "Juan Perez",
            Phone = "5550000000",
            FollowUpPhone = "5551112222",
            ConsultationType = "SUBS",
            ConsultationReason = null,
            DateOfBirth = "1990-01-01",
            StartTime = start.ToString("O"),
            EndTime = end.ToString("O"),
            TimeZone = null
        };

        var result = await sut.CreateEventAsync(req);

        Assert.Equal("evt123", result.EventId);
        clientMock.Verify(c => c.CreateEventAsync(DefaultCalendarId, "Cita: Juan Perez | Teléfono Seguimiento: 5551112222 | Tipo de Consulta: SUBS", It.IsAny<string?>(), start, end, DefaultTimeZone), Times.Once);
    }

    [Fact]
    public async Task CreateEventAsync_WhenFirstVisitWithoutConsultationReason_ThrowsArgumentException()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var sut = CreateSut(clientMock);

        var start = DateTimeOffset.Now.AddMinutes(5);
        var end = start.AddMinutes(45);

        var req = new CreateCalendarEventRequestDto
        {
            Name = "Juan Perez",
            Phone = "5550000000",
            FollowUpPhone = "5551112222",
            ConsultationType = "Primera Visita",
            ConsultationReason = " ",
            DateOfBirth = "1990-01-01",
            StartTime = start.ToString("O"),
            EndTime = end.ToString("O"),
            TimeZone = null
        };

        await Assert.ThrowsAsync<ArgumentException>(() => sut.CreateEventAsync(req));

        clientMock.Verify(c => c.ListEventsAsync(It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>()), Times.Never);
        clientMock.Verify(c => c.CreateEventAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task CreateEventAsync_WhenFirstVisitWithConsultationReason_IncludesReasonInDescription()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);

        var start = DateTimeOffset.Now.AddMinutes(5);
        var end = start.AddMinutes(45);

        SetupCalendarTimeZone(clientMock);

        clientMock
            .Setup(c => c.ListEventsAsync(DefaultCalendarId, start, end, DefaultTimeZone))
            .ReturnsAsync(Array.Empty<CalendarEventInfo>());

        clientMock
            .Setup(c => c.CreateEventAsync(
                DefaultCalendarId,
                "Cita: Juan Perez | Teléfono Seguimiento: 5551112222 | Tipo de Consulta: Primera Visita",
                It.Is<string?>(d => d != null && d.Contains("Motivo de la consulta: Dolor de cabeza")),
                start,
                end,
                DefaultTimeZone))
            .ReturnsAsync(new CalendarEventInfo(
                EventId: "evt_first_visit",
                CalendarId: DefaultCalendarId,
                Summary: "Cita",
                HtmlLink: "https://example.invalid",
                Interval: new CalendarEventInterval(start, end),
                Description: null));

        var sut = CreateSut(clientMock);

        var req = new CreateCalendarEventRequestDto
        {
            Name = "Juan Perez",
            Phone = "5550000000",
            FollowUpPhone = "5551112222",
            ConsultationType = "Primera Visita",
            ConsultationReason = "Dolor de cabeza",
            DateOfBirth = "1990-01-01",
            StartTime = start.ToString("O"),
            EndTime = end.ToString("O"),
            TimeZone = null
        };

        var result = await sut.CreateEventAsync(req);

        Assert.Equal("evt_first_visit", result.EventId);
        clientMock.VerifyAll();
    }

    [Fact]
    public void Constructor_WhenCalendarIdConfigIsMissing_ThrowsInvalidOperationException()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var logger = Mock.Of<ILogger<CalendarService>>();

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Calendar:CalendarId"] = " "
            })
            .Build();

        var medicosRepo = new Mock<ChatbotMedico.Repository.Interfaces.IMedicosRepository>(MockBehavior.Strict);
        Assert.Throws<InvalidOperationException>(() => new CalendarService(clientMock.Object, logger, config, medicosRepo.Object));
    }
}
