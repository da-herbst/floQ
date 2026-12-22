using floQ.Web.AdminCenter;
using floQ.Web.Auth;
using floQ.Web.Tenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace floQ.Tests.Auth;

/// <summary>Neue Konten: Adresse bestätigen, auf Freischaltung in OPS warten.</summary>
public sealed class TenantApprovalTests : IDisposable
{
    private const string Mail = "neu@example.com";

    private readonly TestHost _host = new();

    public void Dispose() => _host.Dispose();

    private bool IsApproved(Guid tenantId) => _host.Get<TenantApprovalService>().IsApproved(tenantId);

    // ── Freischaltung ──

    [Fact]
    public async Task Neues_Konto_ist_gesperrt_und_OPS_erfaehrt_es_erst_nach_der_Bestaetigung()
    {
        var userId = await _host.RegisterAsync(Mail);
        var tenantId = await _host.TenantOfAsync(userId);

        await _host.SyncAsync();

        Assert.False(IsApproved(tenantId));
        Assert.Equal(["floq-system"], _host.Ops.SeenInstances);
    }

    [Fact]
    public async Task Bestaetigtes_Konto_wartet_bis_OPS_freischaltet_und_bekommt_genau_eine_Mail()
    {
        var tenantId = await _host.TenantOfAsync(await _host.RegisterVerifiedAsync(Mail));

        await _host.SyncAsync();
        Assert.Contains("neu", _host.Ops.SeenInstances);
        Assert.False(IsApproved(tenantId));

        _host.Ops.Approved.Add("neu");
        await _host.SyncAsync();
        await _host.SyncAsync();

        Assert.True(IsApproved(tenantId));
        var mail = Assert.Single(_host.Ops.Mails, m => m.Tag == "account-approved");
        Assert.Equal((Mail, "neu"), (mail.To, mail.ShortName));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Ohne_Auskunft_von_OPS_bleibt_der_letzte_Stand(bool approvedBefore)
    {
        var tenantId = await _host.TenantOfAsync(await _host.RegisterVerifiedAsync(Mail));
        if (approvedBefore) _host.Ops.Approved.Add("neu");
        await _host.SyncAsync();

        _host.Ops.SendsApproval = false;
        await _host.SyncAsync();
        Assert.Equal(approvedBefore, IsApproved(tenantId));

        _host.Ops.Down = true;
        await _host.SyncAsync();
        Assert.Equal(approvedBefore, IsApproved(tenantId));
    }

    [Fact]
    public async Task Scheitert_die_Mail_ist_das_Konto_trotzdem_offen()
    {
        var tenantId = await _host.TenantOfAsync(await _host.RegisterVerifiedAsync(Mail));
        _host.Ops.Approved.Add("neu");
        _host.Ops.MailDown = true;

        await _host.SyncAsync();

        Assert.True(IsApproved(tenantId));
    }

    [Theory]
    [InlineData("Production", false)]
    [InlineData("Development", true)]
    public async Task AutoApprove_wirkt_nur_in_Development(string environment, bool expected)
    {
        using var host = new TestHost(environment);
        host.Registration.AutoApproveInDevelopment = true;

        var tenantId = await host.TenantOfAsync(await host.RegisterAsync(Mail));

        Assert.Equal(expected, host.Get<TenantApprovalService>().IsApproved(tenantId));
    }

    // ── E-Mail-Bestätigung ──

    [Fact]
    public async Task Unbestaetigte_Adresse_bleibt_frei_und_das_alte_Konto_verschwindet()
    {
        var first = await _host.RegisterAsync(Mail);
        var second = await _host.RegisterAsync(Mail);

        Assert.NotEqual(first, second);
        Assert.Equal(second, await _host.DbAsync(db => db.Users.Select(u => u.Id).SingleAsync()));
        Assert.Equal("neu", await _host.DbAsync(db => db.Tenants.Select(t => t.Slug).SingleAsync()));
    }

    [Fact]
    public async Task Code_Login_geht_nur_mit_bestaetigter_Adresse()
    {
        await _host.RegisterAsync(Mail);
        await BeginLoginAsync();
        Assert.Empty(_host.Ops.Mails);

        await _host.RegisterVerifiedAsync(Mail);
        await BeginLoginAsync();
        Assert.Equal("login-code", _host.Ops.Mails[^1].Tag);
        Assert.NotNull(await _host.CallAsync((LoginCodeService s) => s.CompleteAsync(Mail, _host.Ops.LastCode, default)));
    }

    [Fact]
    public async Task Code_ist_nach_fuenf_Fehlversuchen_tot()
    {
        var userId = await _host.RegisterAsync(Mail);
        await _host.CallAsync((LoginCodeService s) => s.BeginVerificationAsync(userId, default));
        var wrong = _host.Ops.LastCode == "000000" ? "000001" : "000000";

        for (var i = 0; i < 5; i++) Assert.False(await VerifyAsync(userId, wrong));

        Assert.False(await VerifyAsync(userId, _host.Ops.LastCode));
    }

    [Fact]
    public async Task Nicht_zugestellter_Code_laesst_sich_sofort_neu_anfordern()
    {
        var userId = await _host.RegisterAsync(Mail);
        _host.Ops.MailDown = true;
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            _host.CallAsync((LoginCodeService s) => s.BeginVerificationAsync(userId, default)));

        _host.Ops.MailDown = false;
        Assert.Equal(LoginCodeService.SendResult.Sent,
            await _host.CallAsync((LoginCodeService s) => s.BeginVerificationAsync(userId, default)));
        Assert.Equal(LoginCodeService.SendResult.TooSoon,
            await _host.CallAsync((LoginCodeService s) => s.BeginVerificationAsync(userId, default)));
    }

