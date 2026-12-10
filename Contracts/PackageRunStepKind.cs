namespace Haki.Contracts;

/// <summary>
/// The steps of one package Apply, in order (D7-01 section 4). Owned by the package runner (P21), shared with the Tour page (P14).
/// </summary>
public enum PackageRunStepKind
{
    /// <summary>Every check of D7-01 3.1 again, on the file as it is now.</summary>
    CheckAgain,

    /// <summary>For an update: Programs\&lt;name&gt;, &lt;name&gt;.lnk and its registration moved into Archive by the archive name rule.</summary>
    Archive,

    /// <summary>Into Programs\.&lt;name&gt;.unpacking, every path checked again, then renamed to Programs\&lt;name&gt;.</summary>
    Unpack,

    /// <summary>The fingerprint of the unpacked folder, which must equal the manifest.</summary>
    Fingerprint,

    /// <summary>Registrations\&lt;name&gt;.haki-tool.json by the registration writer (P10).</summary>
    Registration,

    /// <summary>&lt;name&gt;.lnk at the top of Haki Desktop by the shortcut maker (P11).</summary>
    Shortcut,

    /// <summary>From Haki 1.2: the registration just written, imported into Haki with every H-01 11.2 check, so the tool shows Matched with no second click (D8R6). Haki's package runner (P34) only.</summary>
    Import,
}
