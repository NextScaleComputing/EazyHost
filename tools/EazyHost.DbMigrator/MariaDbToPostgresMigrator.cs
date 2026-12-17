using System.Diagnostics;
using MySqlConnector;
using Npgsql;
using NpgsqlTypes;

namespace EazyHost.DbMigrator;

public sealed class MariaDbToPostgresMigrator
{
    private const string MigrationsHistoryTable = "__EFMigrationsHistory";

    private sealed record PgColumnInfo(string Name, string UdtName, NpgsqlDbType DbType, bool IsIdentityOrSerial);
    private sealed record TableMapping(string PgTable, string MariaTable, IReadOnlyList<(PgColumnInfo PgColumn, string MariaColumn)> Columns);

    public async Task<int> RunAsync(MigratorOptions options, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();

        await using var maria = new MySqlConnection(options.SourceConnection);
        await using var pg = new NpgsqlConnection(options.TargetConnection);

        Console.WriteLine("Connecting to source (MariaDB) and target (PostgreSQL)...");
        await maria.OpenAsync(ct);
        await pg.OpenAsync(ct);

        Console.WriteLine($"  MariaDB    : {maria.Database} ({maria.ServerVersion})");
        Console.WriteLine($"  PostgreSQL : {pg.Database} ({pg.PostgreSqlVersion})");
        Console.WriteLine();

        var pgTables = await GetPostgresTablesAsync(pg, ct);
        if (pgTables.Count == 0)
        {
            Console.Error.WriteLine("ERROR: No application tables found in PostgreSQL 'public' schema.");
            Console.Error.WriteLine("       Apply your EF Core PostgreSQL migration first before running the data transfer.");
            return 1;
        }

        var mariaTables = await GetMariaTablesAsync(maria, ct);
        var foreignKeys = await GetPostgresForeignKeysAsync(pg, ct);
        var orderedPgTables = TableDependencySorter.SortParentsFirst(pgTables, foreignKeys);

        var mappings = await BuildTableMappingsAsync(maria, pg, orderedPgTables, mariaTables, ct);

        if (!options.VerifyOnly)
        {
            await EnsureTargetReadyAsync(pg, mappings, options.TruncateTarget, ct);
            await CopyAllTablesAsync(maria, pg, mappings, options.TruncateTarget, ct);
            await ResetAllSequencesAsync(pg, mappings, ct);
        }

        Console.WriteLine();
        Console.WriteLine("=== Verification Pass ===");
        var ok = await VerifyAllAsync(maria, pg, mappings, ct);

        sw.Stop();
        Console.WriteLine();
        Console.WriteLine(ok
            ? $"SUCCESS: All checks passed in {sw.Elapsed.TotalSeconds:F1}s."
            : $"FAILED: One or more verification checks failed after {sw.Elapsed.TotalSeconds:F1}s.");

        return ok ? 0 : 1;
    }

    private static async Task<List<string>> GetPostgresTablesAsync(NpgsqlConnection pg, CancellationToken ct)
    {
        const string sql = """
            SELECT table_name
            FROM information_schema.tables
            WHERE table_schema = 'public'
              AND table_type = 'BASE TABLE'
              AND table_name <> @migrationsTable
            ORDER BY table_name;
            """;

        await using var cmd = new NpgsqlCommand(sql, pg);
        cmd.Parameters.AddWithValue("migrationsTable", MigrationsHistoryTable);
        await using var reader = await cmd.ExecuteReaderAsync(ct);

        var tables = new List<string>();
        while (await reader.ReadAsync(ct))
            tables.Add(reader.GetString(0));
        return tables;
    }

    private static async Task<Dictionary<string, string>> GetMariaTablesAsync(MySqlConnection maria, CancellationToken ct)
    {
        const string sql = """
            SELECT TABLE_NAME
            FROM information_schema.TABLES
            WHERE TABLE_SCHEMA = DATABASE()
              AND TABLE_TYPE = 'BASE TABLE';
            """;

        await using var cmd = new MySqlCommand(sql, maria);
        await using var reader = await cmd.ExecuteReaderAsync(ct);

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (await reader.ReadAsync(ct))
        {
            var name = reader.GetString(0);
            map[name] = name;
        }
        return map;
    }

    private static async Task<List<(string ChildTable, string ParentTable)>> GetPostgresForeignKeysAsync(NpgsqlConnection pg, CancellationToken ct)
    {
        const string sql = """
            SELECT
                tc.table_name AS child_table,
                ccu.table_name AS parent_table
            FROM information_schema.table_constraints AS tc
            JOIN information_schema.constraint_column_usage AS ccu
              ON ccu.constraint_name = tc.constraint_name
             AND ccu.table_schema = tc.table_schema
            WHERE tc.constraint_type = 'FOREIGN KEY'
              AND tc.table_schema = 'public';
            """;

        await using var cmd = new NpgsqlCommand(sql, pg);
        await using var reader = await cmd.ExecuteReaderAsync(ct);

        var fks = new List<(string, string)>();
        while (await reader.ReadAsync(ct))
            fks.Add((reader.GetString(0), reader.GetString(1)));
        return fks;
    }

