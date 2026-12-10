using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Haki.Contracts;
using Haki.Settings;

namespace Haki.Powered;

/// <summary>
/// Lists the Uninstaller's removal notes and applies the stale note rule. Process P31 (D6-01 6.5, D6-02 D6R3, DR4).
/// A note marks its tool removed by the Uninstaller, with Remove from Haki and Keep; Haki never removes on its own.
/// A note is stale when the same drop folder holds a registration of the same name whose madeAt is later than the
/// note's removedAt: the tool was installed again. After either choice, or when stale, the note is set aside in
/// Haki's own data (HakiSettings.NotesSetAside); the note file itself is never written, moved or deleted.
/// </summary>
public sealed class RemovalNotes
{
    /// <summary>The line shown when a note went stale (D6-01 6.5).</summary>
    public const string StaleLine = "an earlier removal note was set aside";

    /// <summary>The start of the Key of a note dropped on the zone, which has no drop folder.</summary>
    public const string DroppedKeyStart = "dropped:";

    private readonly List<NoteCard> _cards = new();
    private readonly Dictionary<string, NoteCard> _dropped = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _stale = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every note card to show: drop folder notes in name order, then dropped ones.</summary>
    public IReadOnlyList<NoteCard> Cards => _cards.Concat(_dropped.Values).ToArray();

    /// <summary>Tool names whose note went stale in the last read; their rows carry StaleLine.</summary>
    public IReadOnlyCollection<string> StaleNames => _stale;

    /// <summary>Tool names with an open note: their rows show removed by the Uninstaller.</summary>
    public IReadOnlyCollection<string> RemovedNames => Cards
        .Where(card => card.State == NoteCard.Standing.Open && card.Note is not null)
        .Select(card => card.Note!.Name)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Takes the files the drop folder reader found. Notes already set aside are left out. Returns the notes that went
    /// stale now, for the settings store to keep, so they are not shown again.
    /// </summary>
    public IReadOnlyList<SetAsideNote> Take(IReadOnlyList<FoundFile> found, HakiSettings settings, DateTimeOffset now)
    {
        _cards.Clear();
        _stale.Clear();
        var setAside = new List<SetAsideNote>();
        foreach (FoundFile file in found.Where(file => file.Kind == FoundFileKind.RemovalNote))
        {
            NoteCard card = Read(file.Path, file.FileName, file.Text, file.Problem);
            if (card.Note is not RemovalNote note)
            {
                _cards.Add(card);
                continue;
            }

            if (IsSetAside(settings, note))
            {
                continue;
            }

            if (IsStale(note, file, found))
            {
                _stale.Add(note.Name);
                setAside.Add(new SetAsideNote(note.Name, note.RemovedAt, SetAsideNote.Reason.Stale, now));
                _cards.Add(card with { State = NoteCard.Standing.Stale, Line = StaleLine });
                continue;
            }

            _cards.Add(card);
        }

        foreach (string key in _dropped.Where(pair => pair.Value.Note is RemovalNote note && IsSetAside(settings, note)).Select(pair => pair.Key).ToArray())
        {
            _dropped.Remove(key);
        }

        return setAside;
    }

    /// <summary>Opens a removal note dropped on the zone as a card (D6-01 6.4). A note already set aside says so and offers nothing.</summary>
    public NoteCard AddDropped(DroppedFile file, HakiSettings settings)
    {
        string key = DroppedKeyStart + file.FileName;
        NoteCard card = Read(key, file.FileName, file.FileText, "The file came without its text.");
        if (card.Note is RemovalNote note && IsSetAside(settings, note))
        {
            card = card with { State = NoteCard.Standing.Stale, Line = "This removal note was set aside before; nothing to do." };
        }

        _dropped[key] = card;
        return card;
    }

    /// <summary>The open note card with this Key, or null. Haki acts only on a key it listed itself.</summary>
    public NoteCard? FindOpen(string key)
    {
        NoteCard? card = _cards.FirstOrDefault(listed => listed.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? (_dropped.TryGetValue(key, out NoteCard? dropped) ? dropped : null);
        return card is { State: NoteCard.Standing.Open, Note: not null } ? card : null;
    }

    /// <summary>Takes a card off the list after Remove from Haki or Keep.</summary>
    public void Close(string key)
    {
        _cards.RemoveAll(card => card.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        _dropped.Remove(key);
    }

    /// <summary>The settings with this note set aside, for the settings store to save.</summary>
    public static HakiSettings SetAside(HakiSettings settings, RemovalNote note, SetAsideNote.Reason why, DateTimeOffset now)
    {
        return SetAside(settings, new[] { new SetAsideNote(note.Name, note.RemovedAt, why, now) });
    }

    /// <summary>The settings with these notes set aside, for the settings store to save.</summary>
    public static HakiSettings SetAside(HakiSettings settings, IReadOnlyList<SetAsideNote> notes)
    {
        return settings with { NotesSetAside = (settings.NotesSetAside ?? Array.Empty<SetAsideNote>()).Concat(notes).ToArray() };
    }

    /// <summary>Reads one note as haki-remove 1. A note that cannot be read that way is Unreadable, with its reason, and is never acted on.</summary>
    public static NoteCard Read(string key, string fileName, string? text, string problem)
    {
        if (text is null)
        {
            return Unreadable(key, fileName, problem);
        }

        if (Encoding.UTF8.GetByteCount(text) > DropFolderReader.MaxFileBytes)
        {
            return Unreadable(key, fileName, "The file is larger than 25 MB.");
        }

        RemovalNote? note;
        try
        {
            note = JsonSerializer.Deserialize<RemovalNote>(text, SettingsStore.Json);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return Unreadable(key, fileName, $"It is not a removal note ({ex.Message}).");
        }

        if (note is null || note.Format != RemovalNote.FormatName || note.FormatVersion != RemovalNote.CurrentFormatVersion)
        {
            return Unreadable(key, fileName, $"It must be format \"{RemovalNote.FormatName}\" version {RemovalNote.CurrentFormatVersion}.");
        }

        if (string.IsNullOrWhiteSpace(note.Name) || note.RemovedAt == default)
        {
            return Unreadable(key, fileName, "It has no tool name or no removedAt.");
        }

        return new NoteCard(key, fileName, note, NoteCard.Standing.Open, string.Empty);
    }

    private static bool IsSetAside(HakiSettings settings, RemovalNote note)
    {
        return (settings.NotesSetAside ?? Array.Empty<SetAsideNote>()).Any(aside =>
            aside.Name.Equals(note.Name, StringComparison.OrdinalIgnoreCase) && aside.RemovedAt == note.RemovedAt);
    }

    private static bool IsStale(RemovalNote note, FoundFile noteFile, IReadOnlyList<FoundFile> found)
    {
        foreach (FoundFile file in found.Where(file =>
            file.Kind == FoundFileKind.Registration
            && file.Text is not null
            && file.Folder.Equals(noteFile.Folder, StringComparison.OrdinalIgnoreCase)
            && file.Stem.Equals(noteFile.Stem, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                ToolRegistration? registration = JsonSerializer.Deserialize<ToolRegistration>(file.Text!, SettingsStore.Json);
                if (registration is not null && registration.MadeAt > note.RemovedAt)
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                // A registration that cannot be read does not make the note stale; the registry lists it with its reason.
            }
        }

        return false;
    }

    private static NoteCard Unreadable(string key, string fileName, string reason)
    {
        return new NoteCard(key, fileName, null, NoteCard.Standing.Unreadable, reason);
    }
}
