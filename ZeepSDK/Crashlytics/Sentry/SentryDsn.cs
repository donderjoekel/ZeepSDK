using System;

namespace ZeepSDK.Crashlytics.Sentry;

/// <summary>
/// A parsed Sentry DSN of the form <c>https://&lt;public key&gt;@&lt;host&gt;[:port][/path]/&lt;project id&gt;</c>.
/// </summary>
internal sealed class SentryDsn
{
    private SentryDsn(string original, string publicKey, string projectId, Uri envelopeUri)
    {
        Original = original;
        PublicKey = publicKey;
        ProjectId = projectId;
        EnvelopeUri = envelopeUri;
    }

    /// <summary>The DSN without any legacy secret key, safe to send in envelope headers.</summary>
    public string Original { get; }
    public string PublicKey { get; }
    public string ProjectId { get; }
    public Uri EnvelopeUri { get; }

    /// <summary>
    /// Parses a DSN. Returns false for null, empty, whitespace or malformed values, which disables reporting.
    /// </summary>
    public static bool TryParse(string value, out SentryDsn dsn)
    {
        dsn = null;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        string trimmed = value.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri uri))
            return false;

        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            return false;

        string userInfo = uri.UserInfo;
        if (string.IsNullOrEmpty(userInfo))
            return false;

        // Legacy DSNs carry "public:secret"; only the public key is needed.
        int colon = userInfo.IndexOf(':');
        string publicKey = colon >= 0 ? userInfo.Substring(0, colon) : userInfo;
        if (publicKey.Length == 0)
            return false;

        string path = uri.AbsolutePath.TrimEnd('/');
        int lastSlash = path.LastIndexOf('/');
        if (lastSlash < 0)
            return false;

        string projectId = path.Substring(lastSlash + 1);
        if (projectId.Length == 0)
            return false;

        foreach (char c in projectId)
        {
            if (!char.IsLetterOrDigit(c) && c != '-' && c != '_')
                return false;
        }

        string basePath = path.Substring(0, lastSlash);
        UriBuilder builder = new(uri.Scheme, uri.Host, uri.Port, $"{basePath}/api/{projectId}/envelope/");

        // Rebuild the DSN from its public parts so a legacy secret key is never repeated in envelopes.
        string authority = uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
        string publicDsn = $"{uri.Scheme}://{publicKey}@{authority}{basePath}/{projectId}";
        dsn = new SentryDsn(publicDsn, publicKey, projectId, builder.Uri);
        return true;
    }

    /// <summary>
    /// The value of the <c>X-Sentry-Auth</c> header.
    /// </summary>
    public string GetAuthHeader(string clientName)
    {
        return $"Sentry sentry_version=7, sentry_client={clientName}, sentry_key={PublicKey}";
    }
}
