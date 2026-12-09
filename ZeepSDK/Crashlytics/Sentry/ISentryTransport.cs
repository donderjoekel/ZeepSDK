using System;
using System.IO;
using System.Net;

namespace ZeepSDK.Crashlytics.Sentry;

internal readonly struct SentryTransportResult
{
    public SentryTransportResult(int statusCode, TimeSpan? retryAfter, string body)
    {
        StatusCode = statusCode;
        RetryAfter = retryAfter;
        Body = body;
    }

    /// <summary>
    /// The HTTP status code, or 0 when the request failed before a response arrived.
    /// </summary>
    public int StatusCode { get; }

    public TimeSpan? RetryAfter { get; }
    public string Body { get; }
    public bool IsSuccess => StatusCode >= 200 && StatusCode < 300;
}

/// <summary>
/// Sends a serialized envelope. Called on the reporter's background thread only.
/// </summary>
internal interface ISentryTransport
{
    SentryTransportResult Send(SentryDsn dsn, byte[] envelope);
}

/// <summary>
/// Sends envelopes with <see cref="HttpWebRequest"/>, which works off the main thread in Unity's Mono.
/// </summary>
internal sealed class HttpSentryTransport : ISentryTransport
{
    private readonly string _clientName;
    private readonly int _timeoutMilliseconds;

    public HttpSentryTransport(string clientName, TimeSpan timeout)
    {
        _clientName = clientName;
        _timeoutMilliseconds = (int)timeout.TotalMilliseconds;
    }

    public SentryTransportResult Send(SentryDsn dsn, byte[] envelope)
    {
#pragma warning disable SYSLIB0014 // HttpWebRequest is the dependable client in Unity's Mono.
        try
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(dsn.EnvelopeUri);
            request.Method = "POST";
            request.ContentType = SentryEnvelope.ContentType;
            request.UserAgent = _clientName;
            request.Headers["X-Sentry-Auth"] = dsn.GetAuthHeader(_clientName);
            request.Timeout = _timeoutMilliseconds;
            request.ReadWriteTimeout = _timeoutMilliseconds;
            request.ContentLength = envelope.Length;

            using (Stream body = request.GetRequestStream())
                body.Write(envelope, 0, envelope.Length);

            using HttpWebResponse response = (HttpWebResponse)request.GetResponse();
            return Read(response);
        }
        catch (WebException e) when (e.Response is HttpWebResponse errorResponse)
        {
            using (errorResponse)
                return Read(errorResponse);
        }
#pragma warning restore SYSLIB0014
    }

    private static SentryTransportResult Read(HttpWebResponse response)
    {
        string body;
        using (StreamReader reader = new(response.GetResponseStream()))
            body = reader.ReadToEnd();

        TimeSpan? retryAfter = SentryRateLimit.Parse(
            response.Headers["X-Sentry-Rate-Limits"],
            response.Headers["Retry-After"]);

        return new SentryTransportResult((int)response.StatusCode, retryAfter, body);
    }
}

internal static class SentryRateLimit
{
    /// <summary>The longest pause honoured, so absurd header values cannot overflow time arithmetic.</summary>
    public static readonly TimeSpan MaxLimit = TimeSpan.FromHours(24);

    private static TimeSpan Clamp(double seconds)
    {
        if (double.IsNaN(seconds) || seconds <= 0)
            return TimeSpan.Zero;

        return seconds >= MaxLimit.TotalSeconds ? MaxLimit : TimeSpan.FromSeconds(seconds);
    }

    /// <summary>
    /// Reads how long to stop sending from <c>X-Sentry-Rate-Limits</c> (preferred) or <c>Retry-After</c>.
    /// Returns the longest limit that applies to events, or null when neither header gives one.
    /// </summary>
    public static TimeSpan? Parse(string sentryRateLimits, string retryAfter)
    {
        TimeSpan? longest = null;

        if (!string.IsNullOrWhiteSpace(sentryRateLimits))
        {
            // "<seconds>:<categories>:<scope>[:...], ..." where an empty category list means all categories.
            foreach (string limit in sentryRateLimits.Split(','))
            {
                string[] parts = limit.Trim().Split(':');
                if (parts.Length == 0 || !double.TryParse(parts[0], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double seconds))
                    continue;

                string categories = parts.Length > 1 ? parts[1] : string.Empty;
                if (categories.Length > 0 && Array.IndexOf(categories.Split(';'), "error") < 0)
                    continue;

                TimeSpan duration = Clamp(seconds);
                if (longest == null || duration > longest)
                    longest = duration;
            }

            if (longest != null)
                return longest;
        }

        if (!string.IsNullOrWhiteSpace(retryAfter) &&
            double.TryParse(retryAfter.Trim(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double retrySeconds))
        {
            return Clamp(retrySeconds);
        }

        return null;
    }
}
