using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Haki.Contracts;

namespace Haki.Packages;

/// <summary>
/// The one fixed read only probe per distribution (D5-01 3b.3), part of the pre-flight checker (P16). One wsl.exe run:
/// wsl.exe [-d name] --cd ~ --exec /bin/sh -s followed by the questions as separate arguments. The script below goes in on
/// standard input and is the installer's own; no value from the payload is ever written into it (D5-02 DR10). Every value
/// is checked again against <see cref="RequirementPattern"/> before it becomes an argument. The script only reads:
/// python3 --version, dpkg-query, the venv's own Python asked for a package version with -I -B (no bytecode written),
/// and the USB device ids under /sys. It writes nothing and installs nothing. Running it starts the distribution when it
/// is stopped; WSL stops it again when idle, and that is the only change it can cause (D5-02 DR7).
/// </summary>
public static class WslProbe
{
    /// <summary>The probe's time limit, 30 seconds (D5-02 DR7).</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    // POSIX sh, joined with LF so the C# file's own line ends never reach Linux.
    // Arguments come in groups: python | apt <package> | venv <folder> | pip <folder> <package> | dongle.
    private static readonly string Script = string.Join("\n", new[]
    {
        "set -u",
        "H=\"${HOME:-}\"",
        "[ -n \"$H\" ] || H=\"$(getent passwd \"$(id -un)\" | cut -d: -f6)\"",
        "home() { case \"$1\" in '~/'*) printf '%s/%s' \"$H\" \"${1#??}\" ;; *) printf '%s' \"$1\" ;; esac; }",
        "while [ \"$#\" -gt 0 ]; do",
        "  case \"$1\" in",
        "    python)",
        "      v=''",
        "      if command -v python3 >/dev/null 2>&1; then v=\"$(python3 --version </dev/null 2>&1 | cut -d' ' -f2)\"; fi",
        "      echo \"python ${v:--}\"",
        "      shift ;;",
        "    apt)",
        "      s=\"$(dpkg-query -W -f='${Status}|${Version}' \"$2\" </dev/null 2>/dev/null)\"",
        "      case \"$s\" in 'install ok installed|'*) echo \"apt $2 ${s#*|}\" ;; *) echo \"apt $2 -\" ;; esac",
        "      shift 2 ;;",
        "    venv)",
        "      p=\"$(home \"$2\")\"",
        "      if [ -x \"$p/bin/python\" ]; then echo \"venv $2 1\"; else echo \"venv $2 0\"; fi",
        "      shift 2 ;;",
        "    pip)",
        "      p=\"$(home \"$2\")\"",
        "      v=''",
        "      if [ -x \"$p/bin/python\" ]; then v=\"$(\"$p/bin/python\" -I -B -c 'import sys, importlib.metadata as m; print(next((d.version for d in m.distributions(name=sys.argv[1])), \"\"))' \"$3\" </dev/null 2>/dev/null)\"; fi",
        "      echo \"pip $2 $3 ${v:--}\"",
        "      shift 3 ;;",
        "    dongle)",
        "      f=0",
        "      for d in /sys/bus/usb/devices/*; do",
        "        [ -r \"$d/idVendor\" ] && [ -r \"$d/idProduct\" ] || continue",
        "        read -r vv < \"$d/idVendor\"; read -r pp < \"$d/idProduct\"",
        "        if [ \"$vv\" = 0bda ] && { [ \"$pp\" = 2838 ] || [ \"$pp\" = 2832 ]; }; then f=1; fi",
        "      done",
        "      echo \"dongle $f\"",
        "      shift ;;",
        "    *) echo \"bad $1\"; exit 3 ;;",
        "  esac",
        "done",
        "echo end",
        string.Empty,
    });

