using System.Collections.Generic;
using System.Linq;
using Haki.Contracts;

namespace Haki.Packages;

/// <summary>
/// The fixed fix forms for the checks inside WSL (D5-01 3b.4), part of the pre-flight checker (P16). Every command is built
/// here from one of these forms and a value that passed <see cref="RequirementPattern"/>; the page and the payload never
/// supply command text (D5-02 DR11). The forms are the ones proven on the laptop on 2026-11-17, except Dongle in WSL,
/// which is a guide until it is done on one machine (open item 12, operator 18:58). None of them is ever run by the
/// installer; the operator types or pastes them (D5-02 DR8).
/// </summary>
public static class FixCommandForms
{
    /// <summary>The step that ends every fix.</summary>
    public static readonly FixStep CheckAgain = new("Press Check again.", null);

    /// <summary>The usbipd-win hardware id used when Windows does not show the dongle: the common RTL2832U.</summary>
    public const string DefaultSdrHardwareId = "0bda:2838";

    /// <summary>Install the distribution by name. No Windows administrator rights.</summary>
    public static FixStep[] NamedDistribution(string distribution)
    {
        return new[]
        {
            new FixStep("Type this in PowerShell.", "wsl --install -d " + distribution),
            new FixStep("Make a Linux user name and password when it asks.", null),
            new FixStep("When the Linux prompt shows, type exit to leave it.", null),
            CheckAgain,
        };
    }

    /// <summary>Python too old or missing: there is no command to type, only a choice.</summary>
    public static FixStep[] PythonVersion(string lowest)
    {
        return new[]
        {
            new FixStep("Install a newer distribution, or name one in the payload that has Python " + lowest + " or newer.", null),
            CheckAgain,
        };
    }

    /// <summary>
    /// Update the package list, then install one apt package, as root inside Linux, in one PowerShell line, so the
    /// copy button and the PowerShell button both carry the whole fix (operator 20:30). No Windows prompt.
    /// </summary>
    public static FixStep[] AptPackage(string? distribution, string package)
    {
        string wsl = Wsl(distribution);
        return new[]
        {
            new FixStep("Type this in PowerShell. It updates the package list, then installs the package, both as root inside Linux, so Windows does not ask for administrator rights.", wsl + " -u root -e apt-get update; " + wsl + " -u root -e apt-get install -y " + package),
            CheckAgain,
        };
    }

    /// <summary>Make the venv. No Windows administrator rights.</summary>
    public static FixStep[] VenvPresent(string? distribution, string venv)
    {
        return new[]
        {
            new FixStep("Type this in PowerShell.", Wsl(distribution) + " -e bash -lc \"python3 -m venv " + venv + "\""),
            CheckAgain,
        };
    }

    /// <summary>One step for every unmet pip need of one item in one venv (D5-01 3b.4). No Windows administrator rights.</summary>
    public static FixStep[] PipPackage(string? distribution, string venv, IEnumerable<string> requirements)
    {
        string quoted = string.Join(" ", requirements.Select(r => "'" + r + "'"));
        return new[]
        {
            new FixStep("Type this in PowerShell. It installs every package this tool still needs in its venv.", Wsl(distribution) + " -e bash -lc \"" + venv + "/bin/pip install " + quoted + "\""),
            CheckAgain,
        };
    }

    /// <summary>
    /// The usbipd-win guide; the page heads it "not yet tested" (open item 12), so the steps do not repeat it (operator 20:30). Install and bind need administrator
    /// rights; list and attach do not. hardwareId is the vendor and product id Windows shows for the dongle, for example 0bda:2838.
    /// </summary>
    public static FixStep[] DongleInWsl(string hardwareId)
    {
        return new[]
        {
            new FixStep("In PowerShell as administrator, install usbipd-win.", "winget install dorssel.usbipd-win"),
            new FixStep("Close PowerShell and open it again as administrator, then share the dongle with WSL. This is done once.", "usbipd bind --hardware-id " + hardwareId),
            new FixStep("In a normal PowerShell, pass the dongle into WSL. Do this again after each replug or restart.", "usbipd attach --wsl --hardware-id " + hardwareId),
            new FixStep("To see the dongle and its state, type this.", "usbipd list"),
            CheckAgain,
        };
    }

    private static string Wsl(string? distribution)
    {
        return distribution is null ? "wsl" : "wsl -d " + distribution;
    }
}
