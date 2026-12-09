using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace ZeepSDK.Crashlytics.Sentry;

internal sealed class SentryReporterOptions
{
    public SentryDsn Dsn { get; set; }
    public ISentryTransport Transport { get; set; }

    /// <summary>
    /// Checked when an event or breadcrumb is captured and again right before sending.
    /// </summary>
    public Func<bool> HasConsent { get; set; }

    public string Release { get; set; }
    public string Environment { get; set; } = "production";
    public string SdkName { get; set; } = "zeepsdk";
    public string SdkVersion { get; set; }
    public int MaxBreadcrumbs { get; set; } = BreadcrumbBuffer.DefaultCapacity;
    public int MaxEventsPerSession { get; set; } = 50;
    public int MaxQueuedEvents { get; set; } = 20;

    /// <summary>Identical events within this window are sent once.</summary>
    public TimeSpan DuplicateWindow { get; set; } = TimeSpan.FromSeconds(5);

    public TimeSpan InitialBackoff { get; set; } = TimeSpan.FromSeconds(30);
    public TimeSpan MaxBackoff { get; set; } = TimeSpan.FromMinutes(15);
    public TimeSpan DefaultRateLimit { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>When false, no background thread is started and <see cref="SentryReporter.ProcessPending"/> sends.</summary>
    public bool StartWorker { get; set; } = true;

    public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;
    public Func<string> EventIdFactory { get; set; } = () => Guid.NewGuid().ToString("N");
    public Action<string> LogWarning { get; set; }

    /// <summary>One line per report sent, so players' logs show whether reporting works.</summary>
    public Action<string> LogInfo { get; set; }

    /// <summary>Why a report was not queued or sent; noisy, so meant for debug logging.</summary>
    public Action<string> LogDebug { get; set; }
}

/// <summary>
/// Captures events and breadcrumbs and sends them to a Sentry-protocol server on a background thread.
/// Never throws to callers. Nothing is captured, queued or sent without consent.
/// </summary>
internal sealed class SentryReporter : IDisposable
{
    private readonly SentryReporterOptions _options;
    private readonly BreadcrumbBuffer _breadcrumbs;
    private readonly object _queueLock = new();
    private readonly Queue<SentryEvent> _queue = new();
    private readonly object _scopeLock = new();
    private readonly Dictionary<string, DateTimeOffset> _recentFingerprints = new();
    private readonly List<Action<SentryEvent>> _enrichers = new();
    private readonly Thread _worker;

    private SentryUser _user;
    private Dictionary<string, string> _tags = new();
    private Dictionary<string, Dictionary<string, object>> _contexts = new();
    private int _eventsThisSession;
    private int _inFlight;
    private int _consecutiveFailures;
    // Only touched by the sending thread (the worker, or the ProcessPending caller).
    private DateTimeOffset _sendingBlockedUntil = DateTimeOffset.MinValue;
    private volatile bool _disposed;

    public SentryReporter(SentryReporterOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (_options.Dsn == null)
            throw new ArgumentException("A DSN is required", nameof(options));
        if (_options.Transport == null)
            throw new ArgumentException("A transport is required", nameof(options));
        if (_options.HasConsent == null)
            throw new ArgumentException("A consent check is required", nameof(options));

        _breadcrumbs = new BreadcrumbBuffer(_options.MaxBreadcrumbs);

        if (_options.StartWorker)
        {
            _worker = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "ZeepSDK crash reporter",
            };
            _worker.Start();
        }
    }

    public int BreadcrumbCount => _breadcrumbs.Count;

    public int QueuedCount
    {
        get
        {
            lock (_queueLock)
                return _queue.Count;
        }
    }

    public void SetUser(SentryUser user)
    {
        lock (_scopeLock)
            _user = user;
    }

    public void SetTag(string key, string value)
    {
        if (string.IsNullOrEmpty(key))
            return;

        lock (_scopeLock)
        {
            Dictionary<string, string> copy = new(_tags);
            if (value == null)
                copy.Remove(key);
            else
                copy[key] = value;
            _tags = copy;
        }
    }

    public void SetContext(string key, Dictionary<string, object> value)
    {
        if (string.IsNullOrEmpty(key))
            return;

        lock (_scopeLock)
        {
            Dictionary<string, Dictionary<string, object>> copy = new(_contexts);
            if (value == null)
                copy.Remove(key);
            else
                copy[key] = new Dictionary<string, object>(value);
            _contexts = copy;
        }
    }

    /// <summary>
    /// Adds a step that runs on the background thread before an event is sent. Exceptions are swallowed.
    /// </summary>
    public void AddEnricher(Action<SentryEvent> enricher)
    {
        if (enricher == null)
            return;

        lock (_scopeLock)
            _enrichers.Add(enricher);
    }