    private static async Task<List<TableMapping>> BuildTableMappingsAsync(
        MySqlConnection maria,
        NpgsqlConnection pg,
        IReadOnlyList<string> orderedPgTables,
        Dictionary<string, string> mariaTables,
        CancellationToken ct)
    {
        var mappings = new List<TableMapping>();

        foreach (var pgTable in orderedPgTables)
        {
            if (!mariaTables.TryGetValue(pgTable, out var mariaTable))
            {
                Console.WriteLine($"  [WARN] Target table '{pgTable}' not found in MariaDB — skipping.");
                continue;
            }

            var pgCols = await GetPostgresColumnsAsync(pg, pgTable, ct);
            var mariaCols = await GetMariaColumnsAsync(maria, mariaTable, ct);

            var pairs = new List<(PgColumnInfo, string)>();
            foreach (var pgCol in pgCols)
            {
                if (!mariaCols.TryGetValue(pgCol.Name, out var mariaCol))
                    throw new InvalidOperationException($"Column '{pgTable}.{pgCol.Name}' exists in PostgreSQL but was not found in MariaDB table '{mariaTable}'.");

                pairs.Add((pgCol, mariaCol));
            }

            mappings.Add(new TableMapping(pgTable, mariaTable, pairs));
        }

        var mappedMaria = new HashSet<string>(mappings.Select(m => m.MariaTable), StringComparer.OrdinalIgnoreCase);
        foreach (var extra in mariaTables.Values.Where(t => !string.Equals(t, MigrationsHistoryTable, StringComparison.OrdinalIgnoreCase) && !mappedMaria.Contains(t)))
            Console.WriteLine($"  [WARN] Extra MariaDB table '{extra}' does not exist in PostgreSQL — not copied.");

        return mappings;
    }

    private static async Task<List<PgColumnInfo>> GetPostgresColumnsAsync(NpgsqlConnection pg, string tableName, CancellationToken ct)
    {
        const string sql = """
            SELECT
                column_name,
                udt_name,
                (is_identity = 'YES' OR COALESCE(column_default, '') LIKE 'nextval(%') AS is_seq
            FROM information_schema.columns
            WHERE table_schema = 'public'
              AND table_name = @table
            ORDER BY ordinal_position;
            """;

        await using var cmd = new NpgsqlCommand(sql, pg);
        cmd.Parameters.AddWithValue("table", tableName);
        await using var reader = await cmd.ExecuteReaderAsync(ct);

        var cols = new List<PgColumnInfo>();
        while (await reader.ReadAsync(ct))
        {
            var name = reader.GetString(0);
            var udt = reader.GetString(1);
            var isSeq = reader.GetBoolean(2);
            cols.Add(new PgColumnInfo(name, udt, PgValueConverter.ResolveNpgsqlDbType(udt), isSeq));
        }
        return cols;
    }

    private static async Task<Dictionary<string, string>> GetMariaColumnsAsync(MySqlConnection maria, string tableName, CancellationToken ct)
    {
        const string sql = """
            SELECT COLUMN_NAME
            FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE()
              AND TABLE_NAME = @table
            ORDER BY ORDINAL_POSITION;
            """;

        await using var cmd = new MySqlCommand(sql, maria);
        cmd.Parameters.AddWithValue("@table", tableName);
        await using var reader = await cmd.ExecuteReaderAsync(ct);

        var cols = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (await reader.ReadAsync(ct))
        {
            var name = reader.GetString(0);
            cols[name] = name;
        }
        return cols;
    }

    private static async Task EnsureTargetReadyAsync(NpgsqlConnection pg, List<TableMapping> mappings, bool truncateTarget, CancellationToken ct)
    {
        if (truncateTarget)
            return;

        foreach (var map in mappings)
        {
            var count = await GetPostgresCountAsync(pg, map.PgTable, ct);
            if (count > 0)
            {
                throw new InvalidOperationException(
                    $"Target PostgreSQL table '{map.PgTable}' already contains {count} row(s). " +
                    "Re-run with --truncate to clear target tables before transferring, or --verify-only to compare.");
            }
        }
    }

