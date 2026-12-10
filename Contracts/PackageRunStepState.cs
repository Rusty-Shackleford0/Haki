namespace Haki.Contracts;

/// <summary>
/// Where one Apply step stands on the run card. Owned by the package runner (P21), shared with the Tour page (P14).
/// </summary>
public enum PackageRunStepState
{
    /// <summary>Not reached yet.</summary>
    Waiting,

    /// <summary>Running now.</summary>
    Running,

    /// <summary>Finished.</summary>
    Done,

    /// <summary>Not needed for this package, for example Archive for a new tool.</summary>
    Skipped,

    /// <summary>It failed; the steps after it do not run and what was done is put back.</summary>
    Failed,

    /// <summary>It was done, then put back because a later step failed.</summary>
    Undone,
}
