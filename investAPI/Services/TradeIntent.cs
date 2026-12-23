using System.Text.RegularExpressions;

namespace investAPI.Services;

// Snabb förkontroll utan AI. Den får gärna släppa igenom för mycket:
// modellen avgör sedan om meddelandet verkligen är en order.
public static partial class TradeIntent
{
    public static bool MayBeTrade(string message) => TradePattern().IsMatch(message);

    [GeneratedRegex(
        @"\b(köp|köpa|köper|sälj|sälja|säljer|investera|investerar|handla|handlar|avyttra|buy|buying|sell|selling|invest|purchase)\b|\d\s*(kr|kronor|sek)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TradePattern();
}
