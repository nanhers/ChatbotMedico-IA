using ChatbotMedico.Client.CalendarClient.Interfaces;
using ChatbotMedico.Controllers;
using ChatbotMedico.DTOs.Medicos;
using ChatbotMedico.Repository.Interfaces;
using ChatbotMedico.Services;
using ChatbotMedico.Services.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;

namespace ChatbotMedico.Tests;

public sealed class UpcomingAppointmentsTests
{
    private const string DefaultCalendarId = "primary";
    private const string DefaultTimeZone = "America/Mexico_City";

    private static CalendarService CreateCalendarService(
        Mock<ICalendarClient> calendarClient,
        Mock<IMedicosRepository> medicosRepository)
    {
        var logger = Mock.Of<ILogger<CalendarService>>();

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Calendar:CalendarId"] = DefaultCalendarId
            })
            .Build();

        return new CalendarService(calendarClient.Object, logger, config, medicosRepository.Object);
    }

    [Fact]
    public async Task Controller_WhenPhoneIsEmpty_ReturnsBadRequest()
    {
        var calendarService = Mock.Of<ICalendarService>();
        var logger = Mock.Of<ILogger<CalendarController>>();
        var sut = new CalendarController(calendarService, logger)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        IActionResult result = await sut.GetUpcomingAppointments(" ", CancellationToken.None);

        Assert.IsType<BadRequestResult>(result);
    }

    [Fact]
    public async Task Service_WhenVentanaAgendamientoDiasIsInvalid_ThrowsInvalidOperationException()
    {
        var calendarClient = new Mock<ICalendarClient>(MockBehavior.Strict);
        var medicosRepository = new Mock<IMedicosRepository>(MockBehavior.Strict);

        medicosRepository
            .Setup(r => r.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MedicoDto { VentanaAgendamientoDias = 0 });

        var sut = CreateCalendarService(calendarClient, medicosRepository);

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.GetUpcomingAppointmentsByPhoneAsync("5512345678", CancellationToken.None));
    }

    [Fact]
    public async Task Service_FiltersByPhone_NormalizesSpacesAndHyphens_AndParsesName()
    {
        var calendarClient = new Mock<ICalendarClient>(MockBehavior.Strict);
        var medicosRepository = new Mock<IMedicosRepository>(MockBehavior.Strict);

        medicosRepository
            .Setup(r => r.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MedicoDto { VentanaAgendamientoDias = 30 });

        calendarClient
            .Setup(c => c.GetCalendarTimeZoneAsync(DefaultCalendarId))
            .ReturnsAsync(DefaultTimeZone);

        DateTimeOffset startA = DateTimeOffset.UtcNow.AddDays(1);
        DateTimeOffset endA = startA.AddMinutes(30);

        DateTimeOffset startB = DateTimeOffset.UtcNow.AddDays(2);
        DateTimeOffset endB = startB.AddMinutes(30);

        calendarClient
            .Setup(c => c.ListEventsAsync(
                DefaultCalendarId,
                It.IsAny<DateTimeOffset>(),
                It.IsAny<DateTimeOffset>(),
                DefaultTimeZone))
            .ReturnsAsync(new List<CalendarEventInfo>
            {
                new(
                    EventId: "A",
                    CalendarId: DefaultCalendarId,
                    Summary: "Cita: Juan Perez | Teléfono Seguimiento: 5551112222 | Tipo de Consulta: SUBS",
                    HtmlLink: null,
                    Interval: new CalendarEventInterval(startA, endA),
                    Description: "Teléfono con el que agendó: 55-1234-5678"),
                new(
                    EventId: "B",
                    CalendarId: DefaultCalendarId,
                    Summary: "Cita: Juan Perez | Teléfono Seguimiento: 5551112222 | Tipo de Consulta: SUBS",
                    HtmlLink: null,
                    Interval: new CalendarEventInterval(startB, endB),
                    Description: "Teléfono de seguimiento: 5512345678"),
                new(
                    EventId: "C",
                    CalendarId: DefaultCalendarId,
                    Summary: "Otro evento",
                    HtmlLink: null,
                    Interval: new CalendarEventInterval(startB, endB),
                    Description: "sin match")
            });

        var sut = CreateCalendarService(calendarClient, medicosRepository);

        var result = await sut.GetUpcomingAppointmentsByPhoneAsync("55 1234 5678", CancellationToken.None);

        Assert.Equal(2, result.Count);
        Assert.All(result, a => Assert.Equal("Juan Perez", a.Name));
    }
}
