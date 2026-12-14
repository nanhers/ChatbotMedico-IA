using ChatbotMedico.Client.CalendarClient.Interfaces;
using ChatbotMedico.Services;

namespace ChatbotMedico.Tests;

public sealed class AvailabilityCalculatorTests
{
    [Fact]
    public void CalculateFreeIntervals_WhenGapsExist_FiltersByMinimumDuration_AndKeepsFullGap()
    {
        // Ventana: 13-dic-2026 13:00 a 17:00 (-06:00)
        var windowStart = new DateTimeOffset(2026, 12, 13, 13, 0, 0, TimeSpan.FromHours(-6));
        var windowEnd = new DateTimeOffset(2026, 12, 13, 17, 0, 0, TimeSpan.FromHours(-6));

        // Busy: 13:00-13:30 y 15:00-16:10 y 16:30-17:00
        var busy = new List<CalendarEventInterval>
        {
            new(windowStart, windowStart.AddMinutes(30)),
            new(windowStart.AddHours(2), windowStart.AddHours(3).AddMinutes(10)),
            new(windowStart.AddHours(3).AddMinutes(30), windowEnd)
        };

        // Minimum 30 min
        var free = AvailabilityCalculator.CalculateFreeIntervals(windowStart, windowEnd, busy, TimeSpan.FromMinutes(30));

        // Esperado:
        // 13:30-15:00 (90 min) sí
        // 16:10-16:30 (20 min) no
        Assert.Collection(free,
            it =>
            {
                Assert.Equal(new DateTimeOffset(2026, 12, 13, 13, 30, 0, TimeSpan.FromHours(-6)), it.Start);
                Assert.Equal(new DateTimeOffset(2026, 12, 13, 15, 0, 0, TimeSpan.FromHours(-6)), it.End);
            });
    }

    [Fact]
    public void CalculateFreeIntervals_WhenBusyOverlaps_MergesAndCalculatesComplement()
    {
        var windowStart = new DateTimeOffset(2026, 12, 14, 8, 0, 0, TimeSpan.FromHours(-6));
        var windowEnd = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.FromHours(-6));

        // Busy overlaps: 08:30-09:00 y 08:50-10:00 (merge => 08:30-10:00)
        var busy = new List<CalendarEventInterval>
        {
            new(windowStart.AddMinutes(30), windowStart.AddHours(1)),
            new(windowStart.AddMinutes(50), windowStart.AddHours(2))
        };

        var free = AvailabilityCalculator.CalculateFreeIntervals(windowStart, windowEnd, busy, TimeSpan.FromMinutes(30));

        Assert.Collection(free,
            it =>
            {
                Assert.Equal(windowStart, it.Start);
                Assert.Equal(windowStart.AddMinutes(30), it.End);
            },
            it =>
            {
                Assert.Equal(windowStart.AddHours(2), it.Start);
                Assert.Equal(windowEnd, it.End);
            });
    }
}
