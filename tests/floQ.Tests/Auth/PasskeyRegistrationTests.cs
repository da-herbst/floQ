using Fido2NetLib;
using floQ.Domain.Identity;
using floQ.Web.Auth;
using floQ.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace floQ.Tests.Auth;

/// <summary>
/// Wer darf einen Passkey anlegen? Die Browser-Kryptografie ist gestubbt —
/// geprüft werden die Konto-Regeln in <see cref="PasskeyService"/> gegen eine
/// echte (SQLite-In-Memory-)Datenbank. „Vergeben" heißt: Adresse bestätigt.
/// </summary>
public sealed class PasskeyRegistrationTests : IDisposable
{
    private const string Mail = "opfer@example.com";

    private readonly TestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Offen_NeuesKonto_LegtUserMandantUndPasskeyAn()
    {
        var userId = await RegisterAsync(Mail);

        using var db = NewDb();
        Assert.Equal(userId, (await db.Users.SingleAsync()).Id);
        Assert.Equal(userId, (await db.UserTenants.SingleAsync()).UserId);
        Assert.Equal(userId, (await db.PasskeyCredentials.SingleAsync()).UserId);
    }

    [Fact]
    public async Task Begin_SchreibtNichtsInDieDatenbank()
    {
        await BeginAsync(Mail);

        using var db = NewDb();
        Assert.Empty(await db.Users.ToListAsync());
    }

    [Theory]
    [InlineData(Mail)]
    [InlineData("  OPFER@Example.com ")]
    public async Task Begin_Anonym_VergebeneMail_WirdAbgelehnt(string mail)
    {
        await RegisterAsync(Mail);

        await Assert.ThrowsAsync<InvalidOperationException>(() => BeginAsync(mail));
    }

    [Fact]
    public async Task Begin_Anonym_KontoMitWiderrufenenPasskeys_WirdAbgelehnt()
    {
        await RegisterAsync(Mail);
        using (var db = NewDb())
            await db.PasskeyCredentials.ExecuteDeleteAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => BeginAsync(Mail));
    }

    [Fact]
    public async Task Complete_Anonym_KontoInzwischenEntstanden_WirdAbgelehnt()
    {
        var attackerOptions = await BeginAsync(Mail);
        await RegisterAsync(Mail);

        await Assert.ThrowsAsync<InvalidOperationException>(() => CompleteAsync(attackerOptions));
        await AssertPasskeyCountAsync(1);
    }

    [Fact]
    public async Task Complete_Anonym_MitOptionsEinesBestehendenKontos_WirdAbgelehnt()
    {
        var userId = await RegisterAsync(Mail);
        var options = await BeginAsync("", currentUserId: userId);

        // Sitzung zwischen Begin und Complete beendet.
        await Assert.ThrowsAsync<InvalidOperationException>(() => CompleteAsync(options));
        await AssertPasskeyCountAsync(1);
    }

    [Fact]
    public async Task Complete_AlsAndererUser_WirdAbgelehnt()
    {
        var victim = await RegisterAsync(Mail);
        var other = await RegisterAsync("andere@example.com");
        var options = await BeginAsync("", currentUserId: victim);

        await Assert.ThrowsAsync<InvalidOperationException>(() => CompleteAsync(options, currentUserId: other));
        await AssertPasskeyCountAsync(2);
    }

    [Fact]
    public async Task Eingeloggt_FremdeMailImRequest_PasskeyLandetImEigenenKonto()
    {
        var victim = await RegisterAsync(Mail);
        var self = await RegisterAsync("selbst@example.com");

        var options = await BeginAsync(Mail, currentUserId: self);
        await CompleteAsync(options, currentUserId: self);

        using var db = NewDb();
        Assert.Equal(1, await db.PasskeyCredentials.CountAsync(p => p.UserId == victim));
        Assert.Equal(2, await db.PasskeyCredentials.CountAsync(p => p.UserId == self));
        Assert.Equal(2, await db.Tenants.CountAsync());
    }

    [Fact]
    public async Task Geschlossen_Anonym_WirdInBeidenSchrittenAbgelehnt()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => BeginAsync(Mail, open: false));

        var options = await BeginAsync(Mail);
        await Assert.ThrowsAsync<InvalidOperationException>(() => CompleteAsync(options, open: false));

        using var db = NewDb();
        Assert.Empty(await db.Users.ToListAsync());
    }

    [Fact]
    public async Task Geschlossen_Eingeloggt_WeitererPasskeyMoeglich()
    {
        var userId = await RegisterAsync(Mail);

        var options = await BeginAsync("", currentUserId: userId, open: false);
        await CompleteAsync(options, currentUserId: userId, open: false);

        await AssertPasskeyCountAsync(2);
    }

    [Fact]
    public async Task LeererAltEintrag_BlockiertDieMailNicht()
    {
        using (var db = NewDb())
        {
            db.Users.Add(new User { Email = Mail, DisplayName = "abgebrochen" });
            await db.SaveChangesAsync();
        }

        var userId = await RegisterAsync(Mail);

        using var check = NewDb();
        Assert.Equal(userId, (await check.Users.SingleAsync()).Id);
    }

    [Fact]
    public void Schalter_OhneKonfiguration_IstGeschlossen()
        => Assert.False(new RegistrationOptions().Enabled);

    // ── Helfer ──

    private Task<Guid> RegisterAsync(string email) => _host.RegisterVerifiedAsync(email);

    private Task<CredentialCreateOptions> BeginAsync(string email, Guid? currentUserId = null, bool open = true)
    {
        _host.Registration.Enabled = open;
        return _host.BeginAsync(email, currentUserId);
    }

    private Task<Guid> CompleteAsync(CredentialCreateOptions options, Guid? currentUserId = null, bool open = true)
    {
        _host.Registration.Enabled = open;
        return _host.CompleteAsync(options, currentUserId);
    }

    private async Task AssertPasskeyCountAsync(int expected) =>
        Assert.Equal(expected, await _host.DbAsync(db => db.PasskeyCredentials.CountAsync()));

    private AppDbContext NewDb() => _host.Get<IServiceScopeFactory>().CreateScope()
        .ServiceProvider.GetRequiredService<AppDbContext>();
}
