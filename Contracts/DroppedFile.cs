namespace Haki.Contracts;

/// <summary>
/// One file dropped on the patch drop zone or picked with Choose files (D6-01 6.4), as the page carries it
/// to Haki. The page reads only files ending .haki-tool.json or .haki-remove.json; any other file comes by
/// name alone and is refused with a tool message. Haki never unpacks or runs a dropped file. Owned by the
/// tool importer (P27), shared with the Haki bridge (P14) and the removal notes (P31).
/// </summary>
/// <param name="FileName">The file's name as dropped.</param>
/// <param name="FileText">The file's text for the two kinds Haki takes, at most 25 MB; null for any other file.</param>
public sealed record DroppedFile(string FileName, string? FileText);
