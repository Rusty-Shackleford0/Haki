using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Haki.Contracts;
using Microsoft.Win32;

namespace Haki.Packages;

/// <summary>
/// Checks this computer for what each payload item needs (D5-01 3a.1, 3b.1). Process P16. Runs off the window's thread,
/// each check with its own time limit, when the installer starts and on Check again. Reads only: the registry, the
/// shared runtime folder, the listening ports and their processes, and the present USB devices; the only programs it
/// starts are wsl.exe --status, wsl.exe -l -q, and from 1.3 one fixed read only probe per distribution (<see cref="WslProbe"/>,
/// D5-02 DR7). It never installs a prerequisite and never runs a fix. A result only warns; nothing is held back (D5-01 3a.2).
/// The checks inside WSL build on each other (D5-01 3b.2): when an earlier need is not ready, a later one reads waiting on
/// it, with no fix of its own. Every fix command is built from a fixed form and a checked value (D5-02 DR10, DR11).
/// </summary>
public sealed class PreflightChecker
{
    /// <summary>The limit for each wsl.exe run, 15 seconds (D5-01 3a.1).</summary>
    public static readonly TimeSpan WslLimit = TimeSpan.FromSeconds(15);

    /// <summary>The limit for each check that reads the registry, the ports or the USB devices, 5 seconds.</summary>
    public static readonly TimeSpan ReadLimit = TimeSpan.FromSeconds(5);

    // The WebView2 Runtime's client id in its install record.
    private const string WebView2Client = "{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";

    // RTL2832U dongles: Realtek vendor 0BDA, products 2838 and 2832.
    private static readonly string[] SdrIds = { "VID_0BDA&PID_2838", "VID_0BDA&PID_2832" };

    // The program WSL uses to carry a Linux listener to a Windows loopback port (D5-01 3b.1, defect I12).
    private const string WslRelay = "wslrelay.exe";

    // The order a Copy all steps block follows (D5-01 3b.2). Port, dongle and Python fixes have no command to paste,
    // or only one to look with, and are left out; so are WarnLater needs such as Dongle in WSL, whose fix is a guide.
    private static readonly PreflightCheck[] CopyAllOrder =
    {
        PreflightCheck.DotNetDesktopRuntime,
        PreflightCheck.WebView2Runtime,
        PreflightCheck.WslPresent,
        PreflightCheck.WslDistribution,
        PreflightCheck.NamedDistribution,
        PreflightCheck.AptPackage,
        PreflightCheck.VenvPresent,
        PreflightCheck.PipPackage,
    };

    private static readonly FixStep CheckAgain = new("Press Check again.", null);

    private readonly object _gate = new();
    private IReadOnlyList<PreflightResult>? _results;
    private IReadOnlyList<CopyAllSteps>? _copyAll;
    private bool _running;

    /// <summary>True while a run is under way.</summary>
    public bool Running
    {
        get
        {
            lock (_gate)
            {
                return _running;
            }
        }
    }

    /// <summary>The results of the last finished run, one per item and need, in payload order; null before the first.</summary>
    public IReadOnlyList<PreflightResult>? Results
    {
        get
        {
            lock (_gate)
            {
                return _results;
            }
        }
    }

    /// <summary>One Copy all steps block per item with more than one unmet fix, from the last finished run; null before the first (D5-01 3b.4).</summary>
    public IReadOnlyList<CopyAllSteps>? CopyAll
    {
        get
        {
            lock (_gate)
            {
                return _copyAll;
            }
        }
    }

    /// <summary>Runs every check for every item off the window's thread. Returns false when a run is already under way.</summary>
    public async Task<bool> RunAsync(IReadOnlyList<PayloadItem> items)
    {
        lock (_gate)
        {
            if (_running)
            {
                return false;
            }

            _running = true;
        }

        try
        {
            var (results, copyAll) = await Task.Run(() => Check(items));
            lock (_gate)
            {
                _results = results;
                _copyAll = copyAll;
            }

            return true;
        }
        finally
        {
            lock (_gate)
            {
                _running = false;
            }
        }
    }

    /// <summary>The needs of one item that are not ready, from the last run: not ready and warning both, for its card.</summary>
    public IReadOnlyList<PreflightResult> Unmet(string itemName)
    {
        IReadOnlyList<PreflightResult>? results = Results;
        return results is null
            ? Array.Empty<PreflightResult>()
            : results.Where(r => r.Item == itemName && r.State != PreflightState.Ready).ToArray();
    }

