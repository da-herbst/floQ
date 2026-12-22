using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Fido2NetLib;
using Fido2NetLib.Objects;
using floQ.Web.AdminCenter;
using floQ.Web.Auth;
using floQ.Web.Data;
using floQ.Web.Services.Mail;
using floQ.Web.Services.Storage;
using floQ.Web.Tenancy;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace floQ.Tests.Auth;

/// <summary>
/// Die Dienste rund um Registrierung und Freischaltung gegen eine SQLite-
/// In-Memory-Datenbank, mit gestubbter Browser-Kryptografie und einem falschen OPS.
/// </summary>
internal sealed class TestHost : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly ServiceProvider _services;

    public FakeOps Ops { get; } = new();

    public RegistrationOptions Registration { get; } = new() { Enabled = true };

    public TestHost(string environment = "Production")
    {
        _connection.Open();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton<IWebHostEnvironment>(new TestEnvironment(environment));
        services.AddScoped<ITenantContext, TenantContext>();
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(_connection));
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(Registration));
        services.Configure<AdminCenterOptions>(o =>
        {
            o.BaseUrl = "https://ops.test";
            o.PlatformKey = "test-key";
            o.Host = "floq.test";
        });
        services.AddHttpClient(AdminCenterSyncService.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Ops);
        services.AddSingleton<IFido2, StubFido2>();
        services.AddSingleton<IAdminCenterSyncTrigger, AdminCenterSyncTrigger>();
        services.AddSingleton<UploadStorage>();
        services.AddSingleton<ModuleCatalog>();
        services.AddSingleton<ModuleGateService>();
        services.AddSingleton<TenantShutoffService>();
        services.AddSingleton<TenantApprovalService>();
        services.AddSingleton<RegistrationLimiter>();
        services.AddSingleton<SystemMailer>();
        services.AddSingleton<AdminCenterSyncService>();
        services.AddScoped<TenantLifecycleService>();
        services.AddScoped<PasskeyService>();
        services.AddScoped<LoginCodeService>();
        _services = services.BuildServiceProvider();

        // Nur Test-Schema, Migrationen sind Postgres-spezifisch.
        using var scope = _services.CreateScope();
        scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }

    public T Get<T>() where T : notnull => _services.GetRequiredService<T>();

    /// <summary>Je Aufruf ein eigener Scope, wie bei getrennten Requests.</summary>
    public async Task<TResult> CallAsync<T, TResult>(Func<T, Task<TResult>> act) where T : notnull
    {
        await using var scope = _services.CreateAsyncScope();
        return await act(scope.ServiceProvider.GetRequiredService<T>());
    }

    public Task<TResult> DbAsync<TResult>(Func<AppDbContext, Task<TResult>> act) => CallAsync(act);

    public Task<CredentialCreateOptions> BeginAsync(string email, Guid? currentUserId = null) =>
        CallAsync((PasskeyService s) => s.BeginRegistrationAsync(email, "Test", currentUserId, default));

    public Task<Guid> CompleteAsync(CredentialCreateOptions options, Guid? currentUserId = null) =>
        CallAsync((PasskeyService s) => s.CompleteRegistrationAsync(null!, options, "Passkey", currentUserId, default));

    public async Task<Guid> RegisterAsync(string email) => await CompleteAsync(await BeginAsync(email));

    /// <summary>Registriert und bestätigt die Adresse mit dem gemailten Code.</summary>
    public async Task<Guid> RegisterVerifiedAsync(string email)
    {
        var userId = await RegisterAsync(email);
        await CallAsync((LoginCodeService s) => s.BeginVerificationAsync(userId, default));
        Assert.True(await CallAsync((LoginCodeService s) => s.CompleteVerificationAsync(userId, Ops.LastCode, default)));
        return userId;
    }

    public Task SyncAsync() => Get<AdminCenterSyncService>().PullAllTenantsAsync(default);

    public Task<Guid> TenantOfAsync(Guid userId) =>
        DbAsync(db => db.UserTenants.Where(ut => ut.UserId == userId).Select(ut => ut.TenantId).SingleAsync());

    /// <summary>Falsches OPS: merkt sich Mails und gemeldete Instanzen.</summary>
    internal sealed class FakeOps : HttpMessageHandler
    {
        public sealed record Mail(string ShortName, string To, string Subject, string Tag);

        public List<Mail> Mails { get; } = [];
        public HashSet<string> SeenInstances { get; } = [];
        public HashSet<string> Approved { get; } = [];

        public bool MailDown { get; set; }
        public bool Down { get; set; }

        /// <summary>false = altes OPS ohne Freischaltung in der Antwort.</summary>
        public bool SendsApproval { get; set; } = true;

        public string LastCode => Mails.Last(m => m.Tag is "email-verification" or "login-code").Subject[..6];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Down) throw new HttpRequestException("OPS nicht erreichbar.");
            Assert.Equal("test-key", request.Headers.GetValues("X-Platform-Key").Single());
            var shortName = request.Headers.GetValues("X-Instance-ShortName").Single();

            switch (request.RequestUri!.AbsolutePath)
            {
                case "/api/system-mail":
                    if (MailDown) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                    var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
                    Mails.Add(new Mail(shortName, body.GetProperty("to").GetString()!,
                        body.GetProperty("subject").GetString()!, body.GetProperty("tag").GetString()!));
                    return Json("""{"sent":true}""");

                case "/api/global-settings":
                    SeenInstances.Add(shortName);
                    var approval = SendsApproval
                        ? $$""" "approval": { "approved": {{(Approved.Contains(shortName) ? "true" : "false")}} }, """
                        : "";
                    return Json($$"""{ "data": { {{approval}} "shutoff": { "active": false } } }""");

                default:
                    return Json("{}");
            }
        }

        private static HttpResponseMessage Json(string json) =>
            new(HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
    }

    /// <summary>Echte Options-Erzeugung, aber jede Attestation gilt als gültig.</summary>
    private sealed class StubFido2 : IFido2
    {
        private readonly Fido2 _inner = new(new Fido2Configuration
        {
            ServerDomain = "localhost",
            ServerName = "Test",
            Origins = new HashSet<string> { "https://localhost" }
        });

        public CredentialCreateOptions RequestNewCredential(RequestNewCredentialParams p) => _inner.RequestNewCredential(p);

        public Task<RegisteredPublicKeyCredential> MakeNewCredentialAsync(
            MakeNewCredentialParams p, CancellationToken cancellationToken = default)
            => Task.FromResult(new RegisteredPublicKeyCredential
            {
                Type = PublicKeyCredentialType.PublicKey,
                Id = RandomNumberGenerator.GetBytes(16),
                PublicKey = [1],
                User = p.OriginalOptions.User,
                AttestationFormat = "none"
            });

        public AssertionOptions GetAssertionOptions(GetAssertionOptionsParams p) => throw new NotSupportedException();

        public Task<VerifyAssertionResult> MakeAssertionAsync(
            MakeAssertionParams p, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class TestEnvironment(string name) : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "floQ.Tests";
        public string ContentRootPath { get; set; } = Path.Combine(Path.GetTempPath(), "floq-tests");
        public string WebRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
