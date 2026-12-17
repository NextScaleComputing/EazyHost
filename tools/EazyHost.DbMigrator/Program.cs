using EazyHost.DbMigrator;

if (!MigratorOptions.TryParse(args, out var options, out var error))
{
    if (!string.IsNullOrWhiteSpace(error))
        Console.Error.WriteLine($"Error: {error}\n");

    PrintUsage();
    return string.IsNullOrWhiteSpace(error) ? 0 : 2;
}

try
{
    var migrator = new MariaDbToPostgresMigrator();
    return await migrator.RunAsync(options!);
}
catch (Exception ex)
{
    Console.Error.WriteLine($"\nFATAL: {ex.Message}");
    return 1;
}

static void PrintUsage()
{
    Console.WriteLine("""
        EazyHost MariaDB -> PostgreSQL Data Transfer Tool

        Usage:
          dotnet run --project tools/EazyHost.DbMigrator -- \
            --source "Server=172.18.0.5;Port=3306;Database=EazyHost;User=root;Password=...;" \
            --target "Host=127.0.0.1;Port=5432;Database=eazyhost;Username=eazyhost;Password=...;" \
            [--truncate] [--verify-only]

        Options:
          -s, --source <conn>   Source MariaDB connection string (or env SOURCE_CONNECTION)
          -t, --target <conn>   Target PostgreSQL connection string (or env TARGET_CONNECTION)
              --truncate        Truncate target PostgreSQL tables before copying (repeatable dry-runs / cutover)
              --verify-only     Skip copying and run row-count + financial sum verification only
          -h, --help            Show this help
        """);
}
