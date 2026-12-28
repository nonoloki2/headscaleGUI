using Xunit;
using System.Security.Claims;
using HeadscaleGui.Auth;
using HeadscaleGui.Headscale;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;

namespace HeadscaleGui.Tests;

public sealed class AuthTests
{
    private sealed class FixedState(ClaimsPrincipal user) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(user));
    }

    private static WriteGuard Guard(string? role, bool demo = false)
    {
        var identity = role is null ? new ClaimsIdentity() : new ClaimsIdentity([new Claim(ClaimTypes.Name, "pessoa"), new Claim(ClaimTypes.Role, role)], "test");
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Headscale:Demo"] = demo.ToString() }).Build();
        return new WriteGuard(new FixedState(new ClaimsPrincipal(identity)), settings);
    }

    [Theory]
    [InlineData(PanelRoles.Administrator)]
    [InlineData(PanelRoles.Operator)]
    public async Task AdministratorAndOperatorMayWrite(string role) => await Guard(role).EnsureCanWriteAsync();

    [Fact]
    public async Task ViewerCannotWrite() =>
        await Assert.ThrowsAsync<HeadscaleException>(() => Guard(PanelRoles.Viewer).EnsureCanWriteAsync());

    [Fact]
    public async Task AnonymousCannotWrite() =>
        await Assert.ThrowsAsync<HeadscaleException>(() => Guard(null).EnsureCanWriteAsync());

    [Fact]
    public async Task ActorIsTheSignedInName() => Assert.Equal("pessoa", await Guard(PanelRoles.Viewer).ActorAsync());

    private sealed class Ring : ILookupProtectorKeyRing
    {
        private readonly string key = Convert.ToBase64String(new byte[32].Select((_, i) => (byte)(i + 1)).ToArray());
        public string this[string keyId] => key;
        public string CurrentKeyId => "k1";
        public IEnumerable<string> GetAllKeyIds() => ["k1"];
    }

    [Fact]
    public void SecretsRoundTripAndAreNotStoredInClear()
    {
        var protector = new AesGcmLookupProtector(new Ring());
        var stored = protector.Protect("k1", "JBSWY3DPEHPK3PXP");
        Assert.DoesNotContain("JBSWY3", stored);
        Assert.Equal("JBSWY3DPEHPK3PXP", protector.Unprotect("k1", stored));
        Assert.NotEqual(stored, protector.Protect("k1", "JBSWY3DPEHPK3PXP"));
    }

    [Fact]
    public void TamperedSecretIsRejected()
    {
        var protector = new AesGcmLookupProtector(new Ring());
        var bytes = Convert.FromBase64String(protector.Protect("k1", "segredo"));
        bytes[^1] ^= 1;
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => protector.Unprotect("k1", Convert.ToBase64String(bytes)));
    }

    [Theory]
    [InlineData("aaaaaaaaaaaaaaaa", false)]
    [InlineData("pessoa-senha-longa-123", false)]
    [InlineData("cavalo-bateria-grampo-9", true)]
    public async Task WeakPasswordsAreRefused(string password, bool accepted)
    {
        var result = await new WeakPasswordValidator().ValidateAsync(null!, new PanelUser { UserName = "pessoa" }, password);
        Assert.Equal(accepted, result.Succeeded);
    }
}
