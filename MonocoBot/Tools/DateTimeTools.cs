using System.ComponentModel;

namespace MonocoBot.Tools;

public class DateTimeTools
{
    [Description("Converts a date/time value from one timezone to another. " +
        "The current date and time are already provided in your context, so you do not need a tool to ask what time it is now.")]
    public string ConvertTimezone(
        [Description("The date/time string (e.g., '2024-06-15 14:30')")] string dateTime,
        [Description("Source timezone ID (e.g., 'America/New_York')")] string fromTimezone,
        [Description("Target timezone ID (e.g., 'Europe/London')")] string toTimezone)
    {
        try
        {
            if (!DateTime.TryParse(dateTime, out var dt))
                return $"Could not parse '{dateTime}' as a date/time. Use a format like '2024-06-15 14:30'.";

            var fromTz = TimeZoneInfo.FindSystemTimeZoneById(fromTimezone);
            var toTz = TimeZoneInfo.FindSystemTimeZoneById(toTimezone);

            var utcTime = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(dt, DateTimeKind.Unspecified), fromTz);
            var converted = TimeZoneInfo.ConvertTimeFromUtc(utcTime, toTz);

            return $"{dt:yyyy-MM-dd HH:mm:ss} ({fromTz.StandardName}) = {converted:yyyy-MM-dd HH:mm:ss} ({toTz.StandardName})";
        }
        catch (TimeZoneNotFoundException ex)
        {
            return $"Unknown timezone: {ex.Message}";
        }
        catch (Exception ex)
        {
            return $"Conversion failed: {ex.Message}";
        }
    }
}
