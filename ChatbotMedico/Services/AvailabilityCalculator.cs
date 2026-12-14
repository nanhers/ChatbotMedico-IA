using ChatbotMedico.Client.CalendarClient.Interfaces;

namespace ChatbotMedico.Services;

public static class AvailabilityCalculator
{
    public static IReadOnlyList<CalendarEventInterval> CalculateFreeIntervals(
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        IEnumerable<CalendarEventInterval> busyIntervals,
        TimeSpan minimumDuration)
    {
        if (windowEnd <= windowStart)
        {
            throw new ArgumentException("windowEnd debe ser mayor que windowStart.");
        }

        if (minimumDuration <= TimeSpan.Zero)
        {
            throw new ArgumentException("minimumDuration debe ser > 0.");
        }

        // Normalizar: intersectar con la ventana, y descartar intervalos vacíos.
        List<CalendarEventInterval> normalized = busyIntervals
            .Select(it => new CalendarEventInterval(
                Start: it.Start < windowStart ? windowStart : it.Start,
                End: it.End > windowEnd ? windowEnd : it.End))
            .Where(it => it.End > it.Start)
            .OrderBy(it => it.Start)
            .ToList();

        // Merge de intervalos ocupados (half-open [start,end))
        List<CalendarEventInterval> merged = new();
        foreach (var it in normalized)
        {
            if (merged.Count == 0)
            {
                merged.Add(it);
                continue;
            }

            var last = merged[^1];
            if (it.Start <= last.End)
            {
                DateTimeOffset newEnd = it.End > last.End ? it.End : last.End;
                merged[^1] = new CalendarEventInterval(last.Start, newEnd);
            }
            else
            {
                merged.Add(it);
            }
        }

        // Complemento dentro de [windowStart, windowEnd]
        List<CalendarEventInterval> free = new();
        DateTimeOffset cursor = windowStart;

        foreach (var busy in merged)
        {
            if (busy.Start > cursor)
            {
                var gap = new CalendarEventInterval(cursor, busy.Start);
                if (gap.End - gap.Start >= minimumDuration)
                {
                    free.Add(gap);
                }
            }

            if (busy.End > cursor)
            {
                cursor = busy.End;
            }
        }

        if (cursor < windowEnd)
        {
            var tail = new CalendarEventInterval(cursor, windowEnd);
            if (tail.End - tail.Start >= minimumDuration)
            {
                free.Add(tail);
            }
        }

        return free;
    }
}