    /// <summary>
    /// True when command is the exact command of a fix step in the last run's unmet results, or the exact text of one of
    /// its Copy all steps blocks, so the bridge (P13) opens PowerShell only for a fix this checker wrote (D5-02 DR11).
    /// needsAdmin is that result's or that block's NeedsAdmin.
    /// </summary>
    public bool FindFix(string command, out bool needsAdmin)
    {
        needsAdmin = false;
        IReadOnlyList<PreflightResult>? results;
        IReadOnlyList<CopyAllSteps>? copyAll;
        lock (_gate)
        {
            results = _results;
            copyAll = _copyAll;
        }

        if (results is null)
        {
            return false;
        }

        CopyAllSteps? block = copyAll?.FirstOrDefault(c => string.Equals(c.Text, command, StringComparison.Ordinal));
        if (block is not null)
        {
            needsAdmin = block.NeedsAdmin;
            return true;
        }

        foreach (PreflightResult result in results.Where(r => r.State != PreflightState.Ready))
        {
            if (result.FixSteps.Any(s => string.Equals(s.Command, command, StringComparison.Ordinal)))
            {
                needsAdmin = result.NeedsAdmin;
                return true;
            }
        }

        return false;
    }

    private static (IReadOnlyList<PreflightResult> Results, IReadOnlyList<CopyAllSteps> CopyAll) Check(IReadOnlyList<PayloadItem> items)
    {
        var needs = items.ToDictionary(i => i.Name, i => i.Requires ?? PackageRules.EveryItemNeeds);
        bool Wants(PreflightCheck check) => needs.Values.Any(list => list.Any(r => r.Check == check));
        bool wantsInside = needs.Values.Any(list => list.Any(r => RequirementPattern.IsInsideWsl(r.Check)));

        // Each reading is taken once per run and shared by every item that needs it.
        var runtimes = Wants(PreflightCheck.DotNetDesktopRuntime) ? Limited(ReadDesktopRuntimes, ReadLimit) : default;
        var webView = Wants(PreflightCheck.WebView2Runtime) ? Limited(ReadWebView2Version, ReadLimit) : default;
        bool wantsWsl = Wants(PreflightCheck.WslPresent) || Wants(PreflightCheck.WslDistribution) || wantsInside;
        string? wslExe = wantsWsl ? FindWsl() : null;
        WslRun? status = wslExe is null ? null : RunWsl(wslExe, "--status");
        WslRun? distros = status is { Finished: true, ExitCode: 0 } ? RunWsl(wslExe!, "-l", "-q") : null;
        var listeners = Wants(PreflightCheck.PortFree) ? Limited(ReadListeners, ReadLimit) : default;
        var dongle = Wants(PreflightCheck.SdrDongle) || Wants(PreflightCheck.DongleInWsl) ? Limited(ReadSdrId, ReadLimit) : default;

        // wsl -l -q ends with an error code when no distribution is installed; that reads as an empty list, not as late.
        IReadOnlyList<string>? names = distros is { Finished: true } ? (distros.ExitCode == 0 ? NamesOf(distros.Output) : Array.Empty<string>()) : null;
        var wsl = new WslSide(wslExe, status, distros, names);
        IReadOnlyDictionary<string, WslProbeReading> probes = wantsInside && wsl.SetUp && wsl.Names is not null
            ? ProbeAll(wsl, items, needs)
            : new Dictionary<string, WslProbeReading>();

        var results = new List<PreflightResult>();
        foreach (PayloadItem item in items)
        {
            IReadOnlyList<Requirement> list = needs[item.Name];
            foreach (Requirement need in list)
            {
                results.Add(need.Check switch
                {
                    PreflightCheck.DotNetDesktopRuntime => DotNet(item, need, runtimes),
                    PreflightCheck.WebView2Runtime => WebView2(item, need, webView),
                    PreflightCheck.WslPresent => Wsl(item, need, wslExe, status),
                    PreflightCheck.WslDistribution => Distribution(item, need, wslExe, status, distros),
                    PreflightCheck.PortFree => Port(item, need, listeners, items, NeedsWsl(list)),
                    PreflightCheck.SdrDongle => Dongle(item, need, dongle, SeenInWsl(list, wsl, probes)),
                    PreflightCheck.NamedDistribution => Named(item, need, wsl),
                    PreflightCheck.PythonVersion
                        or PreflightCheck.AptPackage
                        or PreflightCheck.VenvPresent
                        or PreflightCheck.PipPackage
                        or PreflightCheck.DongleInWsl => Inside(item, need, list, wsl, probes, dongle),
                    _ => NotMet(item, need, need.Check + ": this installer does not know the check.", Array.Empty<FixStep>(), false),
                });
            }
        }

        return (results, CopyAllOf(items, results));
    }

