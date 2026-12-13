using System.Text;

namespace EazyHost.HyperVAgent.Services;

/// <summary>
/// Pure-C# minimal ISO-9660 (Level 1 + Joliet-compatible lowercase/uppercase) builder
/// for Cloud-Init / Cloudbase-Init NoCloud seed ISOs (volume label: CIDATA).
/// Requires zero external tools on Windows Server.
/// </summary>
public static class NoCloudIsoBuilder
{
    private const int SectorSize = 2048;

    public static void BuildSeedIso(string outputIsoPath, string hostname, string ipCidr, string gateway, string rootUser, string? rootPassword, string? sshPublicKey)
    {
        var instanceId = $"eazyhost-{Guid.NewGuid():N}"[..20];
        var metaData = $"instance-id: {instanceId}\nlocal-hostname: {hostname}\n";

        var ud = new StringBuilder();
        ud.AppendLine("#cloud-config");
        ud.AppendLine($"hostname: {hostname}");
        ud.AppendLine("manage_etc_hosts: true");
        ud.AppendLine($"user: {rootUser}");
        if (!string.IsNullOrWhiteSpace(rootPassword))
        {
            ud.AppendLine($"password: \"{rootPassword.Replace("\"", "\\\"")}\"");
            ud.AppendLine("chpasswd: { expire: false }");
            ud.AppendLine("ssh_pwauth: true");
        }
        if (!string.IsNullOrWhiteSpace(sshPublicKey))
        {
            ud.AppendLine("ssh_authorized_keys:");
            ud.AppendLine($"  - {sshPublicKey.Trim()}");
        }

        var net = new StringBuilder();
        net.AppendLine("version: 2");
        net.AppendLine("ethernets:");
        net.AppendLine("  eth0:");
        net.AppendLine("    match:");
        net.AppendLine("      name: \"e*\"");
        if (!string.IsNullOrWhiteSpace(ipCidr) && !ipCidr.Equals("dhcp", StringComparison.OrdinalIgnoreCase))
        {
            net.AppendLine("    dhcp4: false");
            net.AppendLine($"    addresses: [{ipCidr}]");
            if (!string.IsNullOrWhiteSpace(gateway))
                net.AppendLine($"    gateway4: {gateway}");
            net.AppendLine("    nameservers:");
            net.AppendLine("      addresses: [1.1.1.1, 8.8.8.8]");
        }
        else
        {
            net.AppendLine("    dhcp4: true");
        }

        var files = new (string Name, byte[] Data)[]
        {
            ("META-DATA", Encoding.UTF8.GetBytes(metaData)),
            ("USER-DATA", Encoding.UTF8.GetBytes(ud.ToString())),
            ("NETWORK-CONFIG", Encoding.UTF8.GetBytes(net.ToString()))
        };

        WriteIso9660(outputIsoPath, "CIDATA", files);
    }

    private static void WriteIso9660(string path, string volumeId, (string Name, byte[] Data)[] files)
    {
        // Layout:
        // Sectors 0..15  : System Area (zeros)
        // Sector  16     : Primary Volume Descriptor (PVD)
        // Sector  17     : Volume Descriptor Set Terminator
        // Sector  18     : Root Directory Record
        // Sector  19+    : File data sectors
        const int rootDirSector = 18;
        var nextSector = 19;

        var fileLocations = new List<(string Name, int Sector, byte[] Data)>();
        foreach (var f in files)
        {
            var sectorsNeeded = Math.Max(1, (f.Data.Length + SectorSize - 1) / SectorSize);
            fileLocations.Add((f.Name, nextSector, f.Data));
            nextSector += sectorsNeeded;
        }

        var totalSectors = nextSector;
        var rootDirBytes = BuildRootDirectory(rootDirSector, fileLocations);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);

        // 0..15: System area
        fs.Write(new byte[16 * SectorSize]);

        // 16: PVD
        var pvd = new byte[SectorSize];
        pvd[0] = 1; // Primary Volume Descriptor
        Encoding.ASCII.GetBytes("CD001").CopyTo(pvd, 1);
        pvd[6] = 1; // Version
        WriteAsciiPadded(pvd, 8, 32, "EAZYHOST");
        WriteAsciiPadded(pvd, 40, 32, volumeId);
        WriteBothEndian32(pvd, 80, (uint)totalSectors);
        WriteBothEndian16(pvd, 120, 1); // Volume set size
        WriteBothEndian16(pvd, 124, 1); // Volume seq number
        WriteBothEndian16(pvd, 128, SectorSize); // Logical block size

        // Root directory record inside PVD (offset 156, length 34)
        var rootRec = BuildDirEntry("\0", rootDirSector, rootDirBytes.Length, isDir: true);
        rootRec.CopyTo(pvd, 156);
        fs.Write(pvd);

        // 17: Terminator
        var term = new byte[SectorSize];
        term[0] = 255;
        Encoding.ASCII.GetBytes("CD001").CopyTo(term, 1);
        term[6] = 1;
        fs.Write(term);

        // 18: Root Directory
        var dirSector = new byte[SectorSize];
        rootDirBytes.CopyTo(dirSector, 0);
        fs.Write(dirSector);

        // 19+: File contents
        foreach (var f in fileLocations)
        {
            var paddedLen = Math.Max(SectorSize, ((f.Data.Length + SectorSize - 1) / SectorSize) * SectorSize);
            var buf = new byte[paddedLen];
            f.Data.CopyTo(buf, 0);
            fs.Write(buf);
        }
    }

    private static byte[] BuildRootDirectory(int rootSector, List<(string Name, int Sector, byte[] Data)> files)
    {
        using var ms = new MemoryStream();
        ms.Write(BuildDirEntry("\0", rootSector, SectorSize, isDir: true));
        ms.Write(BuildDirEntry("\x01", rootSector, SectorSize, isDir: true));

        foreach (var f in files)
            ms.Write(BuildDirEntry($"{f.Name};1", f.Sector, f.Data.Length, isDir: false));

        return ms.ToArray();
    }

    private static byte[] BuildDirEntry(string name, int sector, int length, bool isDir)
    {
        var nameBytes = Encoding.ASCII.GetBytes(name);
        var recLen = 33 + nameBytes.Length;
        if (recLen % 2 != 0) recLen++;

        var rec = new byte[recLen];
        rec[0] = (byte)recLen;
        WriteBothEndian32(rec, 2, (uint)sector);
        WriteBothEndian32(rec, 10, (uint)length);
        var now = DateTime.UtcNow;
        rec[18] = (byte)(now.Year - 1900);
        rec[19] = (byte)now.Month;
        rec[20] = (byte)now.Day;
        rec[21] = (byte)now.Hour;
        rec[22] = (byte)now.Minute;
        rec[23] = (byte)now.Second;
        rec[25] = isDir ? (byte)0x02 : (byte)0x00;
        WriteBothEndian16(rec, 28, 1); // Volume sequence number
        rec[32] = (byte)nameBytes.Length;
        nameBytes.CopyTo(rec, 33);
        return rec;
    }

    private static void WriteAsciiPadded(byte[] buf, int offset, int len, string text)
    {
        for (var i = 0; i < len; i++) buf[offset + i] = (byte)' ';
        var bytes = Encoding.ASCII.GetBytes(text);
        Array.Copy(bytes, 0, buf, offset, Math.Min(len, bytes.Length));
    }

    private static void WriteBothEndian16(byte[] buf, int offset, ushort val)
    {
        buf[offset] = (byte)(val & 0xFF);
        buf[offset + 1] = (byte)(val >> 8);
        buf[offset + 2] = (byte)(val >> 8);
        buf[offset + 3] = (byte)(val & 0xFF);
    }

    private static void WriteBothEndian32(byte[] buf, int offset, uint val)
    {
        buf[offset] = (byte)(val & 0xFF);
        buf[offset + 1] = (byte)((val >> 8) & 0xFF);
        buf[offset + 2] = (byte)((val >> 16) & 0xFF);
        buf[offset + 3] = (byte)((val >> 24) & 0xFF);
        buf[offset + 4] = (byte)((val >> 24) & 0xFF);
        buf[offset + 5] = (byte)((val >> 16) & 0xFF);
        buf[offset + 6] = (byte)((val >> 8) & 0xFF);
        buf[offset + 7] = (byte)(val & 0xFF);
    }
}
