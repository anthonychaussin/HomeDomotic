using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using HomeDomotic.Infrastructure;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class RelayAuthorityTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("relay-ca").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    private RelayAuthority Create(string? url = null) => new(new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?> { ["LOCAL_CERT_PATH"] = Path.Combine(folder, "local.pfx"), ["RELAY_URL"] = url }).Build());

    [Fact]
    public void IssuedCertificateKeepsPhoneKeyAndChainsToPersistedAuthority()
    {
        using var phone = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var client = X509CertificateLoader.LoadCertificate(Create().Issue(phone.ExportSubjectPublicKeyInfo()));
        // Nouvelle instance : l'autorité relue sur disque doit être la même après un redémarrage.
        using var root = X509Certificate2.CreateFromPem(Create().AuthorityPem());

        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(root);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.2"));

        Assert.True(chain.Build(client));
        Assert.False(root.HasPrivateKey);
        Assert.Equal(phone.ExportSubjectPublicKeyInfo(), client.PublicKey.ExportSubjectPublicKeyInfo());
    }

    [Fact]
    public void RejectsUnsupportedKeys()
    {
        using var rsa = RSA.Create(2048);
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.Throws<ArgumentException>(() => Create().Issue(rsa.ExportSubjectPublicKeyInfo()));
        Assert.Throws<ArgumentException>(() => Create().Issue(p384.ExportSubjectPublicKeyInfo()));
        Assert.Throws<ArgumentException>(() => Create().Issue([1, 2, 3]));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("https://relais.example/", "https://relais.example")]
    public void UrlIsOptional(string? configured, string? expected) => Assert.Equal(expected, Create(configured).Url);
}
