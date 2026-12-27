namespace SmartSentinelEye.Identity.Application.Commands.Handlers;

internal static class ClientNameShape
{
    public static bool IsHyphenSeparatedAlphanumeric(string name) =>
        name.Split('-').All(segment => segment.Length > 0 && segment.All(char.IsLetterOrDigit));
}
