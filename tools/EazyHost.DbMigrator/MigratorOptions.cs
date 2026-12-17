namespace EazyHost.DbMigrator;

public sealed record MigratorOptions(
    string SourceConnection,
    string TargetConnection,
    bool TruncateTarget,
    bool VerifyOnly)
{
    public static bool TryParse(string[] args, out MigratorOptions? options, out string? error)
    {
        string? source = Environment.GetEnvironmentVariable("SOURCE_CONNECTION");
        string? target = Environment.GetEnvironmentVariable("TARGET_CONNECTION");
        var truncate = false;
        var verifyOnly = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--source":
                case "-s":
                    if (i + 1 >= args.Length)
                    {
                        options = null;
                        error = "Missing value for --source.";
                        return false;
                    }
                    source = args[++i];
                    break;
                case "--target":
                case "-t":
                    if (i + 1 >= args.Length)
                    {
                        options = null;
                        error = "Missing value for --target.";
                        return false;
                    }
                    target = args[++i];
                    break;
                case "--truncate":
                    truncate = true;
                    break;
                case "--verify-only":
                    verifyOnly = true;
                    break;
                case "--help":
                case "-h":
                    options = null;
                    error = null;
                    return false;
                default:
                    options = null;
                    error = $"Unknown argument: {args[i]}";
                    return false;
            }
        }

        if (string.IsNullOrWhiteSpace(source))
        {
            options = null;
            error = "Source MariaDB connection string is required (--source or SOURCE_CONNECTION).";
            return false;
        }

        if (string.IsNullOrWhiteSpace(target))
        {
            options = null;
            error = "Target PostgreSQL connection string is required (--target or TARGET_CONNECTION).";
            return false;
        }

        if (truncate && verifyOnly)
        {
            options = null;
            error = "--truncate cannot be combined with --verify-only.";
            return false;
        }

        options = new MigratorOptions(source, target, truncate, verifyOnly);
        error = null;
        return true;
    }
}
