using System;
using Microsoft.Web.WebView2.Core;

namespace Haki.Contracts;

/// <summary>
/// One allow the operator gave a site on the browse view. Owned by site permissions (P12).
/// Session grants are held in memory only; 25 day grants are kept in HakiSettings.KeptPermissions.
/// </summary>
/// <param name="Site">The site's origin: scheme, host and port, for example "https://example.org".</param>
/// <param name="Kind">The permission asked for, for example Camera.</param>
/// <param name="GrantedAt">When the operator allowed it.</param>
/// <param name="Lasts">How long the allow lasts.</param>
public sealed record PermissionGrant(
    string Site,
    CoreWebView2PermissionKind Kind,
    DateTimeOffset GrantedAt,
    PermissionGrant.Span Lasts)
{
    /// <summary>How long a grant lasts. Nested because only grants use it.</summary>
    public enum Span
    {
        Session,
        Days25,
    }
}
