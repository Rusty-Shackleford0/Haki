namespace Haki.Contracts;

/// <summary>
/// The pre-flight checks: the six of D5-01 3a.1 (1.2) and the six inside WSL of D5-01 3b.1 (1.3). Owned by the pre-flight checker (P16),
/// shared with the payload catalog (P3), the WSL probe (P16), the bridge (P13) and the Tour page (P14).
/// Every check only reads (D5-02 DR7). The checks inside WSL run in the distribution the item names with NamedDistribution,
/// or in the default distribution when it names none, and build on each other as D5-01 3b.2 orders them.
/// </summary>
public enum PreflightCheck
{
    /// <summary>Microsoft.WindowsDesktop.App 9.x among the shared runtimes on this computer.</summary>
    DotNetDesktopRuntime,

    /// <summary>The WebView2 Runtime's install record.</summary>
    WebView2Runtime,

    /// <summary>wsl.exe found, and wsl --status answers within 15 seconds.</summary>
    WslPresent,

    /// <summary>wsl -l -q lists one or more Linux distributions. Kept for items that name no distribution (D5-01 3b.1).</summary>
    WslDistribution,

    /// <summary>Nothing listening on the tool's register port (D5-01 2a), or only that tool itself; for an item that needs WSL, wslrelay on that port counts as the tool (D5-01 3b.1).</summary>
    PortFree,

    /// <summary>A USB device with the RTL-SDR vendor and product ids present on Windows.</summary>
    SdrDongle,

    /// <summary>wsl -l -q lists the exact distribution name the item gives, for example Ubuntu-24.04.</summary>
    NamedDistribution,

    /// <summary>python3 --version in that distribution reports at least the version the item gives, for example 3.12.</summary>
    PythonVersion,

    /// <summary>dpkg-query in that distribution reads the one package the item gives as installed, for example python3-venv. May repeat, one value each.</summary>
    AptPackage,

    /// <summary>The bin/python of the venv folder the item gives exists in that distribution, for example ~/.venvs/scanner-whacker.</summary>
    VenvPresent,

    /// <summary>The version the venv's Python reports for the package meets the one requirement the item gives, for example pyrtlsdr==0.3.0. May repeat, one value each.</summary>
    PipPackage,

    /// <summary>A USB device with the RTL-SDR ids is visible inside that distribution.</summary>
    DongleInWsl,
}