    /// <summary>One probe per distribution that some item asks about and that wsl -l -q lists (D5-01 3b.3).</summary>
    private static IReadOnlyDictionary<string, WslProbeReading> ProbeAll(WslSide wsl, IReadOnlyList<PayloadItem> items, IReadOnlyDictionary<string, IReadOnlyList<Requirement>> needs)
    {
        var asks = new Dictionary<string, ProbeAsk>(StringComparer.Ordinal);
        foreach (PayloadItem item in items)
        {
            IReadOnlyList<Requirement> list = needs[item.Name];
            if (!list.Any(r => RequirementPattern.IsInsideWsl(r.Check) && r.Check != PreflightCheck.NamedDistribution))
            {
                continue;
            }

            string? distribution = DistributionOf(list);
            if (WaitingOnDistribution(distribution, wsl) is not null)
            {
                continue;
            }

            string key = distribution ?? string.Empty;
            if (!asks.TryGetValue(key, out ProbeAsk? ask))
            {
                asks[key] = ask = new ProbeAsk();
            }

            string? venv = VenvOf(list);
            foreach (Requirement need in list)
            {
                switch (need.Check)
                {
                    case PreflightCheck.PythonVersion:
                        ask.Python = true;
                        break;
                    case PreflightCheck.AptPackage when need.Value is not null:
                        ask.Apt.Add(need.Value);
                        break;
                    case PreflightCheck.VenvPresent when need.Value is not null:
                        ask.Venvs.Add(need.Value);
                        break;
                    case PreflightCheck.PipPackage when venv is not null && RequirementPattern.TryPip(need.Value, out string name, out _, out _):
                        ask.Venvs.Add(venv);
                        if (!ask.Pip.TryGetValue(venv, out HashSet<string>? names))
                        {
                            ask.Pip[venv] = names = new HashSet<string>(StringComparer.Ordinal);
                        }

                        names.Add(name);
                        break;
                    case PreflightCheck.DongleInWsl:
                        ask.Dongle = true;
                        break;
                }
            }
        }

        var readings = new Dictionary<string, WslProbeReading>(StringComparer.Ordinal);
        foreach (var (key, ask) in asks)
        {
            readings[key] = WslProbe.Read(
                wsl.Exe!,
                key.Length == 0 ? null : key,
                ask.Python,
                ask.Apt,
                ask.Venvs,
                ask.Pip.ToDictionary(p => p.Key, p => (IReadOnlyCollection<string>)p.Value, StringComparer.Ordinal),
                ask.Dongle);
        }

        return readings;
    }

    private static PreflightResult Named(PayloadItem item, Requirement need, WslSide wsl)
    {
        string name = need.Value ?? string.Empty;
        if (!wsl.SetUp)
        {
            return Waiting(item, need, PreflightCheck.WslPresent, "Waiting on WSL.");
        }

        if (wsl.Names is null)
        {
            return Late(item, need, "Distribution " + name, "wsl -l -q did not answer within 15 seconds.");
        }

        if (wsl.Names.Contains(name, StringComparer.Ordinal))
        {
            return Ready(item, need);
        }

        return NotMet(item, need, "Needs the Linux distribution " + name + ": wsl -l -q does not list it.", FixCommandForms.NamedDistribution(name), false);
    }

