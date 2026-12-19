using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace HomeDomotic.Infrastructure;

/// <summary>
/// Autorité privée du Pi pour l'accès à distance. Le relais (VPS) ne connaît que son certificat public et refuse
/// toute connexion sans certificat client signé ici. La clé privée du téléphone reste dans son Keystore.
/// </summary>
public sealed class RelayAuthority(IConfiguration config)
{
    private readonly object gate = new();
    private X509Certificate2? authority;

    /// <summary>Adresse publique du relais, ou null si l'accès à distance n'est pas configuré.</summary>
    public string? Url => config["RELAY_URL"]?.TrimEnd('/') is { Length: > 0 } url ? url : null;

    private string AuthorityPath => Path.Combine(
        Path.GetDirectoryName(Path.GetFullPath(config["LOCAL_CERT_PATH"] ?? ".local/https/local.pfx"))!, "relay-ca.pfx");

    public string AuthorityPem() => LoadOrCreate().ExportCertificatePem();

    /// <summary>Signe la clé publique EC P-256 (SubjectPublicKeyInfo) d'un téléphone déjà associé.</summary>
    public byte[] Issue(byte[] subjectPublicKeyInfo)
    {
        using var key = ECDsa.Create();
        try { key.ImportSubjectPublicKeyInfo(subjectPublicKeyInfo, out _); }
        catch (CryptographicException error) { throw new ArgumentException("Clé publique invalide.", error); }
        if (key.ExportParameters(false).Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
            throw new ArgumentException("Clé EC P-256 attendue.");
        var issuer = LoadOrCreate();
        var request = new CertificateRequest($"CN=HomeDomotic mobile {Guid.NewGuid():N}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.2")], true));
        using var certificate = request.Create(issuer, DateTimeOffset.UtcNow.AddDays(-1), issuer.NotAfter, RandomNumberGenerator.GetBytes(16));
        return certificate.RawData;
    }

    private X509Certificate2 LoadOrCreate()
    {
        lock (gate)
        {
            if (authority is not null) return authority;
            var path = AuthorityPath;
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                var request = new CertificateRequest("CN=HomeDomotic relay CA", key, HashAlgorithmName.SHA256);
                request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
                request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
                using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddYears(10));
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
                if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using var file = new FileStream(path, options);
                file.Write(created.Export(X509ContentType.Pkcs12, ""));
            }
            return authority = X509CertificateLoader.LoadPkcs12FromFile(path, "");
        }
    }
}
