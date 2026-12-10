using System;
using System.IO;
using System.Text;
using System.Text.Json;
using Haki.Contracts;

namespace Haki.Packages;

/// <summary>
/// Writes "&lt;name&gt;.haki-tool.json" into Haki Desktop\Registrations for each installed tool. Process P10 (I-02 IR7).
/// The file is the one Haki Suite imports (H-01 11.2); the installer never imports it itself.
/// </summary>
public sealed class RegistrationWriter
{
    /// <summary>Writes the file. Returns its path, or the tool message.</summary>
    public (string? Path, ToolMessage? Problem) Write(PayloadItem item, string installed, string fingerprint, int fileCount, string registrationsFolder)
    {
        var registration = new ToolRegistration(
            ToolRegistration.FormatName,
            ToolRegistration.CurrentFormatVersion,
            item.Name,
            item.Version,
            Path.GetFullPath(installed),
            item.ProgramPath,
            item.ToolFolders,
            item.IconPath,
            fingerprint,
            fileCount,
            DateTimeOffset.Now);
        try
        {
            Directory.CreateDirectory(registrationsFolder);
            string path = Path.Combine(registrationsFolder, item.Name + ".haki-tool.json");
            File.WriteAllText(path, JsonSerializer.Serialize(registration, PackageRules.Json), new UTF8Encoding(false));
            return (path, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, new ToolMessage(item.Name, "installed, not registered", $"Its registration file could not be written ({ex.Message}).", "Install it again, or run haki-fingerprint.ps1 -Register for it."));
        }
    }
}
