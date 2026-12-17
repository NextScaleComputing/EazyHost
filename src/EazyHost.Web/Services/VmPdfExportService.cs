using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Models;
using EazyHost.Web.Models;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace EazyHost.Web.Services;

public interface IVmPdfExportService
{
    byte[] GenerateVmInfoPdf(VmPdfDocumentContext context);
    string BuildFileName(string hostname, DateTime generatedAtUtc);
}

public sealed class VmPdfExportService : IVmPdfExportService
{
    private const string SansFont = "Sarabun";
    private const string MonoFont = "JetBrains Mono";

    private const string BrandBlue = "#2563EB";
    private const string BrandBlueSoft = "#EFF6FF";
    private const string BrandBlueBorder = "#BFDBFE";
    private const string TextPrimary = "#0F172A";
    private const string TextSecondary = "#475569";
    private const string TextMuted = "#64748B";
    private const string BorderHairline = "#E2E8F0";
    private const string SurfaceSubtle = "#F8FAFC";
    private const string CodeBg = "#0F172A";
    private const string CodeFg = "#F8FAFC";

    private static readonly object InitLock = new();
    private static bool _initialized;

    public VmPdfExportService(IWebHostEnvironment env)
    {
        EnsureInitialized(env.ContentRootPath);
    }

    public static void EnsureInitialized(string? contentRootPath = null)
    {
        if (_initialized) return;
        lock (InitLock)
        {
            if (_initialized) return;
            QuestPDF.Settings.License = LicenseType.Community;
            RegisterBundledFonts(contentRootPath);
            _initialized = true;
        }
    }

    public string BuildFileName(string hostname, DateTime generatedAtUtc)
    {
        var safeHost = new string((hostname ?? "vm")
            .Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-')
            .ToArray()).Trim('-');
        if (string.IsNullOrWhiteSpace(safeHost)) safeHost = "vm";
        return $"VM-{safeHost}-{generatedAtUtc:yyyyMMdd}.pdf";
    }

