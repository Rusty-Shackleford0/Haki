namespace Haki.Contracts;

/// <summary>
/// One removal note shown on the Haki Powered tab, from a drop folder or dropped on the zone (D6-01 6.4,
/// 6.5), with Remove from Haki and Keep when open. Owned by the removal notes (P31), shared with the Haki
/// bridge (P14) and the Settings page (P16).
/// </summary>
/// <param name="Key">The note's full path as Haki found it. The page sends it back with Remove from Haki or Keep;
/// Haki acts only on a key it listed itself.</param>
/// <param name="FileName">The note's file name.</param>
/// <param name="Note">The note as read, or null when it could not be read as haki-remove 1.</param>
/// <param name="State">Open, Stale or Unreadable.</param>
/// <param name="Line">The line shown with the card: for Stale "an earlier removal note was set aside", for Unreadable the reason.</param>
public sealed record NoteCard(string Key, string FileName, RemovalNote? Note, NoteCard.Standing State, string Line)
{
    /// <summary>Where the note stands. Nested because only this card uses it.</summary>
    public enum Standing
    {
        /// <summary>Waiting on the operator's Remove from Haki or Keep.</summary>
        Open,

        /// <summary>A newer registration of the same name is in the same drop folder (D6-02 D6R3).</summary>
        Stale,

        /// <summary>Not readable as haki-remove 1; listed with its reason and never acted on.</summary>
        Unreadable,
    }
}
