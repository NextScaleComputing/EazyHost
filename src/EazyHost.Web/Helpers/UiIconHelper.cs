using EazyHost.Core.Enums;
using Microsoft.AspNetCore.Html;

namespace EazyHost.Web.Helpers;

public static class UiIconHelper
{
    public static IHtmlContent HypervisorIcon(HypervisorType type, string sizeClass = "w-4 h-4") => type switch
    {
        HypervisorType.HyperV => new HtmlString(HyperVSvg(sizeClass)),
        HypervisorType.ProxmoxBackupServer => new HtmlString(PbsSvg(sizeClass)),
        HypervisorType.DockerHost => new HtmlString(DockerSvg(sizeClass)),
        _ => new HtmlString(ProxmoxSvg(sizeClass))
    };

    public static IHtmlContent HypervisorBadge(HypervisorType type)
    {
        var (cls, icon, label) = type switch
        {
            HypervisorType.HyperV => ("bg-sky-50 text-sky-700 border-sky-200", HyperVSvg("w-3.5 h-3.5"), "Hyper-V"),
            HypervisorType.ProxmoxBackupServer => ("bg-emerald-50 text-emerald-700 border-emerald-200", PbsSvg("w-3.5 h-3.5"), "Proxmox PBS"),
            HypervisorType.DockerHost => ("bg-blue-50 text-blue-700 border-blue-200", DockerSvg("w-3.5 h-3.5"), "Docker Host"),
            _ => ("bg-orange-50 text-orange-700 border-orange-200", ProxmoxSvg("w-3.5 h-3.5"), "Proxmox VE")
        };
        return new HtmlString($"<span class=\"inline-flex items-center gap-1.5 px-2.5 py-0.5 rounded-md text-[13px] font-semibold border {cls}\">{icon}<span>{label}</span></span>");
    }

    public static IHtmlContent NasVendorIcon(NasVendorType vendor, string sizeClass = "w-5 h-5") => vendor switch
    {
        NasVendorType.TrueNas => new HtmlString($@"<svg class=""{sizeClass} shrink-0 text-sky-600"" viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2"" stroke-linecap=""round"" stroke-linejoin=""round"" aria-hidden=""true""><polygon points=""12 2 21 7 21 17 12 22 3 17 3 7 12 2"" /><polyline points=""3.3 7 12 12 20.7 7"" /><line x1=""12"" y1=""22"" x2=""12"" y2=""12"" /></svg>"),
        NasVendorType.Synology => new HtmlString($@"<svg class=""{sizeClass} shrink-0 text-emerald-600"" viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2"" stroke-linecap=""round"" stroke-linejoin=""round"" aria-hidden=""true""><rect x=""4"" y=""3"" width=""16"" height=""18"" rx=""2.5"" /><line x1=""8"" y1=""7"" x2=""8"" y2=""17"" /><line x1=""12"" y1=""7"" x2=""12"" y2=""17"" /><line x1=""16"" y1=""7"" x2=""16"" y2=""13"" /><circle cx=""16"" cy=""16.5"" r=""1"" fill=""currentColor"" stroke=""none"" /></svg>"),
        NasVendorType.Qnap => new HtmlString($@"<svg class=""{sizeClass} shrink-0 text-blue-600"" viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2"" stroke-linecap=""round"" stroke-linejoin=""round"" aria-hidden=""true""><rect x=""3"" y=""4"" width=""18"" height=""16"" rx=""2.5"" /><line x1=""3"" y1=""10"" x2=""21"" y2=""10"" /><line x1=""3"" y1=""15"" x2=""21"" y2=""15"" /><circle cx=""7"" cy=""7"" r=""1"" fill=""currentColor"" stroke=""none"" /><circle cx=""7"" cy=""12.5"" r=""1"" fill=""currentColor"" stroke=""none"" /><circle cx=""7"" cy=""17.5"" r=""1"" fill=""currentColor"" stroke=""none"" /></svg>"),
        _ => new HtmlString($@"<svg class=""{sizeClass} shrink-0 text-slate-600"" viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2"" stroke-linecap=""round"" stroke-linejoin=""round"" aria-hidden=""true""><ellipse cx=""12"" cy=""5"" rx=""9"" ry=""3"" /><path d=""M21 12c0 1.66-4 3-9 3s-9-1.34-9-3"" /><path d=""M3 5v14c0 1.66 4 3 9 3s9-1.34 9-3V5"" /></svg>")
    };

    public static IHtmlContent NasVendorBadge(NasVendorType vendor)
    {
        var (cls, label) = vendor switch
        {
            NasVendorType.TrueNas => ("bg-sky-50 text-sky-700 border-sky-200", "TrueNAS"),
            NasVendorType.Synology => ("bg-emerald-50 text-emerald-700 border-emerald-200", "Synology"),
            NasVendorType.Qnap => ("bg-blue-50 text-blue-700 border-blue-200", "QNAP"),
            _ => ("bg-slate-100 text-slate-700 border-slate-200", "Generic NAS")
        };
        var icon = NasVendorIcon(vendor, "w-3.5 h-3.5").ToString();
        return new HtmlString($"<span class=\"inline-flex items-center gap-1.5 px-2.5 py-0.5 rounded-md text-[13px] font-semibold border {cls}\">{icon}<span>{label}</span></span>");
    }

