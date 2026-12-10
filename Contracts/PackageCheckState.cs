namespace Haki.Contracts;

/// <summary>
/// Where one package check stands on the package card. Owned by the package reader (P19), shared with the Tour page (P14).
/// </summary>
public enum PackageCheckState
{
    /// <summary>The check passed.</summary>
    Passed,

    /// <summary>The check failed; the checks after it are not run and Apply is not offered.</summary>
    Failed,

    /// <summary>An earlier check failed, so this one did not run.</summary>
    NotRun,

    /// <summary>The check is running now, for example pre-flight for the needs.</summary>
    Running,
}