    private static PreflightResult Inside(
        PayloadItem item,
        Requirement need,
        IReadOnlyList<Requirement> list,
        WslSide wsl,
        IReadOnlyDictionary<string, WslProbeReading> probes,
        Reading<string?> windowsDongle)
    {
        string? distribution = DistributionOf(list);
        string place = distribution ?? "the default distribution";
        if (!wsl.SetUp)
        {
            return Waiting(item, need, PreflightCheck.WslPresent, "Waiting on WSL.");
        }

        if (wsl.Names is null)
        {
            return Late(item, need, CheckName(need), "wsl -l -q did not answer within 15 seconds.");
        }

        PreflightCheck? first = WaitingOnDistribution(distribution, wsl);
        if (first is not null)
        {
            return Waiting(item, need, first.Value, distribution is null ? "Waiting on a Linux distribution." : "Waiting on the distribution " + distribution + ".");
        }

        if (!probes.TryGetValue(distribution ?? string.Empty, out WslProbeReading? reading) || !reading.Finished)
        {
            return Late(item, need, "Checks inside " + place, reading?.Error);
        }

        string value = need.Value ?? string.Empty;
        switch (need.Check)
        {
            case PreflightCheck.PythonVersion:
                if (PythonMet(reading, value))
                {
                    return Ready(item, need);
                }

                return NotMet(item, need, reading.PythonVersion is null
                    ? "Needs Python " + value + " or newer in " + place + ": python3 is not there."
                    : "Needs Python " + value + " or newer in " + place + ": it has " + reading.PythonVersion + ".", FixCommandForms.PythonVersion(value), false);

            case PreflightCheck.AptPackage:
                if (reading.AptPackages.TryGetValue(value, out string? installed) && installed is not null)
                {
                    return Ready(item, need);
                }

                return NotMet(item, need, "Needs the apt package " + value + " in " + place + ": not installed.", FixCommandForms.AptPackage(distribution, value), false);

            case PreflightCheck.VenvPresent:
                Requirement? python = list.FirstOrDefault(r => r.Check == PreflightCheck.PythonVersion);
                if (python is not null && !PythonMet(reading, python.Value ?? string.Empty))
                {
                    return Waiting(item, need, PreflightCheck.PythonVersion, "Waiting on Python " + python.Value + " in " + place + ".");
                }

                if (reading.Venvs.TryGetValue(value, out bool present) && present)
                {
                    return Ready(item, need);
                }

                return NotMet(item, need, "Needs the venv " + value + " in " + place + ": its bin/python is not there.", FixCommandForms.VenvPresent(distribution, value), false);

            case PreflightCheck.PipPackage:
                string venv = VenvOf(list) ?? string.Empty;
                if (!reading.Venvs.TryGetValue(venv, out bool venvThere) || !venvThere)
                {
                    return Waiting(item, need, PreflightCheck.VenvPresent, "Waiting on the venv " + venv + ".");
                }

                string? found = PipFound(reading, venv, value);
                if (PipMet(value, found))
                {
                    return Ready(item, need);
                }

                WslProbeReading answer = reading;
                string[] unmet = list
                    .Where(r => r.Check == PreflightCheck.PipPackage && r.Value is not null && !PipMet(r.Value, PipFound(answer, venv, r.Value)))
                    .Select(r => r.Value!)
                    .ToArray();
                return NotMet(item, need, found is null
                    ? "Needs " + value + " in the venv " + venv + ": not installed."
                    : "Needs " + value + " in the venv " + venv + ": it has " + found + ".", FixCommandForms.PipPackage(distribution, venv, unmet), false);

            default:
                if (reading.DongleVisible)
                {
                    return Ready(item, need);
                }

                string hardwareId = (windowsDongle.Finished ? windowsDongle.Value : null) ?? FixCommandForms.DefaultSdrHardwareId;
                return NotMet(item, need, "SDR dongle in WSL: not visible inside " + place + ". It can be passed in after the install.", FixCommandForms.DongleInWsl(hardwareId), true);
        }
    }

    /// <summary>The check a distribution waits on, or null when it is listed: the named one, or any one when none is named.</summary>
    private static PreflightCheck? WaitingOnDistribution(string? distribution, WslSide wsl)
    {
        if (wsl.Names is null)
        {
            return distribution is null ? PreflightCheck.WslDistribution : PreflightCheck.NamedDistribution;
        }

        if (distribution is null)
        {
            return wsl.Names.Count > 0 ? null : PreflightCheck.WslDistribution;
        }

        return wsl.Names.Contains(distribution, StringComparer.Ordinal) ? null : PreflightCheck.NamedDistribution;
    }

    private static IReadOnlyList<CopyAllSteps> CopyAllOf(IReadOnlyList<PayloadItem> items, IReadOnlyList<PreflightResult> results)
    {
        var blocks = new List<CopyAllSteps>();
        foreach (PayloadItem item in items)
        {
            PreflightResult[] rows = results
                .Where(r => r.Item == item.Name && r.State == PreflightState.NotReady && Array.IndexOf(CopyAllOrder, r.Check) >= 0)
                .Where(r => r.FixSteps.Any(s => s.Command is not null))
                .OrderBy(r => Array.IndexOf(CopyAllOrder, r.Check))
                .ToArray();
            string[] commands = rows
                .SelectMany(r => r.FixSteps)
                .Select(s => s.Command)
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (rows.Length > 1 && commands.Length > 1)
            {
                blocks.Add(new CopyAllSteps(item.Name, string.Join("\r\n", commands), rows.Any(r => r.NeedsAdmin)));
            }
        }

        return blocks;
    }

    private static bool NeedsWsl(IReadOnlyList<Requirement> list)
    {
        return list.Any(r => r.Check == PreflightCheck.WslPresent || RequirementPattern.IsInsideWsl(r.Check));
    }

    private static bool SeenInWsl(IReadOnlyList<Requirement> list, WslSide wsl, IReadOnlyDictionary<string, WslProbeReading> probes)
    {
        string? distribution = DistributionOf(list);
        return list.Any(r => r.Check == PreflightCheck.DongleInWsl)
            && WaitingOnDistribution(distribution, wsl) is null
            && probes.TryGetValue(distribution ?? string.Empty, out WslProbeReading? reading)
            && reading.Finished
            && reading.DongleVisible;
    }