    public byte[] GenerateVmInfoPdf(VmPdfDocumentContext ctx)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.MarginHorizontal(13, Unit.Millimetre);
                page.MarginVertical(10, Unit.Millimetre);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontFamily(SansFont).FontSize(8.2f).FontColor(TextPrimary));

                page.Header().Element(c => ComposeHeader(c, ctx));
                page.Content().PaddingTop(7).Element(c => ComposeContent(c, ctx));
                page.Footer().Element(ComposeFooter);
            });
        }).GeneratePdf();
    }

    private static void RegisterBundledFonts(string? contentRootPath)
    {
        var candidateDirs = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts"),
            contentRootPath != null ? Path.Combine(contentRootPath, "Assets", "Fonts") : null
        }.Where(p => !string.IsNullOrWhiteSpace(p) && Directory.Exists(p)).Distinct();

        foreach (var dir in candidateDirs)
        {
            var files = Directory.GetFiles(dir!, "*.ttf");
            if (files.Length == 0) continue;
            foreach (var file in files)
            {
                using var stream = File.OpenRead(file);
                FontManager.RegisterFontFromStream(stream);
            }
            return;
        }
    }

    private static void ComposeHeader(IContainer container, VmPdfDocumentContext ctx)
    {
        container.Column(col =>
        {
            col.Item().Row(row =>
            {
                row.RelativeItem().Column(left =>
                {
                    left.Item().Text("EAZYHOST").FontSize(14).Bold().FontColor(BrandBlue).LetterSpacing(0.06f);
                    left.Item().Text("Virtual Machine Handover & Specification Sheet").FontSize(8.5f).FontColor(TextMuted);
                });
                row.AutoItem().AlignRight().Column(right =>
                {
                    right.Item().AlignRight().Text($"Generated: {ctx.GeneratedAtUtc:yyyy-MM-dd HH:mm} UTC").FontSize(8).FontColor(TextSecondary);
                    if (!string.IsNullOrWhiteSpace(ctx.Options.PreparedFor))
                    {
                        right.Item().AlignRight().Text(t =>
                        {
                            t.Span("Prepared for: ").FontSize(8).FontColor(TextMuted);
                            t.Span(ctx.Options.PreparedFor.Trim()).FontSize(8.5f).SemiBold().FontColor(TextPrimary);
                        });
                    }
                });
            });
            col.Item().PaddingTop(5).LineHorizontal(1.5f).LineColor(BrandBlue);
        });
    }

    private static void ComposeContent(IContainer container, VmPdfDocumentContext ctx)
    {
        container.Column(col =>
        {
            col.Spacing(6.5f);
            col.Item().ShowEntire().Element(c => ComposeIdentityBanner(c, ctx));
            col.Item().ShowEntire().Row(row =>
            {
                row.Spacing(7);
                row.RelativeItem().Element(c => ComposeNetworkCard(c, ctx));
                row.RelativeItem().Element(c => ComposeCredentialsCard(c, ctx));
            });
            col.Item().Element(c => ComposeHardwareSection(c, ctx));

            if (ctx.Options.IncludeInfrastructure)
                col.Item().ShowEntire().Element(c => ComposeInfrastructureSection(c, ctx));

            col.Item().ShowEntire().Element(c => ComposeSetupGuide(c, ctx));

            if (!string.IsNullOrWhiteSpace(ctx.Options.Notes))
                col.Item().ShowEntire().Element(c => ComposeNotesSection(c, ctx.Options.Notes.Trim()));

            col.Item().ShowEntire().Element(c => ComposeSecurityChecklist(c, ctx.IsWindows));
        });
    }

    private static void ComposeIdentityBanner(IContainer container, VmPdfDocumentContext ctx)
    {
        var vm = ctx.Vm;
        var (statusBg, statusFg, statusBorder) = StatusColors(vm.Status);
        var hypervisorLabel = vm.ProxmoxNode.HypervisorType == HypervisorType.HyperV ? "Hyper-V" : "Proxmox VE";

        container.Border(1).BorderColor(BorderHairline).Background(SurfaceSubtle).Padding(7.5f).Column(col =>
        {
            col.Spacing(4);
            col.Item().Row(row =>
            {
                row.RelativeItem().AlignMiddle().Text(vm.Hostname).FontSize(13.5f).Bold().FontColor(TextPrimary);
                row.AutoItem().AlignMiddle().Row(badges =>
                {
                    badges.Spacing(5);
                    badges.AutoItem().Element(b => ComposeBadge(b, vm.Status.ToString(), statusBg, statusFg, statusBorder));
                    badges.AutoItem().Element(b => ComposeBadge(b, hypervisorLabel, BrandBlueSoft, BrandBlue, BrandBlueBorder));
                });
            });

            col.Item().LineHorizontal(0.5f).LineColor(BorderHairline);
            col.Item().Row(meta =>
            {
                meta.Spacing(10);
                meta.RelativeItem(2).Element(c => ComposeInlineMeta(c, "Operating System", vm.OsTemplate?.Name ?? "—"));
                meta.RelativeItem(2).Element(c => ComposeInlineMeta(c, "Owner", FormatOwner(vm.User)));
                meta.RelativeItem(1.5f).Element(c => ComposeInlineMeta(c, "Project", FormatProject(vm.Project)));
                meta.RelativeItem(1.2f).Element(c => ComposeInlineMeta(c, "Created (UTC)", vm.CreatedAt.ToString("yyyy-MM-dd")));
            });
        });
    }

    private static void ComposeNetworkCard(IContainer container, VmPdfDocumentContext ctx)
    {
        var ip = ctx.Vm.AssignedIp;
        var ipGroup = ip?.IpGroup;
        var vlan = ipGroup?.VlanId ?? ctx.HardwareConfig?.Nics.FirstOrDefault(n => n.VlanTag.HasValue)?.VlanTag;

        container.Border(1).BorderColor(BorderHairline).Column(col =>
        {
            col.Item().Element(c => ComposeCardHeader(c, "Network Configuration", SurfaceSubtle, TextPrimary));
            col.Item().Padding(7).Column(rows =>
            {
                rows.Spacing(3);
                rows.Item().Element(c => ComposeKeyValue(c, "Static IPv4", ip?.Address ?? "Unassigned", mono: true, boldValue: true));
                rows.Item().Element(c => ComposeKeyValue(c, "Subnet / CIDR", ip != null ? $"{ip.Address}/{ip.CidrPrefix}" : "—", mono: true));
                rows.Item().Element(c => ComposeKeyValue(c, "Gateway", !string.IsNullOrWhiteSpace(ip?.Gateway) ? ip.Gateway : "—", mono: true));
                rows.Item().Element(c => ComposeKeyValue(c, "DNS Servers", !string.IsNullOrWhiteSpace(ipGroup?.DnsServers) ? ipGroup.DnsServers : "System / DHCP default", mono: !string.IsNullOrWhiteSpace(ipGroup?.DnsServers)));
                if (vlan.HasValue)
                    rows.Item().Element(c => ComposeKeyValue(c, "VLAN ID", vlan.Value.ToString(), mono: true));
                if (!string.IsNullOrWhiteSpace(ipGroup?.Name))
                    rows.Item().Element(c => ComposeKeyValue(c, "Network Pool", ipGroup.Name));
            });
        });
    }

    private static void ComposeCredentialsCard(IContainer container, VmPdfDocumentContext ctx)
    {
        var username = ResolveUsername(ctx);
        var port = ResolvePort(ctx);
        var protocol = ctx.IsWindows ? "RDP" : "SSH";
        var hasPassword = !string.IsNullOrWhiteSpace(ctx.Options.Password);
        var hasSshKey = !string.IsNullOrWhiteSpace(ctx.Vm.SshPublicKey);

        container.Border(1).BorderColor(BrandBlueBorder).Column(col =>
        {
            col.Item().Element(c => ComposeCardHeader(c, "Access & Credentials", BrandBlueSoft, BrandBlue));
            col.Item().Padding(7).Column(rows =>
            {
                rows.Spacing(3);
                rows.Item().Element(c => ComposeKeyValue(c, "Username", username, mono: true, boldValue: true));
                rows.Item().Element(c => ComposePasswordRow(c, ctx.Options.Password, hasPassword));
                rows.Item().Element(c => ComposeKeyValue(c, $"{protocol} Port", $"{port} ({protocol})", mono: true));
                rows.Item().Element(c => ComposeKeyValue(c, "SSH Public Key", hasSshKey ? "Configured" : "Not set"));
                rows.Item().PaddingTop(2).Column(url =>
                {
                    url.Item().Text("Web Console URL").FontSize(7.5f).FontColor(TextMuted);
                    url.Item().Text(ctx.WebConsoleUrl).FontFamily(MonoFont).FontSize(7.5f).FontColor(BrandBlue);
                });
            });
        });
    }

    private static void ComposePasswordRow(IContainer container, string? password, bool hasPassword)
    {
        container.Row(row =>
        {
            row.ConstantItem(82).Text("Password").FontSize(8).FontColor(TextMuted);
            if (hasPassword)
            {
                row.RelativeItem().AlignRight().Background(BrandBlueSoft).PaddingHorizontal(4).PaddingVertical(1)
                    .Text(password!).FontFamily(MonoFont).FontSize(8.5f).SemiBold().FontColor(TextPrimary);
            }
            else
            {
                row.RelativeItem().AlignRight().Text("Set at provisioning / contact owner").Italic().FontSize(8).FontColor(TextMuted);
            }
        });
    }

    private static void ComposeHardwareSection(IContainer container, VmPdfDocumentContext ctx)
    {
        var vm = ctx.Vm;
        var hw = ctx.HardwareConfig;
        var vcpuCount = hw != null ? Math.Max(1, hw.Sockets * hw.Cores) : vm.VmPlan.CpuCores;
        var cpuSub = hw != null ? $"{hw.Sockets}S × {hw.Cores}C · {hw.CpuType}" : $"{vm.VmPlan.Name} profile";
        var memMb = hw != null ? hw.MemoryMb : vm.VmPlan.MemoryMb;
        var memLabel = memMb >= 1024 ? $"{Math.Round(memMb / 1024.0, 1):0.#} GB" : $"{memMb} MB";
        var diskLabel = FormatPrimaryDiskSummary(hw, vm.VmPlan);
        var bwLabel = vm.VmPlan.BandwidthGb > 0 ? $"{vm.VmPlan.BandwidthGb:N0} GB" : "Unmetered";

        container.Border(1).BorderColor(BorderHairline).Column(col =>
        {
            col.Item().Element(c => ComposeCardHeader(c, "Hardware Specifications", SurfaceSubtle, TextPrimary));
            col.Item().Padding(7).Column(body =>
            {
                body.Spacing(5);
                body.Item().Row(kpis =>
                {
                    kpis.Spacing(6);
                    kpis.RelativeItem().Element(c => ComposeSpecTile(c, "Processors", $"{vcpuCount} vCPU", cpuSub));
                    kpis.RelativeItem().Element(c => ComposeSpecTile(c, "Memory", memLabel, $"{memMb:N0} MB RAM"));
                    kpis.RelativeItem().Element(c => ComposeSpecTile(c, "Storage", diskLabel, hw is { Disks.Count: > 0 } ? $"{hw.Disks.Count} attached disk(s)" : "Plan disk profile"));
                    kpis.RelativeItem().Element(c => ComposeSpecTile(c, "Plan / Bandwidth", vm.VmPlan.Name, $"{bwLabel} transfer"));
                });

                if (hw is { Disks.Count: > 0 })
                    body.Item().Element(c => ComposeDisksTable(c, hw.Disks));

                if (hw is { Nics.Count: > 0 })
                    body.Item().Element(c => ComposeNicsTable(c, hw.Nics));
            });
        });
    }

    private static void ComposeDisksTable(IContainer container, List<ProxmoxVmDiskInfo> disks)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.ConstantColumn(65);
                c.RelativeColumn(2);
                c.RelativeColumn(2);
                c.ConstantColumn(65);
            });
            table.Header(h =>
            {
                ComposeTableHeaderCell(h.Cell(), "Disk");
                ComposeTableHeaderCell(h.Cell(), "Storage Pool");
                ComposeTableHeaderCell(h.Cell(), "Volume");
                ComposeTableHeaderCell(h.Cell(), "Size", alignRight: true);
            });
            foreach (var d in disks)
            {
                ComposeTableCell(table.Cell(), d.Key, mono: true);
                ComposeTableCell(table.Cell(), string.IsNullOrWhiteSpace(d.Storage) ? "—" : d.Storage);
                ComposeTableCell(table.Cell(), string.IsNullOrWhiteSpace(d.Volume) ? "—" : d.Volume, mono: true);
                ComposeTableCell(table.Cell(), string.IsNullOrWhiteSpace(d.Size) ? "—" : d.Size, mono: true, alignRight: true);
            }
        });
    }

    private static void ComposeNicsTable(IContainer container, List<ProxmoxVmNicInfo> nics)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.ConstantColumn(55);
                c.ConstantColumn(60);
                c.RelativeColumn(1.2f);
                c.RelativeColumn(1.8f);
                c.ConstantColumn(55);
            });
            table.Header(h =>
            {
                ComposeTableHeaderCell(h.Cell(), "NIC");
                ComposeTableHeaderCell(h.Cell(), "Model");
                ComposeTableHeaderCell(h.Cell(), "Bridge");
                ComposeTableHeaderCell(h.Cell(), "MAC Address");
                ComposeTableHeaderCell(h.Cell(), "VLAN", alignRight: true);
            });
            foreach (var n in nics)
            {
                ComposeTableCell(table.Cell(), n.Key, mono: true);
                ComposeTableCell(table.Cell(), n.Model, mono: true);
                ComposeTableCell(table.Cell(), n.Bridge, mono: true);
                ComposeTableCell(table.Cell(), string.IsNullOrWhiteSpace(n.MacAddress) ? "Auto" : n.MacAddress, mono: true);
                ComposeTableCell(table.Cell(), n.VlanTag?.ToString() ?? "—", mono: true, alignRight: true);
            }
        });
    }

    private static void ComposeInfrastructureSection(IContainer container, VmPdfDocumentContext ctx)
    {
        var vm = ctx.Vm;
        var node = vm.ProxmoxNode;
        var isHyperV = node.HypervisorType == HypervisorType.HyperV;
        var vmIdLabel = isHyperV ? "Hyper-V GUID" : "Proxmox VMID";
        var vmIdValue = isHyperV ? (vm.ExternalVmId ?? "Pending") : (vm.ProxmoxVmId?.ToString() ?? "Pending");

        container.Border(1).BorderColor(BorderHairline).Column(col =>
        {
            col.Item().Element(c => ComposeCardHeader(c, "Internal Infrastructure Details", SurfaceSubtle, TextPrimary));
            col.Item().Padding(7).Row(row =>
            {
                row.Spacing(10);
                row.RelativeItem().Element(c => ComposeInlineMeta(c, "Cluster", node.ProxmoxCluster != null
                    ? $"{node.ProxmoxCluster.Name}{(string.IsNullOrWhiteSpace(node.ProxmoxCluster.Location) ? "" : $" ({node.ProxmoxCluster.Location})")}"
                    : "Standalone"));
                row.RelativeItem().Element(c => ComposeInlineMeta(c, "Host / Node", $"{node.NodeName} ({node.Name})", mono: true));
                row.RelativeItem().Element(c => ComposeInlineMeta(c, vmIdLabel, vmIdValue, mono: true));
                row.RelativeItem().Element(c => ComposeInlineMeta(c, "Default Bridge / Storage", $"{node.BridgeName} · {node.StoragePool}", mono: true));
            });
        });
    }

    private static void ComposeSetupGuide(IContainer container, VmPdfDocumentContext ctx)
    {
        var ip = ctx.Vm.AssignedIp?.Address ?? "<vm-ip>";
        var username = ResolveUsername(ctx);
        var port = ResolvePort(ctx);
        var isHyperV = ctx.Vm.ProxmoxNode.HypervisorType == HypervisorType.HyperV;
        var command = ctx.IsWindows
            ? (port == 3389 ? $"mstsc /v:{ip}" : $"mstsc /v:{ip}:{port}")
            : (port == 22 ? $"ssh {username}@{ip}" : $"ssh -p {port} {username}@{ip}");

        container.Border(1).BorderColor(BorderHairline).Column(col =>
        {
            col.Item().Element(c => ComposeCardHeader(c, ctx.IsWindows ? "Quick Setup & Remote Desktop Guide (Windows)" : "Quick Setup & SSH Connection Guide (Linux)", SurfaceSubtle, TextPrimary));
            col.Item().Padding(7).Column(body =>
            {
                body.Spacing(4);
                body.Item().Background(CodeBg).PaddingHorizontal(8).PaddingVertical(5)
                    .Text(command).FontFamily(MonoFont).FontSize(8.5f).SemiBold().FontColor(CodeFg);

                var steps = BuildSetupSteps(ctx.IsWindows, isHyperV, ip, port, username);
                foreach (var (index, text) in steps)
                {
                    body.Item().Row(r =>
                    {
                        r.ConstantItem(16).Text($"{index}.").FontSize(8.5f).SemiBold().FontColor(BrandBlue);
                        r.RelativeItem().Text(text).FontSize(8.2f).FontColor(TextSecondary);
                    });
                }
            });
        });
    }

    private static List<(int Index, string Text)> BuildSetupSteps(bool isWindows, bool isHyperV, string ip, int port, string username)
    {
        if (isWindows)
        {
            return new()
            {
                (1, $"Open Remote Desktop Connection (mstsc on Windows or Windows App on macOS) and connect to {ip}:{port}."),
                (2, $"Sign in with username \"{username}\" and the password provided above."),
                (3, isHyperV
                    ? "If Guest RDP is unavailable, use EazyHost Web Console or download the Hyper-V VMConnect .rdp file from the VM Details page."
                    : "If RDP is blocked by the guest firewall, open the EazyHost Web Console to enable Remote Desktop.")
            };
        }

        return new()
        {
            (1, $"Open Terminal (macOS / Linux / Windows PowerShell) or PuTTY and run the SSH command above targeting {ip} (port {port})."),
            (2, $"Authenticate as \"{username}\" using the password above or your configured SSH private key."),
            (3, "For rescue or out-of-band console access without SSH, open the EazyHost Web Console URL listed in Access & Credentials.")
        };
    }

    private static void ComposeNotesSection(IContainer container, string notes)
    {
        container.Border(1).BorderColor(BorderHairline).Column(col =>
        {
            col.Item().Element(c => ComposeCardHeader(c, "Handover Notes & Remarks", SurfaceSubtle, TextPrimary));
            col.Item().Padding(7).Text(notes).FontSize(8.2f).LineHeight(1.3f).FontColor(TextPrimary);
        });
    }

    private static void ComposeSecurityChecklist(IContainer container, bool isWindows)
    {
        var items = isWindows
            ? new[]
            {
                "Change the initial Administrator password immediately after first login.",
                "Restrict RDP (port 3389) via Windows Firewall or VPN allowlist.",
                "Install the latest Windows security updates and reboot if required.",
                "Verify scheduled backups / snapshots before deploying production workloads."
            }
            : new[]
            {
                "Change the initial password immediately after login (run: passwd).",
                "Add your SSH public key to ~/.ssh/authorized_keys and disable root password auth.",
                "Apply OS security updates (apt update && apt upgrade / dnf upgrade).",
                "Configure host firewall (ufw / firewalld) and confirm backup schedule."
            };

        container.Border(1).BorderColor(BorderHairline).Column(col =>
        {
            col.Item().Element(c => ComposeCardHeader(c, "First-Login Security Checklist", SurfaceSubtle, TextPrimary));
            col.Item().Padding(7).Column(grid =>
            {
                grid.Spacing(3);
                for (var i = 0; i < items.Length; i += 2)
                {
                    var left = items[i];
                    var right = i + 1 < items.Length ? items[i + 1] : null;
                    grid.Item().Row(row =>
                    {
                        row.Spacing(10);
                        row.RelativeItem().Element(c => ComposeChecklistItem(c, left));
                        row.RelativeItem().Element(c =>
                        {
                            if (right != null) ComposeChecklistItem(c, right);
                        });
                    });
                }
            });
        });
    }

    private static void ComposeChecklistItem(IContainer container, string text)
    {
        container.Row(r =>
        {
            r.ConstantItem(12).PaddingTop(2).Element(box =>
                box.Width(7).Height(7).Border(0.9f).BorderColor(BrandBlue));
            r.RelativeItem().Text(text).FontSize(8).FontColor(TextSecondary);
        });
    }

    private static void ComposeFooter(IContainer container)
    {
        container.PaddingTop(6).Column(col =>
        {
            col.Item().LineHorizontal(0.5f).LineColor(BorderHairline);
            col.Item().PaddingTop(4).Row(row =>
            {
                row.RelativeItem().Text("CONFIDENTIAL — Contains system access information. Store and share securely.")
                    .FontSize(7.5f).FontColor(TextMuted);
                row.AutoItem().Text(t =>
                {
                    t.Span("EazyHost Enterprise · NextScaleComputing · Page ").FontSize(7.5f).FontColor(TextMuted);
                    t.CurrentPageNumber().FontSize(7.5f).SemiBold().FontColor(TextSecondary);
                    t.Span(" of ").FontSize(7.5f).FontColor(TextMuted);
                    t.TotalPages().FontSize(7.5f).SemiBold().FontColor(TextSecondary);
                });
            });
        });
    }

    private static void ComposeCardHeader(IContainer container, string title, string bgColor, string textColor)
    {
        container.Background(bgColor).BorderBottom(1).BorderColor(BorderHairline)
            .PaddingHorizontal(7).PaddingVertical(3.8f)
            .Text(title).FontSize(8.2f).Bold().FontColor(textColor);
    }

    private static void ComposeBadge(IContainer container, string label, string bg, string fg, string border)
    {
        container.Border(0.8f).BorderColor(border).Background(bg)
            .PaddingHorizontal(6).PaddingVertical(2)
            .Text(label).FontSize(7.5f).SemiBold().FontColor(fg);
    }

    private static void ComposeInlineMeta(IContainer container, string label, string value, bool mono = false)
    {
        container.Column(col =>
        {
            col.Item().Text(label).FontSize(7.2f).FontColor(TextMuted);
            var text = col.Item().Text(value).FontSize(8.2f).SemiBold().FontColor(TextPrimary);
            if (mono) text.FontFamily(MonoFont).FontSize(7.8f);
        });
    }

    private static void ComposeKeyValue(IContainer container, string label, string value, bool mono = false, bool boldValue = false)
    {
        container.Row(row =>
        {
            row.ConstantItem(82).Text(label).FontSize(8).FontColor(TextMuted);
            var txt = row.RelativeItem().AlignRight().Text(value).FontSize(mono ? 8.2f : 8.2f).FontColor(TextPrimary);
            if (mono) txt.FontFamily(MonoFont);
            if (boldValue) txt.SemiBold();
        });
    }

    private static void ComposeSpecTile(IContainer container, string label, string value, string sub)
    {
        container.Border(1).BorderColor(BorderHairline).Background(SurfaceSubtle).Padding(6).Column(col =>
        {
            col.Item().Text(label).FontSize(7.2f).FontColor(TextMuted);
            col.Item().PaddingTop(1).Text(value).FontFamily(MonoFont).FontSize(10.5f).Bold().FontColor(TextPrimary);
            col.Item().PaddingTop(1).Text(sub).FontSize(7.2f).FontColor(TextSecondary);
        });
    }

    private static void ComposeTableHeaderCell(IContainer container, string label, bool alignRight = false)
    {
        var cell = container.Background(SurfaceSubtle).BorderBottom(1).BorderColor(BorderHairline)
            .PaddingHorizontal(5).PaddingVertical(3.5f);
        var txt = (alignRight ? cell.AlignRight() : cell).Text(label).FontSize(7.5f).SemiBold().FontColor(TextSecondary);
    }

    private static void ComposeTableCell(IContainer container, string value, bool mono = false, bool alignRight = false)
    {
        var cell = container.BorderBottom(0.5f).BorderColor(BorderHairline).PaddingHorizontal(5).PaddingVertical(2.5f);
        var txt = (alignRight ? cell.AlignRight() : cell).Text(value).FontSize(7.6f).FontColor(TextPrimary);
        if (mono) txt.FontFamily(MonoFont).FontSize(7.3f);
    }

    private static string ResolveUsername(VmPdfDocumentContext ctx) =>
        !string.IsNullOrWhiteSpace(ctx.Options.Username)
            ? ctx.Options.Username.Trim()
            : (!string.IsNullOrWhiteSpace(ctx.Vm.RootUsername) ? ctx.Vm.RootUsername : "root");

    private static int ResolvePort(VmPdfDocumentContext ctx) =>
        ctx.Options.Port is >= 1 and <= 65535
            ? ctx.Options.Port.Value
            : (ctx.IsWindows ? 3389 : 22);

    private static string FormatOwner(ApplicationUser? user)
    {
        if (user == null) return "—";
        var name = string.IsNullOrWhiteSpace(user.FullName) ? user.Email ?? "—" : user.FullName;
        return !string.IsNullOrWhiteSpace(user.Email) && !name.Equals(user.Email, StringComparison.OrdinalIgnoreCase)
            ? $"{name} ({user.Email})"
            : name;
    }

    private static string FormatProject(Project? project)
    {
        if (project == null) return "Unassigned";
        return string.IsNullOrWhiteSpace(project.Code) ? project.Name : $"{project.Name} ({project.Code})";
    }

    private static string FormatPrimaryDiskSummary(ProxmoxVmHardwareConfig? hw, VmPlan plan)
    {
        if (hw is { Disks.Count: > 0 })
        {
            var primary = hw.Disks.FirstOrDefault(d => !string.IsNullOrWhiteSpace(d.Size));
            if (primary != null) return hw.Disks.Count == 1 ? primary.Size : $"{primary.Size} (+{hw.Disks.Count - 1})";
        }
        return $"{plan.DiskGb} GB";
    }

    private static (string Bg, string Fg, string Border) StatusColors(VmStatus status) => status switch
    {
        VmStatus.Running => ("#ECFDF5", "#047857", "#A7F3D0"),
        VmStatus.Stopped => ("#F1F5F9", "#475569", "#CBD5E1"),
        VmStatus.Error => ("#FFF1F2", "#BE123C", "#FECDD3"),
        _ => (BrandBlueSoft, BrandBlue, BrandBlueBorder)
    };
}
