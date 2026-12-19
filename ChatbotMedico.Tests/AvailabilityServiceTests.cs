using ChatbotMedico.Client.CalendarClient.Interfaces;
using ChatbotMedico.DTOs.Medicos;
using ChatbotMedico.Repository.Interfaces;
using ChatbotMedico.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;

namespace ChatbotMedico.Tests;

public sealed class AvailabilityServiceTests
{
    private const string DefaultCalendarId = "primary";
    private const string DefaultTimeZone = "America/Mexico_City";

    private static AvailabilityService CreateSut(
        Mock<ICalendarClient> clientMock,
        Mock<IMedicosRepository> medicosRepoMock,
        Dictionary<string, string?> configValues)
    {
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(configValues)
            .Build();

        var logger = Mock.Of<ILogger<AvailabilityService>>();

        return new AvailabilityService(clientMock.Object, medicosRepoMock.Object, config, logger);
    }

    [Fact]
    public void Constructor_WhenMaxSuggestionCountMissing_Throws()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var medicosRepoMock = new Mock<IMedicosRepository>(MockBehavior.Strict);

        Assert.Throws<InvalidOperationException>(() => CreateSut(
            clientMock,
            medicosRepoMock,
            new Dictionary<string, string?>
            {
                ["Calendar:CalendarId"] = DefaultCalendarId
                // Availability:MaxSuggestionCount missing
            }));
    }

    [Fact]
    public async Task GetSuggestionsAsync_WhenMedicoIsNull_Throws()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var medicosRepoMock = new Mock<IMedicosRepository>(MockBehavior.Strict);

        medicosRepoMock
            .Setup(r => r.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((MedicoDto?)null);

        var sut = CreateSut(
            clientMock,
            medicosRepoMock,
            new Dictionary<string, string?>
            {
                ["Calendar:CalendarId"] = DefaultCalendarId,
                ["Availability:MaxSuggestionCount"] = "3"
            });

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.GetSuggestionsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task GetSuggestionsAsync_WhenDuracionOrVentanaIsNull_Throws()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var medicosRepoMock = new Mock<IMedicosRepository>(MockBehavior.Strict);

        medicosRepoMock
            .Setup(r => r.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MedicoDto
            {
                DuracionConsultaMinutos = null,
                VentanaAgendamientoDias = 90
            });

        var sut = CreateSut(
            clientMock,
            medicosRepoMock,
            new Dictionary<string, string?>
            {
                ["Calendar:CalendarId"] = DefaultCalendarId,
                ["Availability:MaxSuggestionCount"] = "3"
            });

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.GetSuggestionsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task GetSuggestionsAsync_ReturnsAtMostN_SuggestionsInChronologicalOrder()
    {
        var clientMock = new Mock<ICalendarClient>(MockBehavior.Strict);
        var medicosRepoMock = new Mock<IMedicosRepository>(MockBehavior.Strict);

        medicosRepoMock
            .Setup(r => r.GetSingleAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MedicoDto
            {
                DuracionConsultaMinutos = 30,
                VentanaAgendamientoDias = 90
            });

        clientMock
            .Setup(c => c.GetCalendarTimeZoneAsync(DefaultCalendarId))
            .ReturnsAsync(DefaultTimeZone);

        // FreeBusy: ocupamos para dejar 3 gaps elegibles, pero N=2.
        // Ventana real es dinámica; para no atarnos al DateTimeOffset.UtcNow, devolvemos busy vacío
        // y luego forzamos que el cálculo devuelva un solo gap (windowStart-windowEnd). Eso daría 1.
        // Mejor: simulamos 3 gaps dentro de la ventana usando busy intervals relativos a los argumentos.
        clientMock
            .Setup(c => c.QueryFreeBusyAsync(DefaultCalendarId, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), DefaultTimeZone))
            .ReturnsAsync((string calId, DateTimeOffset ws, DateTimeOffset we, string tz) =>
            {
                // Busy: ws+1h a ws+2h, ws+3h a ws+4h, ws+5h a ws+6h
                return new List<CalendarEventInterval>
                {
                    new(ws.AddHours(1), ws.AddHours(2)),
                    new(ws.AddHours(3), ws.AddHours(4)),
                    new(ws.AddHours(5), ws.AddHours(6))
                };
            });

        var sut = CreateSut(
            clientMock,
            medicosRepoMock,
            new Dictionary<string, string?>
            {
                ["Calendar:CalendarId"] = DefaultCalendarId,
                ["Availability:MaxSuggestionCount"] = "2"
            });

        var resp = await sut.GetSuggestionsAsync(CancellationToken.None);

        Assert.NotNull(resp);
        Assert.Equal(DefaultTimeZone, resp.TimeZone);
        Assert.True(resp.Suggestions.Count <= 2);

        // Validación mínima de formato/consistencia.
        foreach (var s in resp.Suggestions)
        {
            DateTimeOffset start = DateTimeOffset.Parse(s.StartDateTime);
            DateTimeOffset end = DateTimeOffset.Parse(s.EndDateTime);
            Assert.True(end > start);
        }

        // Deben venir ordenadas.
        if (resp.Suggestions.Count == 2)
        {
            DateTimeOffset s0 = DateTimeOffset.Parse(resp.Suggestions[0].StartDateTime);
            DateTimeOffset s1 = DateTimeOffset.Parse(resp.Suggestions[1].StartDateTime);
            Assert.True(s0 <= s1);
        }

        clientMock.VerifyAll();
        medicosRepoMock.VerifyAll();
    }
}