    private static string? DistributionOf(IReadOnlyList<Requirement> list)
    {
        return list.FirstOrDefault(r => r.Check == PreflightCheck.NamedDistribution)?.Value;
    }

    private static string? VenvOf(IReadOnlyList<Requirement> list)
    {
        return list.FirstOrDefault(r => r.Check == PreflightCheck.VenvPresent)?.Value;
    }

    private static string CheckName(Requirement need)
    {
        return need.Value is null ? need.Check.ToString() : need.Check + " " + need.Value;
    }

    private static bool PythonMet(WslProbeReading reading, string lowest)
    {
        return reading.PythonVersion is not null && CompareVersions(reading.PythonVersion, lowest) >= 0;
    }

    private static string? PipFound(WslProbeReading reading, string venv, string requirement)
    {
        return RequirementPattern.TryPip(requirement, out string name, out _, out _)
            && reading.PipPackages.TryGetValue(venv, out IReadOnlyDictionary<string, string?>? names)
            && names.TryGetValue(name, out string? found)
            ? found
            : null;
    }

    private static bool PipMet(string requirement, string? found)
    {
        if (found is null || !RequirementPattern.TryPip(requirement, out _, out string comparer, out string version))
        {
            return false;
        }

        int order = CompareVersions(found, version);
        return comparer == "==" ? order == 0 : order >= 0;
    }

    /// <summary>Compares the leading numbers of each dotted part, so 3.12.3 is newer than 3.12 and 1.26.4rc1 reads as 1.26.4.</summary>
    private static int CompareVersions(string left, string right)
    {
        int[] a = NumbersOf(left);
        int[] b = NumbersOf(right);
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            int x = i < a.Length ? a[i] : 0;
            int y = i < b.Length ? b[i] : 0;
            if (x != y)
            {
                return x.CompareTo(y);
            }
        }

