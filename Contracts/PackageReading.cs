namespace Haki.Contracts;

/// <summary>
/// One reading of a tool package: the card the page shows, and what the runner needs that the page never sees.
/// Owned by the package reader (P19), shared with the installer bridge (P13), which keeps the current one in memory,
/// and the package runner (P21), which reads the package again at Apply and acts only on its own new reading.
/// </summary>
/// <param name="Card">The package card, as the page shows it.</param>
/// <param name="Manifest">The manifest, once check 4 passed; null before that.</param>
/// <param name="Item">The package as a payload item, with its needs checked by the payload catalog's rules and .NET 9 and WebView2 added; null until check 6 passed its value checks.</param>
/// <param name="HakiDesktop">Full path of the Haki Desktop found by place; null when none was found.</param>
public sealed record PackageReading(PackageCard Card, PackageManifest? Manifest, PayloadItem? Item, string? HakiDesktop);
