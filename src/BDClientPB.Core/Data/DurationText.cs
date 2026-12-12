using System.Globalization;

namespace BDClientPB.Core.Data;

public static class DurationText
{
    public static string Format(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
            elapsed = TimeSpan.Zero;
        if (elapsed.TotalMilliseconds < 1000)
            return $"{(int)Math.Round(elapsed.TotalMilliseconds)} мс";
        return elapsed.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture) + " с";
    }
}