        return 0;
    }

    private static int[] NumbersOf(string version)
    {
        return version.Split('.')
            .Select(part => new string(part.TakeWhile(char.IsAsciiDigit).ToArray()))
            .TakeWhile(digits => digits.Length > 0)
            .Select(digits => int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0)
            .ToArray();
    }

    private static IReadOnlyList<string> NamesOf(string output)
    {
        return output.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToArray();
    }

    private static PreflightResult DotNet(PayloadItem item, Requirement need, Reading<IReadOnlyList<string>> runtimes)
    {
        string major = need.Value ?? "9";
        if (!runtimes.Finished)
        {
            return Late(item, need, ".NET " + major + " Desktop Runtime", runtimes.Error);
        }

        if (runtimes.Value!.Any(v => v.StartsWith(major + ".", StringComparison.Ordinal)))
        {
            return Ready(item, need);
        }

        return NotMet(item, need, "Needs the .NET " + major + " Desktop Runtime: not found on this computer.", new[]
        {
            new FixStep("Open PowerShell as administrator and type this.", "winget install Microsoft.DotNet.DesktopRuntime." + major),
            new FixStep("Wait for it to finish.", null),
            CheckAgain,
        }, true);
    }

    private static PreflightResult WebView2(PayloadItem item, Requirement need, Reading<string?> version)
    {
        if (!version.Finished)
        {
            return Late(item, need, "WebView2 Runtime", version.Error);
        }

        if (!string.IsNullOrEmpty(version.Value) && version.Value != "0.0.0.0")
        {
            return Ready(item, need);
        }

        return NotMet(item, need, "Needs the WebView2 Runtime: not found on this computer.", new[]
        {
            new FixStep("Open PowerShell as administrator and type this.", "winget install Microsoft.EdgeWebView2Runtime"),
            new FixStep("Wait for it to finish.", null),
            CheckAgain,
        }, true);
    }

    private static PreflightResult Wsl(PayloadItem item, Requirement need, string? wslExe, WslRun? status)
    {
        if (wslExe is null)
        {
            return NotMet(item, need, "Needs WSL2: not found on this computer.", WslInstall(), true);
        }

        if (status is not { Finished: true })
        {
            return NotMet(item, need, "WSL did not answer wsl --status within 15 seconds.", new[]
            {
                new FixStep("Restart the computer, then press Check again.", null),
                new FixStep("If it still does not answer, type this in PowerShell and read what it says.", "wsl --status"),
            }, false, late: true);
        }

        return status.ExitCode == 0
            ? Ready(item, need)
            : NotMet(item, need, "Needs WSL2: wsl.exe is here, but WSL is not set up.", WslInstall(), true);
    }

    private static PreflightResult Distribution(PayloadItem item, Requirement need, string? wslExe, WslRun? status, WslRun? distros)
    {
        if (wslExe is null || status is not { Finished: true, ExitCode: 0 })
        {
            return NotMet(item, need, "Needs a Linux distribution: WSL is not set up, so none can be listed. wsl --install sets up WSL and Ubuntu together.", WslInstall(), true);
        }

        if (distros is not { Finished: true })
        {
            return Late(item, need, "Linux distribution", "wsl -l -q did not answer within 15 seconds.");
        }

        bool any = distros.Output.Split('\n').Any(line => line.Trim().Length > 0);
        if (distros.ExitCode == 0 && any)
        {
            return Ready(item, need);
        }

        return NotMet(item, need, "Needs a Linux distribution: wsl -l -q lists none.", new[]
        {
            new FixStep("Type this in PowerShell to install Ubuntu.", "wsl --install -d Ubuntu"),
            new FixStep("Make a user name and password when it asks.", null),
            CheckAgain,
        }, false);
    }

    private static PreflightResult Port(PayloadItem item, Requirement need, Reading<IReadOnlyDictionary<int, IReadOnlyList<Holder>>> listeners, IReadOnlyList<PayloadItem> items, bool viaWsl)
    {
        string port = need.Value ?? string.Empty;
        if (!listeners.Finished)
        {
            return Late(item, need, "Port " + port, listeners.Error);
        }

        if (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
            || !listeners.Value!.TryGetValue(number, out IReadOnlyList<Holder>? holders))
        {
            return Ready(item, need);
        }

        // Only the tool itself on its own port counts as free (D5-01 3a.1).
        string own = Path.GetFileName(item.ProgramPath);
        Holder[] others = holders.Where(h => !h.File.Equals(own, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (others.Length == 0)
        {
            return Ready(item, need);
        }

        // For an item that needs WSL, wslrelay on its own port counts as the tool itself (D5-01 3b.1, open item 13).
        if (viaWsl && others.All(h => h.File.Equals(WslRelay, StringComparison.OrdinalIgnoreCase)))
        {
            return Ready(item, need, "held through WSL, most likely this tool's own backend");
        }

        string names = string.Join(", ", others.Select(h => NameOf(h, items)).Distinct());
        return NotMet(item, need, "Needs port " + port + ": in use by " + names + ".", new[]
        {
            new FixStep("Close " + names + ", then press Check again.", null),
            new FixStep("To see what holds the port, type this in PowerShell.", "Get-NetTCPConnection -LocalPort " + port + " -State Listen"),
        }, false);
    }

    private static PreflightResult Dongle(PayloadItem item, Requirement need, Reading<string?> present, bool seenInWsl)
    {
        if (!present.Finished)
        {
            return Late(item, need, "SDR dongle", present.Error);
        }

        if (present.Value is not null)
        {
            return Ready(item, need);
        }

        // Once usbipd has passed the dongle into WSL, Windows may no longer list it (D5-03 1c exit check 5).
        if (seenInWsl)
        {
            return Ready(item, need, "not listed by Windows, but visible inside WSL, most likely passed in through usbipd");
        }

        return NotMet(item, need, "SDR dongle: not plugged in. It can be plugged in after the install.", new[]
        {
            new FixStep("Plug the RTL-SDR dongle into a USB port.", null),
            CheckAgain,
        }, false);
    }

    private static FixStep[] WslInstall()
    {
        return new[]
        {
            new FixStep("Open PowerShell as administrator and type this.", "wsl --install"),
            new FixStep("Restart the computer when it finishes.", null),
            new FixStep("After the restart, make a user name and password when Ubuntu asks.", null),
            CheckAgain,
        };
    }

    private static PreflightResult Ready(PayloadItem item, Requirement need, string? note = null)
    {
        return new PreflightResult(item.Name, need.Check, PreflightState.Ready, note, Array.Empty<FixStep>(), false, need.Value);
    }

    private static PreflightResult NotMet(PayloadItem item, Requirement need, string reason, IReadOnlyList<FixStep> steps, bool admin, bool late = false)
    {
        PreflightState state = late || need.Level == RequirementLevel.WarnLater ? PreflightState.Warning : PreflightState.NotReady;
        return new PreflightResult(item.Name, need.Check, state, reason, steps, admin, need.Value);
    }

    private static PreflightResult Waiting(PayloadItem item, Requirement need, PreflightCheck on, string reason)
    {
        return new PreflightResult(item.Name, need.Check, PreflightState.WaitingOn, reason, Array.Empty<FixStep>(), false, need.Value, on);
    }

    private static PreflightResult Late(PayloadItem item, Requirement need, string what, string? error)
    {
        string reason = error is null
            ? what + ": the check did not finish in its time limit."
            : what + ": the check could not finish (" + error + ").";
        return NotMet(item, need, reason, new[] { CheckAgain }, false, late: true);
    }

    private static string NameOf(Holder holder, IReadOnlyList<PayloadItem> items)
    {
        PayloadItem? known = items.FirstOrDefault(i => Path.GetFileName(i.ProgramPath).Equals(holder.File, StringComparison.OrdinalIgnoreCase));
        return known?.Name ?? holder.Name;
    }

    private static Reading<T> Limited<T>(Func<T> read, TimeSpan limit)
    {
        Task<T> task = Task.Run(read);
        try
        {
            return task.Wait(limit) ? new Reading<T>(true, task.Result, null) : new Reading<T>(false, default, null);
        }
        catch (AggregateException ex)
        {
            return new Reading<T>(false, default, ex.InnerException?.Message ?? ex.Message);
        }
    }

    private static IReadOnlyList<string> ReadDesktopRuntimes()
    {
        var found = new List<string>();
        string arch = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        using (RegistryKey? key = machine.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\" + arch + @"\sharedfx\Microsoft.WindowsDesktop.App"))
        {
            if (key is not null)
            {
                found.AddRange(key.GetValueNames());
            }
        }

        string shared = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "shared", "Microsoft.WindowsDesktop.App");
        if (Directory.Exists(shared))
        {
            found.AddRange(Directory.GetDirectories(shared).Select(d => Path.GetFileName(d)));
        }

        return found;
    }

    private static string? ReadWebView2Version()
    {
        string path = @"SOFTWARE\Microsoft\EdgeUpdate\Clients\" + WebView2Client;
        (RegistryHive Hive, RegistryView View)[] places =
        {
            (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.CurrentUser, RegistryView.Default),
        };
        foreach (var (hive, view) in places)
        {
            using RegistryKey root = RegistryKey.OpenBaseKey(hive, view);
            using RegistryKey? key = root.OpenSubKey(path);
            if (key?.GetValue("pv") is string version && version.Length > 0 && version != "0.0.0.0")
            {
                return version;
            }
        }

        return null;
    }

    private static string? FindWsl()
    {
        string system = Environment.Is64BitProcess
            ? Environment.SystemDirectory
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Sysnative");
        string exe = Path.Combine(system, "wsl.exe");
        return File.Exists(exe) ? exe : null;
    }

    private static WslRun RunWsl(string exe, params string[] args)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        // wsl.exe writes UTF-16 unless asked for UTF-8; any stray nulls are removed below.
        info.Environment["WSL_UTF8"] = "1";
        try
        {
            using Process process = Process.Start(info)!;
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit((int)WslLimit.TotalMilliseconds))
            {
                // Stops only the wsl.exe this checker started; no distribution is touched.
                try
                {
                    process.Kill(true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    // It ended on its own.
                }

                return new WslRun(false, -1, string.Empty);
            }

            process.WaitForExit();
            return new WslRun(true, process.ExitCode, (output.Result + error.Result).Replace("\0", string.Empty));
        }
        catch (Win32Exception ex)
        {
            return new WslRun(true, -1, ex.Message);
        }
    }

    private static IReadOnlyDictionary<int, IReadOnlyList<Holder>> ReadListeners()
    {
        var pids = new Dictionary<int, HashSet<int>>();
        AddListeners(pids, AddressFamilyV4, RowSizeV4, PortOffsetV4, PidOffsetV4);
        AddListeners(pids, AddressFamilyV6, RowSizeV6, PortOffsetV6, PidOffsetV6);
        var holders = new Dictionary<int, Holder>();
        var result = new Dictionary<int, IReadOnlyList<Holder>>();
        foreach (var (port, owners) in pids)
        {
            result[port] = owners.Select(pid => holders.TryGetValue(pid, out Holder h) ? h : holders[pid] = HolderOf(pid)).ToArray();
        }

        return result;
    }

    private static void AddListeners(Dictionary<int, HashSet<int>> pids, int family, int rowSize, int portOffset, int pidOffset)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, TcpTableOwnerPidListener, 0);
            IntPtr table = Marshal.AllocHGlobal(size);
            try
            {
                uint code = GetExtendedTcpTable(table, ref size, false, family, TcpTableOwnerPidListener, 0);
                if (code == ErrorInsufficientBuffer)
                {
                    continue;
                }

                if (code != 0)
                {
                    throw new Win32Exception((int)code);
                }

                int count = Marshal.ReadInt32(table);
                for (int i = 0; i < count; i++)
                {
                    int row = 4 + (i * rowSize);
                    int raw = Marshal.ReadInt32(table, row + portOffset);
                    int port = ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF);
                    int pid = Marshal.ReadInt32(table, row + pidOffset);
                    if (!pids.TryGetValue(port, out HashSet<int>? set))
                    {
                        pids[port] = set = new HashSet<int>();
                    }

                    set.Add(pid);
                }

                return;
            }
            finally
            {
                Marshal.FreeHGlobal(table);
            }
        }

        throw new InvalidOperationException("the port list kept growing while it was read");
    }

    private static Holder HolderOf(int pid)
    {
        if (pid is 0 or 4)
        {
            return new Holder(string.Empty, "Windows (System)");
        }

        try
        {
            using Process process = Process.GetProcessById(pid);
            string name = process.ProcessName;
            string file = name + ".exe";
            try
            {
                string? path = process.MainModule?.FileName;
                if (path is not null)
                {
                    file = Path.GetFileName(path);
                    string? described = FileVersionInfo.GetVersionInfo(path).FileDescription;
                    if (!string.IsNullOrWhiteSpace(described))
                    {
                        name = described.Trim();
                    }
                }
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                // Another user's or an elevated process: its name is enough.
            }

            return new Holder(file, name);
        }
        catch (ArgumentException)
        {
            return new Holder(string.Empty, "process " + pid.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>The usbipd-win hardware id of the first RTL-SDR dongle Windows lists, for example 0bda:2838; null when none.</summary>
    private static string? ReadSdrId()
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (CM_Get_Device_ID_List_SizeW(out int size, "USB", CmFilterEnumerator | CmFilterPresent) != CrSuccess)
            {
                throw new InvalidOperationException("the USB device list could not be read");
            }

            char[] buffer = new char[size];
            int code = CM_Get_Device_ID_ListW("USB", buffer, size, CmFilterEnumerator | CmFilterPresent);
            if (code == CrBufferSmall)
            {
                continue;
            }

            if (code != CrSuccess)
            {
                throw new InvalidOperationException("the USB device list could not be read");
            }

            string[] ids = new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            string? sdr = SdrIds.FirstOrDefault(s => ids.Any(id => id.Contains(s, StringComparison.OrdinalIgnoreCase)));
            return sdr is null ? null : (sdr.Substring(4, 4) + ":" + sdr.Substring(13, 4)).ToLowerInvariant();
        }

        throw new InvalidOperationException("the USB device list kept growing while it was read");
    }

    private const int TcpTableOwnerPidListener = 3;
    private const uint ErrorInsufficientBuffer = 122;
    private const int AddressFamilyV4 = 2;
    private const int AddressFamilyV6 = 23;
    private const int RowSizeV4 = 24;
    private const int PortOffsetV4 = 8;
    private const int PidOffsetV4 = 20;
    private const int RowSizeV6 = 56;
    private const int PortOffsetV6 = 20;
    private const int PidOffsetV6 = 52;
    private const int CmFilterEnumerator = 0x1;
    private const int CmFilterPresent = 0x100;
    private const int CrSuccess = 0;
    private const int CrBufferSmall = 0x1A;

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int family, int tableClass, uint reserved);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_ID_List_SizeW(out int size, string filter, int flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_ID_ListW(string filter, char[] buffer, int size, int flags);

    /// <summary>One reading of this computer: Finished false means it ran past its limit or failed with Error.</summary>
    private readonly record struct Reading<T>(bool Finished, T? Value, string? Error);

    /// <summary>One wsl.exe run: Finished false means it ran past 15 seconds and was stopped.</summary>
    private sealed record WslRun(bool Finished, int ExitCode, string Output);

    /// <summary>A process listening on a port: its exe file name, and the name shown in a reason.</summary>
    private readonly record struct Holder(string File, string Name);

    /// <summary>What this run learned of WSL: SetUp when wsl --status answered 0; Names from wsl -l -q, empty when it lists none, null when it did not answer in time.</summary>
    private sealed record WslSide(string? Exe, WslRun? Status, WslRun? Distros, IReadOnlyList<string>? Names)
    {
        public bool SetUp => Exe is not null && Status is { Finished: true, ExitCode: 0 };
    }

    /// <summary>The questions for one distribution's probe, gathered from every item that runs there.</summary>
    private sealed class ProbeAsk
    {
        public bool Python { get; set; }

        public bool Dongle { get; set; }

        public HashSet<string> Apt { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Venvs { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<string>> Pip { get; } = new(StringComparer.Ordinal);
    }
}
