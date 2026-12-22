using System.Threading.RateLimiting;

namespace floQ.Web.Auth;

/// <summary>
/// Missbrauchsschutz rund um Registrierung und E-Mail-Codes: begrenzt neue
/// Konten je IP und Code-Mails je Adresse. Letzteres schützt fremde Postfächer
/// und begrenzt zugleich die Rateversuche (5 je Code). Im Speicher — nach einem
/// Neustart beginnt die Zählung neu.
/// </summary>
public sealed class RegistrationLimiter : IDisposable
{
    public const int AccountsPerIpAndHour = 10;
    public const int CodesPerEmailAndHour = 5;

    private readonly PartitionedRateLimiter<string> _accounts = PerHour(AccountsPerIpAndHour);
    private readonly PartitionedRateLimiter<string> _codes = PerHour(CodesPerEmailAndHour);

    public bool TryCreateAccount(string ip) => _accounts.AttemptAcquire(ip).IsAcquired;

    public bool TrySendCode(string email) => _codes.AttemptAcquire(email).IsAcquired;

    private static PartitionedRateLimiter<string> PerHour(int permits) =>
        PartitionedRateLimiter.Create<string, string>(key => RateLimitPartition.GetSlidingWindowLimiter(key,
            _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = permits,
                Window = TimeSpan.FromHours(1),
                SegmentsPerWindow = 6,
            }));

    public void Dispose()
    {
        _accounts.Dispose();
        _codes.Dispose();
    }
}
