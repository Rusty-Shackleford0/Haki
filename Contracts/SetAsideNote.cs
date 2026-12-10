using System;

namespace Haki.Contracts;

/// <summary>
/// A removal note Haki has set aside in its own data so it is not shown again: after Remove from Haki,
/// after Keep, or when stale (D6-01 6.5). The note file itself is not touched. A later note of the same
/// name with a different removedAt is a new note and shows. Owned by the removal notes (P31), kept by the
/// settings store (P3) in HakiSettings.NotesSetAside.
/// </summary>
/// <param name="Name">The tool's display name from the note.</param>
/// <param name="RemovedAt">The note's removedAt, which with the name says which note this was.</param>
/// <param name="Why">Removed, Kept or Stale.</param>
/// <param name="SetAsideAt">When Haki set it aside.</param>
public sealed record SetAsideNote(string Name, DateTimeOffset RemovedAt, SetAsideNote.Reason Why, DateTimeOffset SetAsideAt)
{
    /// <summary>Why the note was set aside. Nested because only this record uses it.</summary>
    public enum Reason
    {
        /// <summary>The operator chose Remove from Haki.</summary>
        Removed,

        /// <summary>The operator chose Keep.</summary>
        Kept,

        /// <summary>A registration of the same name, made after the note, was found in the same drop folder.</summary>
        Stale,
    }
}
