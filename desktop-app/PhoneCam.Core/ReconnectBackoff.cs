namespace PhoneCam.Core;

public static class ReconnectBackoff
{
    private static readonly TimeSpan[] Delays =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(30),
    ];

    public static TimeSpan ForAttempt(int attempt) => Delays[Math.Clamp(attempt, 0, Delays.Length - 1)];
}
