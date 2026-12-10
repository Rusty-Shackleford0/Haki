using System;

namespace Haki.Contracts;

/// <summary>
/// One file the drop folder reader found in a drop folder, read at start, on Check for new, or when the
/// Haki Powered tab opens (D6-01 6.2). Haki only reads it; nothing is written into a drop folder.
/// Owned by the drop folder reader (P30), shared with the tool registry (P26), the tool importer (P27)
/// and the removal notes (P31).
/// </summary>
/// <param name="Path">The file's full path, as found.</param>
/// <param name="Folder">The drop folder it was found in, as a full path.</param>
/// <param name="FileName">The file's name, for example "Quill ++.haki-tool.json".</param>
/// <param name="Stem">The name before the ending, for example "Quill ++". Files of the same stem in the same folder belong to one tool.</param>
/// <param name="Kind">Registration or RemovalNote.</param>
/// <param name="LastWritten">When the file was last written, as the disk reports it.</param>
/// <param name="Text">The file's text, or null when it could not be read or was too large.</param>
/// <param name="Problem">Plain words when Text is null; empty otherwise.</param>
public sealed record FoundFile(
    string Path,
    string Folder,
    string FileName,
    string Stem,
    FoundFileKind Kind,
    DateTimeOffset LastWritten,
    string? Text,
    string Problem);
