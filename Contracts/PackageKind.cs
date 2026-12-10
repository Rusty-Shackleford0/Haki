namespace Haki.Contracts;

/// <summary>
/// What a package would do to Haki Desktop (D7-01 3.2). Owned by the package reader (P19), shared with the package
/// runner (P21), the bridge (P13) and the Tour page (P14). Decided by Programs\&lt;name&gt; and its fingerprint on disk.
/// </summary>
public enum PackageKind
{
    /// <summary>No Programs\&lt;name&gt; folder yet: Apply installs it.</summary>
    NewTool,

    /// <summary>Programs\&lt;name&gt; is there with another fingerprint: Apply archives it, then installs the package.</summary>
    Update,

    /// <summary>Programs\&lt;name&gt; already has the package's fingerprint: no Apply is offered (D7-01 open item 4).</summary>
    SameAsInstalled,
}