    public static IHtmlContent ProtocolBadge(StorageProtocol protocol)
    {
        var (cls, label) = protocol switch
        {
            StorageProtocol.Nfs => ("bg-blue-50 text-blue-700 border-blue-200", "NFS"),
            StorageProtocol.Smb => ("bg-sky-50 text-sky-700 border-sky-200", "SMB / CIFS"),
            _ => ("bg-amber-50 text-amber-700 border-amber-200", "iSCSI")
        };
        return new HtmlString($"<span class=\"inline-flex items-center px-2.5 py-0.5 rounded-md text-[13px] font-mono font-semibold border {cls}\">{label}</span>");
    }

    public static IHtmlContent OsIcon(string? osName, string boxClass = "w-8 h-8")
    {
        var key = DetectOsKey(osName);
        var (bg, svg) = key switch
        {
            "ubuntu" => ("bg-orange-50 text-orange-600 border-orange-200/80", UbuntuSvg()),
            "debian" => ("bg-rose-50 text-rose-600 border-rose-200/80", DebianSvg()),
            "windows" => ("bg-sky-50 text-sky-600 border-sky-200/80", WindowsSvg()),
            "rocky" => ("bg-emerald-50 text-emerald-600 border-emerald-200/80", RockySvg()),
            "alma" => ("bg-cyan-50 text-cyan-600 border-cyan-200/80", AlmaSvg()),
            "alpine" => ("bg-blue-50 text-blue-700 border-blue-200/80", AlpineSvg()),
            _ => ("bg-slate-100 text-slate-600 border-slate-200", LinuxGenericSvg())
        };
        return new HtmlString($"<span class=\"{boxClass} rounded-lg border {bg} inline-flex items-center justify-center shrink-0\" aria-hidden=\"true\">{svg}</span>");
    }

    public static string DetectOsKey(string? osName)
    {
        var n = (osName ?? string.Empty).ToLowerInvariant();
        if (n.Contains("ubuntu")) return "ubuntu";
        if (n.Contains("debian")) return "debian";
        if (n.Contains("win")) return "windows";
        if (n.Contains("rocky")) return "rocky";
        if (n.Contains("alma")) return "alma";
        if (n.Contains("alpine")) return "alpine";
        return "linux";
    }

    public static string Initials(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return "U";
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2
            ? $"{parts[0][0]}{parts[^1][0]}".ToUpperInvariant()
            : parts[0][0].ToString().ToUpperInvariant();
    }

