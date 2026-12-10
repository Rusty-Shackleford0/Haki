namespace Haki.Contracts;

/// <summary>
/// The result of one check, as the Pre-flight card row shows it (D5-01 3a.2, 3b.2). Owned by the pre-flight checker (P16),
/// shared with the bridge (P13), the install runner (P12) and the Tour page (P14).
/// </summary>
public enum PreflightState
{
    /// <summary>Shown as ready.</summary>
    Ready,

    /// <summary>Shown as not ready: a Warn need is unmet.</summary>
    NotReady,

    /// <summary>Shown as warning: a WarnLater need is unmet, or the check could not finish in its time limit.</summary>
    Warning,

    /// <summary>Shown as waiting on: an earlier need in the chain of D5-01 3b.2 is not ready, so this one is not read and has no fix of its own.</summary>
    WaitingOn,
}
