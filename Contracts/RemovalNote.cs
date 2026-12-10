using System;

namespace Haki.Contracts;

/// <summary>
/// One removal note, "&lt;name&gt;.haki-remove.json", format haki-remove 1, as Uninstaller 1.0 writes it
/// (D6-01 5.7 and 6.5, D6-02 DR4): web JSON names, version and fingerprint empty strings when the archived
/// registration had none, archivedTo relative to Haki Desktop. Haki reads it and never writes, moves or
/// deletes it. Owned by the removal notes (P31).
/// </summary>
/// <param name="Format">Always "haki-remove" (FormatName).</param>
/// <param name="FormatVersion">Always 1 (CurrentFormatVersion).</param>
/// <param name="Name">The tool's display name, as in its registration.</param>
/// <param name="Version">Copied from the registration the Uninstaller archived; may be empty.</param>
/// <param name="Fingerprint">Copied from the registration the Uninstaller archived; may be empty.</param>
/// <param name="RemovedAt">When the note was written, with offset. A registration of the same name made later makes the note stale (D6-02 D6R3).</param>
/// <param name="ArchivedTo">The archive folder name, relative to Haki Desktop, for example "Archive\Quill ++ 20261117-2330".</param>
public sealed record RemovalNote(
    string Format,
    int FormatVersion,
    string Name,
    string Version,
    string Fingerprint,
    DateTimeOffset RemovedAt,
    string ArchivedTo)
{
    /// <summary>The value of Format in every removal note.</summary>
    public const string FormatName = "haki-remove";

    /// <summary>The only FormatVersion Haki 1.1 reads.</summary>
    public const int CurrentFormatVersion = 1;
}