    /// <summary>
    /// Asks one distribution every question in one run. distribution null means the default distribution.
    /// pip maps each venv folder to the package names asked about in it. Never throws.
    /// </summary>
    public static WslProbeReading Read(
        string wslExe,
        string? distribution,
        bool python,
        IReadOnlyCollection<string> apt,
        IReadOnlyCollection<string> venvs,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> pip,
        bool dongle)
    {
        var args = new List<string>();
        if (python)
        {
            args.Add("python");
        }

        foreach (string package in apt.Where(RequirementPattern.IsName))
        {
            args.Add("apt");
            args.Add(package);
        }

        foreach (string venv in venvs.Where(RequirementPattern.IsVenv))
        {
            args.Add("venv");
            args.Add(venv);
        }

        foreach (var (venv, names) in pip)
        {
            if (!RequirementPattern.IsVenv(venv))
            {
                continue;
            }

            foreach (string name in names.Where(RequirementPattern.IsName))
            {
                args.Add("pip");
                args.Add(venv);
                args.Add(name);
            }
        }

        if (dongle)
        {
            args.Add("dongle");
        }

        if (distribution is not null && !RequirementPattern.IsName(distribution))
        {
            return Failed(distribution, "the distribution name did not pass its check");
        }

        var info = new ProcessStartInfo(wslExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (distribution is not null)
        {
            info.ArgumentList.Add("-d");
            info.ArgumentList.Add(distribution);
        }

        info.ArgumentList.Add("--cd");
        info.ArgumentList.Add("~");
        info.ArgumentList.Add("--exec");
        info.ArgumentList.Add("/bin/sh");
        info.ArgumentList.Add("-s");
        foreach (string arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        // wsl.exe's own messages come as UTF-16 unless asked for UTF-8; any stray nulls are removed below.
        info.Environment["WSL_UTF8"] = "1";
        string output;
        try
        {
            using Process process = Process.Start(info)!;
            Task<string> read = process.StandardOutput.ReadToEndAsync();
            Task<string> error = process.StandardError.ReadToEndAsync();
            process.StandardInput.Write(Script);
            process.StandardInput.Close();
            if (!process.WaitForExit((int)Limit.TotalMilliseconds))
            {
                // Stops only the wsl.exe this probe started.
                try
                {
                    process.Kill(true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    // It ended on its own.
                }

                return Failed(distribution, null);
            }

            process.WaitForExit();
            output = (read.Result + "\n" + error.Result).Replace("\0", string.Empty);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or System.IO.IOException)
        {
            return Failed(distribution, ex.Message);
        }

        return Parse(distribution, output);
    }

    private static WslProbeReading Parse(string? distribution, string output)
    {
        string? pythonVersion = null;
        var aptFound = new Dictionary<string, string?>(StringComparer.Ordinal);
        var venvFound = new Dictionary<string, bool>(StringComparer.Ordinal);
        var pipFound = new Dictionary<string, Dictionary<string, string?>>(StringComparer.Ordinal);
        bool dongleVisible = false;
        bool ended = false;
        string? firstOther = null;

        foreach (string raw in output.Split('\n'))
        {
            string line = raw.Trim();
            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                continue;
            }

            switch (parts[0])
            {
                case "python" when parts.Length == 2:
                    pythonVersion = Found(parts[1]);
                    break;
                case "apt" when parts.Length == 3:
                    aptFound[parts[1]] = Found(parts[2]);
                    break;
                case "venv" when parts.Length == 3:
                    venvFound[parts[1]] = parts[2] == "1";
                    break;
                case "pip" when parts.Length == 4:
                    if (!pipFound.TryGetValue(parts[1], out Dictionary<string, string?>? names))
                    {
                        pipFound[parts[1]] = names = new Dictionary<string, string?>(StringComparer.Ordinal);
                    }

                    names[parts[2]] = Found(parts[3]);
                    break;
                case "dongle" when parts.Length == 2:
                    dongleVisible = parts[1] == "1";
                    break;
                case "end" when parts.Length == 1:
                    ended = true;
                    break;
                default:
                    firstOther ??= line;
                    break;
            }
        }

        if (!ended)
        {
            return Failed(distribution, firstOther ?? "the probe gave no answer");
        }

        return new WslProbeReading(
            distribution,
            true,
            null,
            pythonVersion,
            aptFound,
            venvFound,
            pipFound.ToDictionary(p => p.Key, p => (IReadOnlyDictionary<string, string?>)p.Value, StringComparer.Ordinal),
            dongleVisible);
    }

    private static string? Found(string value)
    {
        return value == "-" ? null : value;
    }

    private static WslProbeReading Failed(string? distribution, string? error)
    {
        return new WslProbeReading(
            distribution,
            false,
            error,
            null,
            new Dictionary<string, string?>(),
            new Dictionary<string, bool>(),
            new Dictionary<string, IReadOnlyDictionary<string, string?>>(),
            false);
    }
}
