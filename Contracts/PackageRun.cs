using System.Collections.Generic;

namespace Haki.Contracts;

/// <summary>
/// The run card of the current or last package Apply. Owned by the package runner (P21), shared with the bridge (P13)
/// and the Tour page (P14), which ends a finished run with the Joy line and "Open Haki Powered in Haki and press Check for new."
/// </summary>
/// <param name="Name">The package's tool name.</param>
/// <param name="Kind">New tool or update.</param>
/// <param name="Steps">One line per step, in order.</param>
/// <param name="Running">True while the Apply runs.</param>
/// <param name="Done">True when it has finished, whatever its outcome.</param>
/// <param name="Succeeded">True when every step finished.</param>
/// <param name="Changed">What changed on disk and was not put back, in plain words, one line each; on a failure it says what was put back.</param>
public sealed record PackageRun(
    string Name,
    PackageKind Kind,
    IReadOnlyList<PackageRunStep> Steps,
    bool Running,
    bool Done,
    bool Succeeded,
    IReadOnlyList<string> Changed);
