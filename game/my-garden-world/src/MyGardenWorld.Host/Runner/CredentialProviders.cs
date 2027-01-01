using System.Security.Cryptography;
using System.Text;

namespace MyGardenWorld.Host;

/// <summary>An opaque credential held only in memory. The secret must never be logged, printed
/// or persisted in plain form; only the redacted fingerprint may leave this boundary.</summary>
public sealed record AccountCredential(string Secret, string Fingerprint, string SourceKind)
{
    public override string ToString() => $"AccountCredential({SourceKind}, fingerprint={Fingerprint})";
}

public interface ICredentialProvider
{
    ValueTask<AccountCredential> LoadAsync(string profileId, CancellationToken cancellationToken);
}

/// <summary>Correlation-only fingerprint: the first 12 hex characters of the SHA-256 of the
/// secret. It exists for log correlation only and must never be used for authentication or
/// identity decisions.</summary>
public static class CredentialFingerprint
{
    public static string Compute(string secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(hash)[..12];
    }
}

public sealed class EnvironmentCredentialProvider : ICredentialProvider
{
    private readonly string _envVarName;
    private readonly Func<string, string?> _getEnvironmentVariable;

    public EnvironmentCredentialProvider(string envVarName, Func<string, string?>? getEnvironmentVariable = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(envVarName);
        _envVarName = envVarName;
        _getEnvironmentVariable = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
    }

    public ValueTask<AccountCredential> LoadAsync(string profileId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var secret = _getEnvironmentVariable(_envVarName);
        if (string.IsNullOrEmpty(secret))
            throw new CredentialUnavailableException($"Credential environment variable '{_envVarName}' is not set for profile '{profileId}'.");
        return new ValueTask<AccountCredential>(new AccountCredential(secret, CredentialFingerprint.Compute(secret), "environment"));
    }
}

/// <summary>DPAPI (CurrentUser) protected credential file. Windows only; another Windows user
/// cannot unprotect the blob. The file stores only the protected bytes, never the secret.</summary>
public sealed class DpapiFileCredentialProvider : ICredentialProvider
{
    private static readonly byte[] Magic = "MGW1"u8.ToArray();
    private readonly string _filePath;
    private readonly object _storeGate = new();

    public DpapiFileCredentialProvider(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
    }

    public async ValueTask<AccountCredential> LoadAsync(string profileId, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("DPAPI credential files are only supported on Windows.");
        byte[] bytes;
        try { bytes = await File.ReadAllBytesAsync(_filePath, cancellationToken).ConfigureAwait(false); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        { throw new CredentialUnavailableException($"Credential file '{_filePath}' cannot be read.", exception); }
        if (bytes.Length <= Magic.Length || !bytes.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new CredentialUnavailableException($"Credential file '{_filePath}' has an unrecognized format.");
        byte[] plain;
        try
        {
            plain = ProtectedData.Unprotect(bytes.AsSpan(Magic.Length).ToArray(), Entropy(profileId), DataProtectionScope.CurrentUser);
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        { throw new CredentialUnavailableException($"Credential file '{_filePath}' cannot be unprotected for profile '{profileId}'.", exception); }
        string secret;
        try { secret = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(plain); }
        catch (DecoderFallbackException exception)
        { throw new CredentialUnavailableException($"Credential file '{_filePath}' does not decode as strict UTF-8.", exception); }
        finally { Array.Clear(plain, 0, plain.Length); }
        if (string.IsNullOrEmpty(secret)) throw new CredentialUnavailableException("Protected credential file is empty.");
        return new AccountCredential(secret, CredentialFingerprint.Compute(secret), "dpapi-file");
    }

    public void Store(string profileId, string secret)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("DPAPI credential files are only supported on Windows.");
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        var plain = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(secret);
        try
        {
            var protectedBytes = ProtectedData.Protect(plain, Entropy(profileId), DataProtectionScope.CurrentUser);
            var bytes = Magic.Concat(protectedBytes).ToArray();
            var directory = Path.GetDirectoryName(Path.GetFullPath(_filePath));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            lock (_storeGate)
            {
                var tempPath = _filePath + ".tmp-" + Guid.NewGuid().ToString("N");
                using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(tempPath, _filePath, overwrite: true);
            }
        }
        finally { Array.Clear(plain, 0, plain.Length); }
    }

    private static byte[] Entropy(string profileId) => Encoding.UTF8.GetBytes(profileId);
}

public sealed class CredentialUnavailableException : Exception
{
    public CredentialUnavailableException(string message) : base(message) { }
    public CredentialUnavailableException(string message, Exception inner) : base(message, inner) { }
}