    public void AddBreadcrumb(
        string message,
        string category,
        string type = "default",
        string level = SentryLevel.Info,
        IDictionary<string, object> data = null)
    {
        try
        {
            if (_disposed || !HasConsent())
                return;

            _breadcrumbs.Add(new SentryBreadcrumb
            {
                Timestamp = _options.Clock(),
                Message = SentryExceptionFactory.Truncate(message),
                Category = category,
                Type = type,
                Level = level,
                Data = SanitizeData(data),
            });
        }
        catch (Exception e)
        {
            Warn($"Failed to record breadcrumb: {e.Message}");
        }
    }

    /// <summary>
    /// Captures an exception. Returns true when an event was queued.
    /// </summary>
    public bool CaptureException(Exception exception, bool handled, string mechanism, string level = SentryLevel.Error)
    {
        try
        {
            if (exception == null || _disposed || !HasConsent())
                return false;

            StackFrame[] fallback = null;
            if (string.IsNullOrEmpty(exception.StackTrace))
                fallback = new StackTrace(1, true).GetFrames();

            List<SentryException> values = SentryExceptionFactory.FromException(
                exception,
                new SentryMechanism { Type = mechanism, Handled = handled },
                fallback);

            return Capture(values, level);
        }
        catch (Exception e)
        {
            Warn($"Failed to capture exception: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Captures an exception reported through Unity's log. Returns true when an event was queued.
    /// </summary>
    public bool CaptureUnityException(string condition, string stackTrace, bool handled, string mechanism)
    {
        try
        {
            if (_disposed || !HasConsent())
                return false;

            SentryException value = SentryExceptionFactory.FromUnityLog(
                condition,
                stackTrace,
                new SentryMechanism { Type = mechanism, Handled = handled });

            return Capture([value], SentryLevel.Error);
        }
        catch (Exception e)
        {
            Warn($"Failed to capture Unity exception: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Drops queued events and breadcrumbs, used when consent is revoked.
    /// </summary>
    public void ClearPending()
    {
        lock (_queueLock)
        {
            _queue.Clear();
            Monitor.PulseAll(_queueLock);
        }

        _breadcrumbs.Clear();
    }

    /// <summary>
    /// Waits until the queue is empty or the timeout elapses. Returns true if everything was handled.
    /// </summary>
    public bool Flush(TimeSpan timeout)
    {
        if (_worker == null)
        {
            ProcessPending();

            // Events stay queued while sending is paused, so this flush did not finish them all.
            return QueuedCount == 0;
        }

        Stopwatch stopwatch = Stopwatch.StartNew();
        lock (_queueLock)
        {
            while (_queue.Count > 0 || _inFlight > 0)
            {
                TimeSpan remaining = timeout - stopwatch.Elapsed;
                if (remaining <= TimeSpan.Zero)
                    return false;

                Monitor.Wait(_queueLock, remaining);
            }
        }

        return true;
    }

    /// <summary>
    /// Sends every queued event on the calling thread. Only used when no worker thread was started.
    /// Events stay queued while sending is paused by a rate limit or backoff.
    /// </summary>
    public int ProcessPending()
    {
        int processed = 0;
        while (!IsSendingBlocked(out _) && TryDequeue(out SentryEvent sentryEvent))
        {
            try
            {
                SendOne(sentryEvent);
                processed++;
            }
            catch (Exception e)
            {
                Warn($"Crash reporter failed: {e.Message}");
            }
            finally
            {
                lock (_queueLock)
                {
                    _inFlight--;
                    Monitor.PulseAll(_queueLock);
                }
            }
        }

        return processed;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        lock (_queueLock)
        {
            _queue.Clear();
            Monitor.PulseAll(_queueLock);
        }

        _breadcrumbs.Clear();
    }

    private bool Capture(List<SentryException> values, string level)
    {
        if (values == null || values.Count == 0)
            return false;

        DateTimeOffset now = _options.Clock();
        string fingerprint = Fingerprint(values);
        string summary = Summarize(values);

        Dictionary<string, string> tags;
        Dictionary<string, Dictionary<string, object>> contexts;
        SentryUser user;
        lock (_scopeLock)
        {
            tags = new Dictionary<string, string>(_tags);
            contexts = _contexts.ToDictionary(x => x.Key, x => new Dictionary<string, object>(x.Value));
            user = _user;
        }

        List<SentryBreadcrumb> breadcrumbs = _breadcrumbs.Snapshot();

        SentryEvent sentryEvent = new()
        {
            EventId = _options.EventIdFactory(),
            Timestamp = now,
            Level = level,
            Release = _options.Release,
            Environment = _options.Environment,
            Exception = new SentryExceptionList { Values = values },
            Breadcrumbs = breadcrumbs.Count > 0 ? new SentryBreadcrumbList { Values = breadcrumbs } : null,
            User = user,
            Tags = tags,
            Contexts = contexts,
            Sdk = new SentrySdkInfo { Name = _options.SdkName, Version = _options.SdkVersion },
        };

        lock (_queueLock)
        {
            // Checked under the queue lock so events rejected for a full queue do not use up the limits.
            if (_disposed)
                return false;

            if (_queue.Count >= _options.MaxQueuedEvents)
            {
                Debug($"Dropped crash report ({summary}): queue full");
                return false;
            }

            if (!PassesLimits(fingerprint, now))
            {
                Debug($"Dropped crash report ({summary}): duplicate within {_options.DuplicateWindow.TotalSeconds:0}s or session limit reached");
                return false;
            }

            Debug($"Queued crash report {sentryEvent.EventId} ({summary})");
            _queue.Enqueue(sentryEvent);
            Monitor.PulseAll(_queueLock);
        }

        return true;
    }

    private bool PassesLimits(string fingerprint, DateTimeOffset now)
    {
        lock (_scopeLock)
        {
            if (_eventsThisSession >= _options.MaxEventsPerSession)
                return false;

            if (_recentFingerprints.TryGetValue(fingerprint, out DateTimeOffset last) &&
                now - last < _options.DuplicateWindow)
                return false;

            if (_recentFingerprints.Count > 256)
            {
                foreach (string stale in _recentFingerprints
                             .Where(x => now - x.Value >= _options.DuplicateWindow)
                             .Select(x => x.Key)
                             .ToList())
                {
                    _recentFingerprints.Remove(stale);
                }
            }

            _recentFingerprints[fingerprint] = now;
            _eventsThisSession++;
            return true;
        }
    }

    private static string Fingerprint(List<SentryException> values)
    {
        // Every exception in the chain counts, so different root causes from one throw site stay distinct.
        return string.Join("\n", values.Select(value =>
        {
            SentryStackFrame top = value.StackTrace?.Frames.LastOrDefault();
            return $"{value.Module}.{value.Type}|{value.Value}|{top?.Module}.{top?.Function}";
        }));
    }

    private void WorkerLoop()
    {
        while (!_disposed)
        {
            SentryEvent sentryEvent;
            lock (_queueLock)
            {
                // Leave events queued (bounded by MaxQueuedEvents) while a rate limit or backoff is active,
                // instead of taking and discarding them. Dispose and ClearPending pulse to end the wait.
                while (!_disposed)
                {
                    if (_queue.Count == 0)
                        Monitor.Wait(_queueLock);
                    else if (IsSendingBlocked(out TimeSpan remaining))
                        Monitor.Wait(_queueLock, remaining);
                    else
                        break;
                }

                if (_disposed)
                    return;

                sentryEvent = _queue.Dequeue();
                _inFlight++;
            }

            try
            {
                SendOne(sentryEvent);
            }
            catch (Exception e)
            {
                Warn($"Crash reporter worker failed: {e.Message}");
            }
            finally
            {
                lock (_queueLock)
                {
                    _inFlight--;
                    Monitor.PulseAll(_queueLock);
                }
            }
        }
    }

    private bool IsSendingBlocked(out TimeSpan remaining)
    {
        remaining = _sendingBlockedUntil - _options.Clock();
        if (remaining <= TimeSpan.Zero)
            return false;

        // Cap each wait so the loop re-checks regularly; Monitor.Wait also rejects huge timeouts.
        if (remaining > TimeSpan.FromMinutes(1))
            remaining = TimeSpan.FromMinutes(1);
        return true;
    }

    private bool TryDequeue(out SentryEvent sentryEvent)
    {
        lock (_queueLock)
        {
            if (_queue.Count == 0)
            {
                sentryEvent = null;
                return false;
            }

            sentryEvent = _queue.Dequeue();
            _inFlight++;
            return true;
        }
    }

    private void SendOne(SentryEvent sentryEvent)
    {
        if (_disposed || !HasConsent())
        {
            Debug($"Dropped crash report {sentryEvent.EventId}: reporter stopped or consent withdrawn");
            return;
        }

        DateTimeOffset now = _options.Clock();

        List<Action<SentryEvent>> enrichers;
        lock (_scopeLock)
            enrichers = new List<Action<SentryEvent>>(_enrichers);

        foreach (Action<SentryEvent> enricher in enrichers)
        {
            try
            {
                enricher(sentryEvent);
            }
            catch (Exception e)
            {
                Warn($"Crash report enrichment failed: {e.Message}");
            }
        }

        byte[] envelope = SentryEnvelope.Serialize(sentryEvent, _options.Dsn, now);

        // Consent can be revoked while enrichment runs; check once more right before the network call.
        if (_disposed || !HasConsent())
            return;

        SentryTransportResult result;
        Debug($"Sending crash report {sentryEvent.EventId} ({envelope.Length} bytes) to {_options.Dsn.EnvelopeUri.Host}");
        try
        {
            result = _options.Transport.Send(_options.Dsn, envelope);
        }
        catch (Exception e)
        {
            Warn($"Failed to send crash report: {e.Message}");
            RegisterFailure(null);
            return;
        }

        if (result.IsSuccess)
        {
            Info($"Crash report {sentryEvent.EventId} sent (HTTP {result.StatusCode})");
            _consecutiveFailures = 0;
            if (result.RetryAfter.HasValue)
                _sendingBlockedUntil = _options.Clock() + result.RetryAfter.Value;
            return;
        }

        Warn($"Crash report rejected with HTTP {result.StatusCode}");
        if (result.StatusCode == 429)
        {
            _sendingBlockedUntil = _options.Clock() + (result.RetryAfter ?? _options.DefaultRateLimit);
            return;
        }

        if (result.RetryAfter.HasValue)
        {
            _sendingBlockedUntil = _options.Clock() + result.RetryAfter.Value;
            return;
        }

        // A malformed event (400, 413, ...) is dropped without slowing down later ones; auth problems,
        // server errors and network failures back off exponentially.
        bool isClientError = result.StatusCode >= 400 && result.StatusCode < 500 &&
                             result.StatusCode != 401 && result.StatusCode != 403;
        if (!isClientError)
            RegisterFailure(result.StatusCode);
    }

    private void RegisterFailure(int? statusCode)
    {
        _consecutiveFailures++;
        double factor = Math.Pow(2, Math.Min(_consecutiveFailures - 1, 16));
        TimeSpan backoff = TimeSpan.FromTicks((long)Math.Min(
            _options.InitialBackoff.Ticks * factor,
            _options.MaxBackoff.Ticks));
        _sendingBlockedUntil = _options.Clock() + backoff;
    }

    private bool HasConsent()
    {
        try
        {
            return _options.HasConsent();
        }
        catch
        {
            return false;
        }
    }

    private static string Summarize(List<SentryException> values)
    {
        SentryException outermost = values[values.Count - 1];
        return $"{outermost.Type}: {outermost.Value}";
    }

    private void Info(string message)
    {
        try
        {
            _options.LogInfo?.Invoke(message);
        }
        catch
        {
            // Logging must never break the caller.
        }
    }

    private void Debug(string message)
    {
        try
        {
            _options.LogDebug?.Invoke(message);
        }
        catch
        {
            // Logging must never break the caller.
        }
    }

    private void Warn(string message)
    {
        try
        {
            _options.LogWarning?.Invoke(message);
        }
        catch
        {
            // Logging must never break the caller.
        }
    }

    private static Dictionary<string, object> SanitizeData(IDictionary<string, object> data)
    {
        if (data == null || data.Count == 0)
            return null;

        Dictionary<string, object> result = new();
        foreach (KeyValuePair<string, object> pair in data)
        {
            if (pair.Key == null)
                continue;

            result[pair.Key] = IsRedactedKey(pair.Key) ? RedactedValue : SanitizeValue(pair.Value);
        }

        return result;
    }

    internal const string RedactedValue = "[REDACTED]";

    /// <summary>
    /// Keys whose values are never sent, matching Bugsnag's default redaction of "password".
    /// </summary>
    internal static bool IsRedactedKey(string key)
    {
        return key.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>
    /// Keeps JSON primitives and turns everything else into a string on the calling thread, so the
    /// background serializer never touches arbitrary (possibly Unity) objects.
    /// </summary>
    internal static object SanitizeValue(object value)
    {
        switch (value)
        {
            case null:
                return null;
            case string s:
                return SentryExceptionFactory.Truncate(s);
            case bool:
            case byte:
            case sbyte:
            case short:
            case ushort:
            case int:
            case uint:
            case long:
            case ulong:
            case float:
            case double:
            case decimal:
                return value;
            default:
                try
                {
                    return SentryExceptionFactory.Truncate(value.ToString());
                }
                catch
                {
                    return value.GetType().FullName;
                }
        }
    }
}