    private static async Task CopyAllTablesAsync(
        MySqlConnection maria,
        NpgsqlConnection pg,
        List<TableMapping> mappings,
        bool truncateTarget,
        CancellationToken ct)
    {
        Console.WriteLine($"=== Copying {mappings.Count} tables ===");

        await using var tx = await pg.BeginTransactionAsync(ct);

        if (truncateTarget && mappings.Count > 0)
        {
            var tableList = string.Join(", ", mappings.Select(m => $"\"public\".\"{QuotePg(m.PgTable)}\""));
            Console.WriteLine("Truncating target PostgreSQL tables (RESTART IDENTITY CASCADE)...");
            await using var truncCmd = new NpgsqlCommand($"TRUNCATE TABLE {tableList} RESTART IDENTITY CASCADE;", pg, tx);
            await truncCmd.ExecuteNonQueryAsync(ct);
        }

        // Disable FK triggers inside this transaction if permitted (superuser); otherwise FK-sorted order handles it.
        var replicaMode = await TryEnableReplicaRoleAsync(pg, tx, ct);
        Console.WriteLine(replicaMode
            ? "  FK mode: session_replication_role = 'replica' (transaction-scoped)"
            : "  FK mode: standard (parents-first topological order)");

        foreach (var map in mappings)
        {
            var (rows, sanitizedCount) = await CopySingleTableAsync(maria, pg, map, ct);
            var suffix = sanitizedCount > 0 ? $" (sanitized {sanitizedCount} NUL byte value(s))" : string.Empty;
            Console.WriteLine($"  {map.PgTable,-38} {rows,10:N0} rows{suffix}");
        }

        await tx.CommitAsync(ct);
    }

    private static async Task<bool> TryEnableReplicaRoleAsync(NpgsqlConnection pg, NpgsqlTransaction tx, CancellationToken ct)
    {
        await using var sp = new NpgsqlCommand("SAVEPOINT sp_replica_role;", pg, tx);
        await sp.ExecuteNonQueryAsync(ct);

        try
        {
            await using var cmd = new NpgsqlCommand("SET LOCAL session_replication_role = 'replica';", pg, tx);
            await cmd.ExecuteNonQueryAsync(ct);
            await using var rel = new NpgsqlCommand("RELEASE SAVEPOINT sp_replica_role;", pg, tx);
            await rel.ExecuteNonQueryAsync(ct);
            return true;
        }
        catch (PostgresException)
        {
            await using var rb = new NpgsqlCommand("ROLLBACK TO SAVEPOINT sp_replica_role;", pg, tx);
            await rb.ExecuteNonQueryAsync(ct);
            return false;
        }
    }

    private static async Task<(long Rows, long SanitizedNullBytes)> CopySingleTableAsync(
        MySqlConnection maria,
        NpgsqlConnection pg,
        TableMapping map,
        CancellationToken ct)
    {
        var mariaSelectCols = string.Join(", ", map.Columns.Select(c => $"`{QuoteMaria(c.MariaColumn)}`"));
        var pgCopyCols = string.Join(", ", map.Columns.Select(c => $"\"{QuotePg(c.PgColumn.Name)}\""));

        var selectSql = $"SELECT {mariaSelectCols} FROM `{QuoteMaria(map.MariaTable)}`;";
        var copySql = $"COPY \"public\".\"{QuotePg(map.PgTable)}\" ({pgCopyCols}) FROM STDIN (FORMAT BINARY)";

        await using var selectCmd = new MySqlCommand(selectSql, maria) { CommandTimeout = 0 };
        await using var reader = await selectCmd.ExecuteReaderAsync(ct);

        await using var writer = await pg.BeginBinaryImportAsync(copySql, ct);
        long rowCount = 0;
        long sanitizedCount = 0;

        while (await reader.ReadAsync(ct))
        {
            await writer.StartRowAsync(ct);
            for (var i = 0; i < map.Columns.Count; i++)
            {
                var pgCol = map.Columns[i].PgColumn;
                var raw = reader.IsDBNull(i) ? null : reader.GetValue(i);
                var converted = PgValueConverter.ConvertValue(raw, pgCol.DbType, out var sanitized);
                if (sanitized)
                    sanitizedCount++;

                if (converted is null)
                    await writer.WriteNullAsync(ct);
                else
                    await writer.WriteAsync(converted, pgCol.DbType, ct);
            }
            rowCount++;
        }

        await writer.CompleteAsync(ct);
        return (rowCount, sanitizedCount);
    }