    public static IHtmlContent RingGauge(double percent, string strokeColor, string? valueId = null, string? circleId = null, int size = 76)
    {
        var clamped = Math.Clamp(percent, 0, 100);
        const double radius = 32;
        var circumference = 2 * Math.PI * radius;
        var offset = circumference * (1.0 - clamped / 100.0);
        var valIdAttr = string.IsNullOrEmpty(valueId) ? "" : $" id=\"{valueId}\"";
        var cirIdAttr = string.IsNullOrEmpty(circleId) ? "" : $" id=\"{circleId}\"";
        var label = valueId != null && clamped <= 0 ? "--%" : $"{clamped:F0}%";

        var html = $@"<div class=""relative inline-flex items-center justify-center shrink-0"" style=""width:{size}px;height:{size}px"">
            <svg class=""w-full h-full -rotate-90"" viewBox=""0 0 80 80"" aria-hidden=""true"">
                <circle cx=""40"" cy=""40"" r=""32"" fill=""none"" stroke=""var(--ring-track, #e2e8f0)"" stroke-width=""7"" />
                <circle{cirIdAttr} cx=""40"" cy=""40"" r=""32"" fill=""none"" stroke=""{strokeColor}"" stroke-width=""7"" stroke-linecap=""round""
                        stroke-dasharray=""{circumference:F2}"" stroke-dashoffset=""{offset:F2}""
                        style=""transition:stroke-dashoffset 0.35s ease"" />
            </svg>
            <span{valIdAttr} class=""absolute text-[15px] font-bold font-mono text-slate-900 tabular-nums"">{label}</span>
        </div>";
        return new HtmlString(html);
    }

    private static string ProxmoxSvg(string cls) =>
        $@"<svg class=""{cls} shrink-0 text-orange-600"" viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2.1"" stroke-linecap=""round"" stroke-linejoin=""round"" aria-hidden=""true"">
            <path d=""M4 6l6 6-6 6"" /><path d=""M20 6l-6 6 6 6"" /><path d=""M8 4l4 4 4-4"" /><path d=""M8 20l4-4 4 4"" />
        </svg>";

    private static string PbsSvg(string cls) =>
        $@"<svg class=""{cls} shrink-0 text-emerald-600"" viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2"" stroke-linecap=""round"" stroke-linejoin=""round"" aria-hidden=""true"">
            <path d=""M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"" />
            <polyline points=""9 12 11 14 15 10"" />
        </svg>";

    private static string HyperVSvg(string cls) =>
        $@"<svg class=""{cls} shrink-0 text-sky-600"" viewBox=""0 0 24 24"" fill=""currentColor"" aria-hidden=""true"">
            <rect x=""3"" y=""3"" width=""8"" height=""8"" rx=""1.5"" />
            <rect x=""13"" y=""3"" width=""8"" height=""8"" rx=""1.5"" opacity=""0.82"" />
            <rect x=""3"" y=""13"" width=""8"" height=""8"" rx=""1.5"" opacity=""0.82"" />
            <rect x=""13"" y=""13"" width=""8"" height=""8"" rx=""1.5"" opacity=""0.65"" />
        </svg>";

    private static string UbuntuSvg() =>
        @"<svg class=""w-4 h-4"" viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2"" aria-hidden=""true"">
            <circle cx=""12"" cy=""12"" r=""6.5"" />
            <circle cx=""12"" cy=""3.5"" r=""1.8"" fill=""currentColor"" stroke=""none"" />
            <circle cx=""4.7"" cy=""16.2"" r=""1.8"" fill=""currentColor"" stroke=""none"" />
            <circle cx=""19.3"" cy=""16.2"" r=""1.8"" fill=""currentColor"" stroke=""none"" />
        </svg>";

    private static string DebianSvg() =>
        @"<svg class=""w-4 h-4"" viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2"" stroke-linecap=""round"" aria-hidden=""true"">
            <path d=""M12 20a8 8 0 1 1 6.5-12.7c1.6 2.3.5 5.7-2.2 6.7-2.2.8-4.5-.5-4.7-2.6-.2-1.6 1-2.9 2.5-2.7"" />
        </svg>";

    private static string WindowsSvg() =>
        @"<svg class=""w-4 h-4"" viewBox=""0 0 24 24"" fill=""currentColor"" aria-hidden=""true"">
            <path d=""M3 5.5L10.8 4.4V11.4H3V5.5ZM11.8 4.2L21 3V11.4H11.8V4.2ZM3 12.6H10.8V19.6L3 18.5V12.6ZM11.8 12.6H21V21L11.8 19.8V12.6Z"" />
        </svg>";

    private static string RockySvg() =>
        @"<svg class=""w-4 h-4"" viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2"" stroke-linecap=""round"" stroke-linejoin=""round"" aria-hidden=""true"">
            <circle cx=""12"" cy=""12"" r=""8.5"" />
            <path d=""M7 16l4-5 3 3 3-4 2 3"" />
        </svg>";

    private static string AlmaSvg() =>
        @"<svg class=""w-4 h-4"" viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2"" stroke-linecap=""round"" stroke-linejoin=""round"" aria-hidden=""true"">
            <polygon points=""12 3 19 8.5 16.5 17 7.5 17 5 8.5"" />
            <circle cx=""12"" cy=""11.5"" r=""2.2"" />
        </svg>";

    private static string AlpineSvg() =>
        @"<svg class=""w-4 h-4"" viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2"" stroke-linecap=""round"" stroke-linejoin=""round"" aria-hidden=""true"">
            <path d=""M3 18l6.5-10L14 14l2.5-3.5L21 18H3z"" />
        </svg>";

    private static string LinuxGenericSvg() =>
        @"<svg class=""w-4 h-4"" viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2"" stroke-linecap=""round"" stroke-linejoin=""round"" aria-hidden=""true"">
            <rect x=""3"" y=""4"" width=""18"" height=""14"" rx=""2"" />
            <polyline points=""7 10 10 12 7 14"" />
            <line x1=""12"" y1=""14"" x2=""16"" y2=""14"" />
        </svg>";

    private static string DockerSvg(string size) =>
        $@"<svg class=""{size} shrink-0 text-blue-600"" viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""2"" stroke-linecap=""round"" stroke-linejoin=""round"" aria-hidden=""true""><rect x=""3"" y=""11"" width=""4"" height=""4"" rx=""0.5"" /><rect x=""9"" y=""11"" width=""4"" height=""4"" rx=""0.5"" /><rect x=""15"" y=""11"" width=""4"" height=""4"" rx=""0.5"" /><rect x=""9"" y=""5"" width=""4"" height=""4"" rx=""0.5"" /><path d=""M2 15.5c.8 2.8 3.6 4.5 8 4.5 5.8 0 9.8-2.6 11.4-6.5.3-.7.6-1.2.6-1.5H2"" /></svg>";
}
