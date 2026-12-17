using System.Globalization;
using NpgsqlTypes;

namespace EazyHost.DbMigrator;

public static class PgValueConverter
{
    public static NpgsqlDbType ResolveNpgsqlDbType(string udtName) => udtName.ToLowerInvariant() switch
    {
        "uuid" => NpgsqlDbType.Uuid,
        "bool" => NpgsqlDbType.Boolean,
        "int2" => NpgsqlDbType.Smallint,
        "int4" => NpgsqlDbType.Integer,
        "int8" => NpgsqlDbType.Bigint,
        "numeric" => NpgsqlDbType.Numeric,
        "float4" => NpgsqlDbType.Real,
        "float8" => NpgsqlDbType.Double,
        "timestamptz" => NpgsqlDbType.TimestampTz,
        "timestamp" => NpgsqlDbType.Timestamp,
        "date" => NpgsqlDbType.Date,
        "time" => NpgsqlDbType.Time,
        "interval" => NpgsqlDbType.Interval,
        "bytea" => NpgsqlDbType.Bytea,
        "json" => NpgsqlDbType.Json,
        "jsonb" => NpgsqlDbType.Jsonb,
        "varchar" => NpgsqlDbType.Varchar,
        "bpchar" => NpgsqlDbType.Char,
        _ => NpgsqlDbType.Text
    };

    public static object? ConvertValue(object? raw, NpgsqlDbType targetType, out bool sanitizedNullByte)
    {
        sanitizedNullByte = false;
        if (raw is null || raw == DBNull.Value)
            return null;

        return targetType switch
        {
            NpgsqlDbType.Uuid => ConvertToGuid(raw),
            NpgsqlDbType.Boolean => ConvertToBool(raw),
            NpgsqlDbType.Smallint => Convert.ToInt16(raw, CultureInfo.InvariantCulture),
            NpgsqlDbType.Integer => Convert.ToInt32(raw, CultureInfo.InvariantCulture),
            NpgsqlDbType.Bigint => Convert.ToInt64(raw, CultureInfo.InvariantCulture),
            NpgsqlDbType.Numeric => Convert.ToDecimal(raw, CultureInfo.InvariantCulture),
            NpgsqlDbType.Real => Convert.ToSingle(raw, CultureInfo.InvariantCulture),
            NpgsqlDbType.Double => Convert.ToDouble(raw, CultureInfo.InvariantCulture),
            NpgsqlDbType.TimestampTz => ConvertToUtcDateTime(raw),
            NpgsqlDbType.Timestamp => ConvertToUnspecifiedDateTime(raw),
            NpgsqlDbType.Date => ConvertToDateOnly(raw),
            NpgsqlDbType.Time => ConvertToTimeOnly(raw),
            NpgsqlDbType.Interval => raw is TimeSpan ts ? ts : TimeSpan.Parse(Convert.ToString(raw, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture),
            NpgsqlDbType.Bytea => raw is byte[] bytes ? bytes : throw new InvalidCastException($"Cannot convert {raw.GetType().Name} to bytea."),
            _ => SanitizeText(Convert.ToString(raw, CultureInfo.InvariantCulture)!, out sanitizedNullByte)
        };
    }

    private static Guid ConvertToGuid(object raw) => raw switch
    {
        Guid g => g,
        string s => Guid.Parse(s),
        byte[] b when b.Length == 16 => new Guid(b),
        _ => Guid.Parse(Convert.ToString(raw, CultureInfo.InvariantCulture)!)
    };

    private static bool ConvertToBool(object raw) => raw switch
    {
        bool b => b,
        sbyte sb => sb != 0,
        byte b => b != 0,
        short s => s != 0,
        int i => i != 0,
        long l => l != 0,
        ulong ul => ul != 0,
        decimal d => d != 0,
        string s => s is "1" or "true" or "True" or "TRUE",
        _ => Convert.ToBoolean(raw, CultureInfo.InvariantCulture)
    };

    private static DateTime ConvertToUtcDateTime(object raw) => raw switch
    {
        DateTime dt => dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
        },
        DateTimeOffset dto => dto.UtcDateTime,
        string s => DateTime.SpecifyKind(DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal), DateTimeKind.Utc),
        _ => DateTime.SpecifyKind(Convert.ToDateTime(raw, CultureInfo.InvariantCulture), DateTimeKind.Utc)
    };

    private static DateTime ConvertToUnspecifiedDateTime(object raw) => raw switch
    {
        DateTime dt => DateTime.SpecifyKind(dt, DateTimeKind.Unspecified),
        DateTimeOffset dto => DateTime.SpecifyKind(dto.UtcDateTime, DateTimeKind.Unspecified),
        string s => DateTime.SpecifyKind(DateTime.Parse(s, CultureInfo.InvariantCulture), DateTimeKind.Unspecified),
        _ => DateTime.SpecifyKind(Convert.ToDateTime(raw, CultureInfo.InvariantCulture), DateTimeKind.Unspecified)
    };

    private static DateOnly ConvertToDateOnly(object raw) => raw switch
    {
        DateOnly d => d,
        DateTime dt => DateOnly.FromDateTime(dt),
        string s => DateOnly.Parse(s, CultureInfo.InvariantCulture),
        _ => DateOnly.FromDateTime(Convert.ToDateTime(raw, CultureInfo.InvariantCulture))
    };

    private static TimeOnly ConvertToTimeOnly(object raw) => raw switch
    {
        TimeOnly t => t,
        TimeSpan ts => TimeOnly.FromTimeSpan(ts),
        DateTime dt => TimeOnly.FromDateTime(dt),
        string s => TimeOnly.Parse(s, CultureInfo.InvariantCulture),
        _ => TimeOnly.FromDateTime(Convert.ToDateTime(raw, CultureInfo.InvariantCulture))
    };

    private static string SanitizeText(string text, out bool sanitizedNullByte)
    {
        if (text.IndexOf('\0') >= 0)
        {
            sanitizedNullByte = true;
            return text.Replace("\0", string.Empty);
        }

        sanitizedNullByte = false;
        return text;
    }
}