    private static async Task ResetAllSequencesAsync(NpgsqlConnection pg, List<TableMapping> mappings, CancellationToken ct)
    {
        Console.WriteLine();
        Console.WriteLine("=== Resetting PostgreSQL Sequences ===");
        var resetCount = 0;

        foreach (var map in mappings)
        {
            foreach (var (pgCol, _) in map.Columns.Where(c => c.PgColumn.IsIdentityOrSerial))
            {
                var qualifiedTable = $"public.\"{QuotePg(map.PgTable)}\"";
                const string seqLookupSql = "SELECT pg_get_serial_sequence(@tbl, @col);";
                await using var lookupCmd = new NpgsqlCommand(seqLookupSql, pg);
                lookupCmd.Parameters.AddWithValue("tbl", qualifiedTable);
                lookupCmd.Parameters.AddWithValue("col", pgCol.Name);

                var seqObj = await lookupCmd.ExecuteScalarAsync(ct);
                if (seqObj is not string seqName || string.IsNullOrWhiteSpace(seqName))
                    continue;

                var setValSql =
                    $"SELECT setval(@seq, COALESCE((SELECT MAX(\"{QuotePg(pgCol.Name)}\") FROM \"public\".\"{QuotePg(map.PgTable)}\"), 0) + 1, false);";
                await using var setCmd = new NpgsqlCommand(setValSql, pg);
                setCmd.Parameters.AddWithValue("seq", seqName);
                var nextVal = await setCmd.ExecuteScalarAsync(ct);

                Console.WriteLine($"  {map.PgTable}.{pgCol.Name} -> next value = {nextVal}");
                resetCount++;
            }
        }

        if (resetCount == 0)
            Console.WriteLine("  (No serial/identity sequences found.)");
    }

    private static async Task<bool> VerifyAllAsync(
        MySqlConnection maria,
        NpgsqlConnection pg,
        List<TableMapping> mappings,
        CancellationToken ct)
    {
        var allOk = true;

        foreach (var map in mappings)
        {
            var mariaCount = await GetMariaCountAsync(maria, map.MariaTable, ct);
            var pgCount = await GetPostgresCountAsync(pg, map.PgTable, ct);
            var match = mariaCount == pgCount;
            if (!match)
                allOk = false;

            var status = match ? "OK" : "MISMATCH";
            Console.WriteLine($"  [{status,-8}] {map.PgTable,-36} MariaDB={mariaCount,10:N0}  PostgreSQL={pgCount,10:N0}");
        }

        // Financial aggregate sanity checks (when present)
        allOk &= await VerifyDecimalSumIfPresentAsync(maria, pg, mappings, "AspNetUsers", "Balance", ct);
        allOk &= await VerifyDecimalSumIfPresentAsync(maria, pg, mappings, "WalletTransactions", "Amount", ct);
        allOk &= await VerifyDecimalSumIfPresentAsync(maria, pg, mappings, "Orders", "Amount", ct);

        return allOk;
    }

    private static async Task<bool> VerifyDecimalSumIfPresentAsync(
        MySqlConnection maria,
        NpgsqlConnection pg,
        List<TableMapping> mappings,
        string tableName,
        string columnName,
        CancellationToken ct)
    {
        var map = mappings.FirstOrDefault(m => string.Equals(m.PgTable, tableName, StringComparison.OrdinalIgnoreCase));
        if (map is null)
            return true;

        var col = map.Columns.FirstOrDefault(c => string.Equals(c.PgColumn.Name, columnName, StringComparison.OrdinalIgnoreCase));
        if (col.PgColumn is null)
            return true;

        await using var mariaCmd = new MySqlCommand($"SELECT COALESCE(SUM(`{QuoteMaria(col.MariaColumn)}`), 0) FROM `{QuoteMaria(map.MariaTable)}`;", maria);
        var mariaSum = Convert.ToDecimal(await mariaCmd.ExecuteScalarAsync(ct));

        await using var pgCmd = new NpgsqlCommand($"SELECT COALESCE(SUM(\"{QuotePg(col.PgColumn.Name)}\"), 0) FROM \"public\".\"{QuotePg(map.PgTable)}\";", pg);
        var pgSum = Convert.ToDecimal(await pgCmd.ExecuteScalarAsync(ct));

        var match = mariaSum == pgSum;
        var status = match ? "OK" : "MISMATCH";
        Console.WriteLine($"  [{status,-8}] SUM({map.PgTable}.{col.PgColumn.Name}) MariaDB={mariaSum:N2}  PostgreSQL={pgSum:N2}");
        return match;
    }

    private static async Task<long> GetMariaCountAsync(MySqlConnection maria, string table, CancellationToken ct)
    {
        await using var cmd = new MySqlCommand($"SELECT COUNT(*) FROM `{QuoteMaria(table)}`;", maria);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }

    private static async Task<long> GetPostgresCountAsync(NpgsqlConnection pg, string table, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"SELECT COUNT(*) FROM \"public\".\"{QuotePg(table)}\";", pg);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }

    private static string QuotePg(string identifier) => identifier.Replace("\"", "\"\"");
    private static string QuoteMaria(string identifier) => identifier.Replace("`", "``");
}
