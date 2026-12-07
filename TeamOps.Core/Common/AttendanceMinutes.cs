namespace TeamOps.Core.Common;

public readonly record struct AttendanceMinutes(double Expected, double Worked)
{
    public static double Percent(double worked, double expected) =>
        expected <= 0 ? 0 : Math.Round(Math.Clamp(worked / expected, 0, 1) * 100, 2);

    public static AttendanceMinutes Calculate(DateTime start, DateTime end, DateTime? arrival,
        DateTime? departure, IEnumerable<(DateTime Start, DateTime End)> breaks, bool absent = false)
    {
        var first = arrival > start ? arrival.Value : start;
        var last = departure < end ? departure.Value : end;
        double expected = 0, worked = 0;
        var cursor = start;
        void CountUntil(DateTime limit)
        {
            if (limit <= cursor) return;
            expected += (limit - cursor).TotalMinutes;
            var from = first > cursor ? first : cursor;
            var to = last < limit ? last : limit;
            if (!absent && to > from) worked += (to - from).TotalMinutes;
        }

        foreach (var pause in breaks.OrderBy(item => item.Start))
        {
            if (pause.End <= cursor || pause.Start >= end || pause.End <= pause.Start) continue;
            CountUntil(pause.Start);
            cursor = pause.End;
        }
        CountUntil(end);
        return new(expected, worked);
    }
}
