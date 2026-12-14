using System.Globalization;
using System.Text.RegularExpressions;

namespace Grab.Api.Services;

public static class BusinessHours
{
    // A blank schedule or legacy prose has no machine-readable restrictions.
    public static bool Open(string hours, DateTimeOffset instant)
    {
        if (string.IsNullOrWhiteSpace(hours)) return true;
        var local = instant.ToOffset(TimeSpan.FromHours(7));
        var today = local.ToString("ddd", CultureInfo.InvariantCulture);
        var yesterday = local.AddDays(-1).ToString("ddd", CultureInfo.InvariantCulture);
        var now = TimeOnly.FromDateTime(local.DateTime);
        foreach (var part in hours.Split(';'))
        {
            var fields = Regex.Match(part.Trim(), @"^(Mon|Tue|Wed|Thu|Fri|Sat|Sun) (\d\d:\d\d)-(\d\d:\d\d)$");
            if (!fields.Success ||
                !TimeOnly.TryParseExact(fields.Groups[2].Value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
                !TimeOnly.TryParseExact(fields.Groups[3].Value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)) return true;
            var day = fields.Groups[1].Value;
            if (start < end ? day == today && now >= start && now < end :
                (day == today && now >= start) || (day == yesterday && now < end)) return true;
        }
        return false;
    }
}