    [Fact]
    public async Task Nach_24_Stunden_ohne_Bestaetigung_wird_das_Konto_geloescht()
    {
        await _host.RegisterAsync(Mail);
        await _host.RegisterVerifiedAsync("bestaetigt@example.com");
        await _host.DbAsync(db => db.Users.ExecuteUpdateAsync(u =>
            u.SetProperty(x => x.CreatedAtUtc, DateTime.UtcNow.AddHours(-25))));

        await _host.SyncAsync();

        Assert.Equal("bestaetigt@example.com", await _host.DbAsync(db => db.Users.Select(u => u.Email).SingleAsync()));
    }

    [Fact]
    public async Task Kennung_der_System_Instanz_ist_als_Slug_reserviert()
    {
        await _host.RegisterAsync("floq-system@example.com");
        Assert.Equal("floq-system-2", await _host.DbAsync(db => db.Tenants.Select(t => t.Slug).SingleAsync()));
    }

    // ── Gate ──

    [Theory]
    [InlineData("/", 302)]
    [InlineData("/Billing", 302)]
    [InlineData("/api/v1/billing/customers", 403)]
    [InlineData("/authentisch", 302)]
    [InlineData("/auth/pending", 200)]
    [InlineData("/auth/logout", 200)]
    [InlineData("/css/floq.css", 200)]
    public async Task Gate_laesst_wartende_Konten_nur_auf_die_Warteseite(string path, int expected)
        => Assert.Equal(expected, await RequestAsync(path, await _host.TenantOfAsync(await _host.RegisterVerifiedAsync(Mail))));

    [Fact]
    public async Task Gate_laesst_freigeschaltete_und_anonyme_Zugriffe_durch()
    {
        var tenantId = await _host.TenantOfAsync(await _host.RegisterVerifiedAsync(Mail));
        _host.Ops.Approved.Add("neu");
        await _host.SyncAsync();

        Assert.Equal(200, await RequestAsync("/Billing", tenantId));
        Assert.Equal(200, await RequestAsync("/", null));
    }

    private async Task<int> RequestAsync(string path, Guid? tenantId)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Path = path;
        var tenant = new TenantContext();
        if (tenantId is { } id) tenant.SetTenant(id);
        await new TenantApprovalMiddleware(_ => Task.CompletedTask)
            .InvokeAsync(ctx, tenant, _host.Get<TenantApprovalService>());
        return ctx.Response.StatusCode;
    }

    private Task<bool> VerifyAsync(Guid userId, string code) =>
        _host.CallAsync((LoginCodeService s) => s.CompleteVerificationAsync(userId, code, default));

    private Task<bool> BeginLoginAsync() => _host.CallAsync(async (LoginCodeService s) =>
    {
        // Cooldown aus dem vorherigen Schritt überspringen.
        await _host.DbAsync(db => db.LoginCodes.ExecuteDeleteAsync());
        await s.BeginAsync(Mail, default);
        return true;
    });
}
