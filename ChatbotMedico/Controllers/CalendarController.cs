using ChatbotMedico.DTOs.Calendar;
using ChatbotMedico.Services.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace ChatbotMedico.Controllers;

[ApiController]
[Route("calendar")]
public sealed class CalendarController : ControllerBase
{
    private readonly ICalendarService _calendarService;
    private readonly ILogger<CalendarController> _logger;

    public CalendarController(ICalendarService calendarService, ILogger<CalendarController> logger)
    {
        _calendarService = calendarService;
        _logger = logger;
    }

    /// <summary>
    /// Crea (agenda) una nueva cita en Google Calendar.
    /// </summary>
    [HttpPost("appointments")]
    [ProducesResponseType(typeof(CreateCalendarEventResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> CreateAppointment([FromBody] CreateCalendarEventRequestDto request, CancellationToken ct)
    {
        if (request is null)
            return BadRequest();

        try
        {
            CreateCalendarEventResponseDto created = await _calendarService.CreateEventAsync(request);
            return Ok(created);
        }
        catch (Exception ex)
        {
            // CalendarService ya hace validación y lanza excepciones; aquí solo mapeamos a HTTP.
            _logger.LogError(ex, "Error creando cita desde API.");
            return StatusCode(500);
        }
    }

    [HttpGet("appointments/upcoming")]
    [ProducesResponseType(typeof(IReadOnlyList<UpcomingAppointmentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetUpcomingAppointments([FromQuery] string phone, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(phone))
            return BadRequest();

        try
        {
            IReadOnlyList<UpcomingAppointmentDto> result = await _calendarService.GetUpcomingAppointmentsByPhoneAsync(phone, ct);
            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error consultando próximas citas desde API.");
            return StatusCode(500);
        }
    }

    [HttpPatch("appointments/{eventId}/reschedule")]
    [ProducesResponseType(typeof(RescheduleCalendarEventResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> RescheduleAppointment(
        [FromRoute] string eventId,
        [FromBody] RescheduleCalendarEventRequestDto request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(eventId) || request is null)
        {
            return BadRequest();
        }

        request.EventId = eventId;

        try
        {
            RescheduleCalendarEventResponseDto updated = await _calendarService.RescheduleEventAsync(request, ct);
            return Ok(updated);
        }
        catch (ArgumentException)
        {
            return BadRequest();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reprogramando cita desde API.");
            return StatusCode(500);
        }
    }

    [HttpDelete("appointments/{eventId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> CancelAppointment([FromRoute] string eventId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(eventId))
            return BadRequest();

        try
        {
            await _calendarService.CancelEventAsync(eventId, ct);
            return NoContent();
        }
        catch (ArgumentException)
        {
            return BadRequest();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error cancelando cita desde API.");
            return StatusCode(500);
        }
    }
}
