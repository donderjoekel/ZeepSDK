using System;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace ZeepSDK.Crashlytics.Sentry;

/// <summary>
/// Serializes events into the Sentry envelope format:
/// an envelope header line, an item header line and the event payload line.
/// </summary>
internal static class SentryEnvelope
{
    public const string ContentType = "application/x-sentry-envelope";

    // A private serializer so global JsonConvert.DefaultSettings set by other mods cannot change the payload.
    private static readonly JsonSerializer Serializer = JsonSerializer.Create(new JsonSerializerSettings
    {
        ContractResolver = new DefaultContractResolver(),
        NullValueHandling = NullValueHandling.Ignore,
        DateFormatHandling = DateFormatHandling.IsoDateFormat,
        DateTimeZoneHandling = DateTimeZoneHandling.Utc,
        DateFormatString = "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'",
        Formatting = Formatting.None,
        ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
        Culture = CultureInfo.InvariantCulture,
        Converters = { new UtcDateTimeOffsetConverter() },
    });

    public static byte[] Serialize(SentryEvent sentryEvent, SentryDsn dsn, DateTimeOffset sentAt)
    {
        return Encoding.UTF8.GetBytes(SerializeToString(sentryEvent, dsn, sentAt));
    }

    public static string SerializeToString(SentryEvent sentryEvent, SentryDsn dsn, DateTimeOffset sentAt)
    {
        if (sentryEvent == null)
            throw new ArgumentNullException(nameof(sentryEvent));

        string payload = ToJson(sentryEvent);

        JObject envelopeHeader = new()
        {
            ["event_id"] = sentryEvent.EventId,
            ["sent_at"] = FormatTimestamp(sentAt),
        };

        if (dsn != null)
            envelopeHeader["dsn"] = dsn.Original;

        JObject itemHeader = new()
        {
            ["type"] = "event",
            ["content_type"] = "application/json",
            ["length"] = Encoding.UTF8.GetByteCount(payload),
        };

        StringBuilder builder = new();
        builder.Append(envelopeHeader.ToString(Formatting.None)).Append('\n');
        builder.Append(itemHeader.ToString(Formatting.None)).Append('\n');
        builder.Append(payload).Append('\n');
        return builder.ToString();
    }

    public static string ToJson(object value)
    {
        using StringWriter writer = new(CultureInfo.InvariantCulture);
        Serializer.Serialize(writer, value);
        return writer.ToString();
    }

    private static string FormatTimestamp(DateTimeOffset value)
    {
        return value.UtcDateTime.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'", CultureInfo.InvariantCulture);
    }

    private sealed class UtcDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
    {
        public override void WriteJson(JsonWriter writer, DateTimeOffset value, JsonSerializer serializer)
        {
            writer.WriteValue(FormatTimestamp(value));
        }

        public override DateTimeOffset ReadJson(
            JsonReader reader,
            Type objectType,
            DateTimeOffset existingValue,
            bool hasExistingValue,
            JsonSerializer serializer)
        {
            throw new NotSupportedException();
        }

        public override bool CanRead => false;
    }
}
