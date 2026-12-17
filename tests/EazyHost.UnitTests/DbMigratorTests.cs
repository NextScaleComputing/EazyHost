using EazyHost.DbMigrator;
using NpgsqlTypes;
using Xunit;

namespace EazyHost.UnitTests;

public class DbMigratorTests
{
    [Fact]
    public void PgValueConverter_ConvertsMariaTinyIntAndBitToBool()
    {
        Assert.Equal(true, PgValueConverter.ConvertValue((sbyte)1, NpgsqlDbType.Boolean, out _));
        Assert.Equal(false, PgValueConverter.ConvertValue((sbyte)0, NpgsqlDbType.Boolean, out _));
        Assert.Equal(true, PgValueConverter.ConvertValue((ulong)1, NpgsqlDbType.Boolean, out _));
        Assert.Equal(false, PgValueConverter.ConvertValue((byte)0, NpgsqlDbType.Boolean, out _));
    }

    [Fact]
    public void PgValueConverter_ConvertsChar36AndBytesToGuid()
    {
        var expected = Guid.NewGuid();

        Assert.Equal(expected, PgValueConverter.ConvertValue(expected.ToString(), NpgsqlDbType.Uuid, out _));
        Assert.Equal(expected, PgValueConverter.ConvertValue(expected.ToByteArray(), NpgsqlDbType.Uuid, out _));
        Assert.Equal(expected, PgValueConverter.ConvertValue(expected, NpgsqlDbType.Uuid, out _));
    }

    [Fact]
    public void PgValueConverter_ConvertsUnspecifiedDateTimeToUtcForTimestampTz()
    {
        var unspecified = new DateTime(2026, 12, 16, 10, 30, 0, DateTimeKind.Unspecified);

        var converted = Assert.IsType<DateTime>(
            PgValueConverter.ConvertValue(unspecified, NpgsqlDbType.TimestampTz, out _));

        Assert.Equal(DateTimeKind.Utc, converted.Kind);
        Assert.Equal(unspecified.Ticks, converted.Ticks);
    }

    [Fact]
    public void PgValueConverter_SanitizesNullBytesInText()
    {
        var result = PgValueConverter.ConvertValue("hello\0world\0!", NpgsqlDbType.Text, out var sanitized);

        Assert.True(sanitized);
        Assert.Equal("helloworld!", result);
    }

    [Fact]
    public void PgValueConverter_ReturnsNullForDbNull()
    {
        var result = PgValueConverter.ConvertValue(DBNull.Value, NpgsqlDbType.Text, out var sanitized);

        Assert.Null(result);
        Assert.False(sanitized);
    }

    [Fact]
    public void TableDependencySorter_OrdersParentsBeforeChildrenAndHandlesSelfReference()
    {
        var tables = new[] { "Orders", "VirtualMachines", "AspNetUsers", "Projects" };
        var fks = new[]
        {
            ("VirtualMachines", "AspNetUsers"),
            ("VirtualMachines", "Projects"),
            ("Orders", "VirtualMachines"),
            ("Orders", "AspNetUsers"),
            ("Projects", "AspNetUsers"),
            ("Projects", "Projects") // self-reference should be ignored
        };

        var sorted = TableDependencySorter.SortParentsFirst(tables, fks).ToList();

        Assert.True(sorted.IndexOf("AspNetUsers") < sorted.IndexOf("Projects"));
        Assert.True(sorted.IndexOf("Projects") < sorted.IndexOf("VirtualMachines"));
        Assert.True(sorted.IndexOf("VirtualMachines") < sorted.IndexOf("Orders"));
    }

    [Fact]
    public void TableDependencySorter_HandlesCyclesDeterministically()
    {
        var tables = new[] { "A", "B", "Root" };
        var fks = new[]
        {
            ("A", "B"),
            ("B", "A"),
            ("A", "Root")
        };

        var sorted = TableDependencySorter.SortParentsFirst(tables, fks).ToList();

        Assert.Equal(3, sorted.Count);
        Assert.Equal("Root", sorted[0]);
    }

    [Fact]
    public void MigratorOptions_ParsesValidFlagsAndRejectsConflictingModes()
    {
        var ok = MigratorOptions.TryParse(
            ["--source", "Server=s;", "--target", "Host=t;", "--truncate"],
            out var opts,
            out var err);

        Assert.True(ok);
        Assert.Null(err);
        Assert.NotNull(opts);
        Assert.Equal("Server=s;", opts!.SourceConnection);
        Assert.Equal("Host=t;", opts.TargetConnection);
        Assert.True(opts.TruncateTarget);
        Assert.False(opts.VerifyOnly);

        var conflict = MigratorOptions.TryParse(
            ["--source", "Server=s;", "--target", "Host=t;", "--truncate", "--verify-only"],
            out _,
            out var conflictErr);

        Assert.False(conflict);
        Assert.Contains("--truncate", conflictErr);
    }
}
