using System.IO;
using System.Net;
using System.Text;
using SysDiagnostics.Models;

namespace SysDiagnostics.Services;

public static class ReportExporter
{
    public static void ExportHtml(FullSystemReport report, string filePath, bool redactPersonalInfo)
    {
        var sb = new StringBuilder();
        string Enc(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);

        string machine = redactPersonalInfo ? "[REDACTED]" : report.OsInfo.MachineName;
        string user = redactPersonalInfo ? "[REDACTED]" : report.OsInfo.UserName;

        sb.AppendLine("""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8" />
            <title>SysDiagnostics Report</title>
            <style>
              body { font-family: 'Segoe UI', system-ui, sans-serif; background: #0f1117; color: #e6edf3; margin: 0; padding: 32px; }
              .wrap { max-width: 1080px; margin: 0 auto; }
              h1 { margin-bottom: 4px; }
              .meta { color: #8b949e; margin-bottom: 24px; font-size: 14px; }
              .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); gap: 14px; margin-bottom: 28px; }
              .card { background: #161b22; border: 1px solid #30363d; border-radius: 10px; padding: 16px; }
              .Healthy { border-left: 4px solid #3fb950; }
              .Warning { border-left: 4px solid #d29922; }
              .Critical { border-left: 4px solid #f85149; }
              .Unknown { border-left: 4px solid #8b949e; }
              table { width: 100%; border-collapse: collapse; margin-bottom: 28px; background: #161b22; border-radius: 8px; overflow: hidden; }
              th, td { text-align: left; padding: 10px 12px; border-bottom: 1px solid #21262d; font-size: 13px; }
              th { background: #1f242d; color: #c9d1d9; }
              h2 { margin-top: 28px; border-bottom: 1px solid #30363d; padding-bottom: 6px; }
            </style>
            </head>
            <body>
            <div class="wrap">
            """);

        sb.AppendLine($"<h1>SysDiagnostics — System Truth &amp; Health Report</h1>");
        sb.AppendLine($"<div class=\"meta\">Generated: {Enc(report.GeneratedAt.ToString("yyyy-MM-dd HH:mm:ss zzz"))} &bull; Machine: {Enc(machine)} &bull; User: {Enc(user)} &bull; OS: {Enc(report.OsInfo.OsName)} (Build {Enc(report.OsInfo.BuildNumber)})</div>");

        sb.AppendLine("<div class=\"grid\">");
        foreach (var card in report.HealthCards)
        {
            sb.AppendLine($"<div class=\"card {card.Status}\"><strong>{Enc(card.Category)}</strong><div style=\"font-size:18px;margin:6px 0;\">{Enc(card.Headline)}</div><div style=\"color:#8b949e;font-size:13px;\">{Enc(card.Detail)}</div></div>");
        }
        sb.AppendLine("</div>");

        sb.AppendLine("<h2>Hardware Verification (Anti-Spoof)</h2><table><tr><th>Check</th><th>OS Claimed</th><th>Hardware Truth</th><th>Status</th></tr>");
        foreach (var c in report.SpoofChecks)
        {
            sb.AppendLine($"<tr><td>{Enc(c.CheckName)}</td><td>{Enc(c.ClaimedValue)}</td><td>{Enc(c.HardwareTruthValue)}</td><td>{c.Status}</td></tr>");
        }
        sb.AppendLine("</table>");

        sb.AppendLine("<h2>Storage Drives</h2><table><tr><th>Model</th><th>Interface</th><th>Total GB</th><th>SMART</th><th>Health %</th><th>Serial</th></tr>");
        foreach (var d in report.StorageDrives)
        {
            string serial = redactPersonalInfo ? "[REDACTED]" : d.SerialNumber;
            sb.AppendLine($"<tr><td>{Enc(d.Model)}</td><td>{Enc(d.InterfaceType)}</td><td>{d.TotalGb:F1}</td><td>{Enc(d.SmartStatus)}</td><td>{(d.HealthPercent?.ToString() ?? "N/A")}</td><td>{Enc(serial)}</td></tr>");
        }
        sb.AppendLine("</table>");

        sb.AppendLine("<h2>Startup &amp; Trust Audit</h2><table><tr><th>Name</th><th>Category</th><th>Signature Status</th><th>Signer</th></tr>");
        foreach (var s in report.StartupItems)
        {
            sb.AppendLine($"<tr><td>{Enc(s.Name)}</td><td>{Enc(s.Category)}</td><td>{Enc(s.SignatureStatus)}</td><td>{Enc(s.SignerName)}</td></tr>");
        }
        sb.AppendLine("</table>");

        sb.AppendLine($"<h2>Installed Applications ({report.InstalledApps.Count})</h2><table><tr><th>Name</th><th>Version</th><th>Publisher</th><th>Source</th></tr>");
        foreach (var a in report.InstalledApps)
        {
            sb.AppendLine($"<tr><td>{Enc(a.Name)}</td><td>{Enc(a.Version)}</td><td>{Enc(a.Publisher)}</td><td>{Enc(a.Source)}</td></tr>");
        }
        sb.AppendLine("</table></div></body></html>");

        File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
    }
}
