using ChatbotMedico.DTOs.Availability;
using ChatbotMedico.Services.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace ChatbotMedico.Controllers;

[ApiController]
[Route("availability")]
public sealed class AvailabilityController : ControllerBase
{
    private readonly IAvailabilityService _availabilityService;
    private readonly ILogger<AvailabilityController> _logger;

    public AvailabilityController(IAvailabilityService availabilityService, ILogger<AvailabilityController> logger)
    {
        _availabilityService = availabilityService;
        _logger = logger;
    }

    [HttpGet]
    public async Task<ActionResult<GetAvailabilityResponseDto>> Get(CancellationToken ct)
    {
        try
        {
            GetAvailabilityResponseDto resp = await _availabilityService.GetSuggestionsAsync(ct);
            return Ok(resp);
        }
        catch (Services.AvailabilityService.ValidationProblemException ex)
        {
            // Consistente con CalendarService: regresamos 400 con errors.
            _logger.LogInformation(ex, "Availability: validation problem");
            return BadRequest(new ValidationProblemDetails(ex.Errors));
        }
    }
}
