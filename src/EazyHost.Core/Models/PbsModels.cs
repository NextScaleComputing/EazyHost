namespace EazyHost.Core.Models;

public class PbsBackupSnapshot
{
    public string Datastore { get; set; } = string.Empty;
    public string BackupType { get; set; } = string.Empty;
    public string BackupId { get; set; } = string.Empty;
    public string? Comment { get; set; }
    public DateTime BackupTimeUtc { get; set; }
    public long SizeBytes { get; set; }
    public string? Owner { get; set; }
    public bool Protected { get; set; }
}
