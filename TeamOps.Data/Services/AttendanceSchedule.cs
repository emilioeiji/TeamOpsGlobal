using System.Configuration;
using System.Globalization;

namespace TeamOps.Core.Common;

public static class AttendanceSchedule
{
    public static IEnumerable<(DateTime Start, DateTime End)> Breaks(OvertimeShiftWindow shift)
    {
        var key = "AttendanceBreaks" + shift.ShiftKind;
        var value = ConfigurationManager.AppSettings[key] ?? "";
        foreach (var segment in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = segment.Split('-', StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || !TimeOnly.TryParseExact(parts[0], "HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var from) || !TimeOnly.TryParseExact(parts[1], "HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var to) || from == to)
                throw new ConfigurationErrorsException(key + " — HH:mm-HH:mm");
            var start = shift.ScheduledStart.Date.Add(from.ToTimeSpan());
            if (start < shift.ScheduledStart && shift.ShiftKind == OvertimeShiftKind.Yakin) start = start.AddDays(1);
            var end = start.Date.Add(to.ToTimeSpan());
            yield return (start, end <= start ? end.AddDays(1) : end);
        }
    }
}
