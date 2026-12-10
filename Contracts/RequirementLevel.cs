namespace Haki.Contracts;

/// <summary>
/// How an unmet need is shown. Owned by the pre-flight checker (P16), shared with the payload catalog (P3) and the Tour page (P14).
/// No level holds a payload install back: a tool with an unmet need still installs (D5-01 3a.2, operator 15:09).
/// Block is for tool packages only: a not ready Block need holds Apply back with its fix shown (D7-01 3.1 check 6);
/// the payload catalog (P3) refuses it, so payloads work exactly as in 1.3 (D7-02 D7B4).
/// </summary>
public enum RequirementLevel
{
    /// <summary>Shown as not ready, with the reason and the fix.</summary>
    Warn,

    /// <summary>Shown as a warning: the need can be met after the install, for example the SDR dongle plugged in later.</summary>
    WarnLater,

    /// <summary>Shown as not ready, and in a package it holds Apply back until it is met (D7-01 3.1 check 6).</summary>
    Block,
}
