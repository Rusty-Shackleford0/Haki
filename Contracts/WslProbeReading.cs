using System.Collections.Generic;

namespace Haki.Contracts;

/// <summary>
/// What the one fixed read only probe found inside one distribution, in one wsl.exe run (D5-01 3b.3). Owned by the WSL probe
/// (P16, Install/WslProbe.cs), shared with the pre-flight checker (P16), which turns it into one row per need.
/// Declared at Contracts phase open. The probe writes nothing and installs nothing (D5-02 DR7).
/// </summary>
/// <param name="Distribution">The distribution the probe ran in, as wsl -l -q lists it; null when it ran in the default distribution.</param>
/// <param name="Finished">True when the probe answered within its 30 second limit.</param>
/// <param name="Error">Why the probe gave no reading, in plain words; null when it finished.</param>
/// <param name="PythonVersion">What python3 --version reported, for example "3.12.3"; null when python3 was not found.</param>
/// <param name="AptPackages">Each apt package asked about, with its installed version; null for one dpkg-query does not read as installed.</param>
/// <param name="Venvs">Each venv folder asked about, true when its bin/python exists.</param>
/// <param name="PipPackages">For each venv folder asked about, each pip package with the version that venv's Python reports; null for one not found or when the venv is missing.</param>
/// <param name="DongleVisible">True when a USB device with the RTL-SDR ids is visible inside the distribution.</param>
public sealed record WslProbeReading(
    string? Distribution,
    bool Finished,
    string? Error,
    string? PythonVersion,
    IReadOnlyDictionary<string, string?> AptPackages,
    IReadOnlyDictionary<string, bool> Venvs,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> PipPackages,
    bool DongleVisible);
