using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CK.Configurator;

/// <summary>
/// The levels of a section, the nearest first: where the run time looks for a key of it, key by key (CK.ConfigurationReader's
/// reader, the options of a feature). The generic rule: a section below an anchor (a party: <c>"AppIdentity:Local"</c>,
/// <c>"AppIdentity:Remotes:{Name}"</c>, the same in a tenant <c>"AppIdentity:Tenants:{Name}"</c>) is looked up in the
/// anchor, then in the <c>"Defaults"</c> of each ancestor of the anchor (the nearest first), at the same path below the
/// anchor. Without anchor (a configurable singleton, a section of the host), the anchor is the App: its own "Defaults"
/// follows (the top-level "Defaults" is pulled by every configurable type). A section in a "Defaults" is looked up in the
/// "Defaults" above its owner. The central "Defaults:App" is merged under every App (a JSON merge: key by key too): each
/// level of an App is followed by its twin in "Defaults:App".
/// </summary>
static partial class EditorLevels
{
    // An App: "AppContexts:{Name}:App", "AppContexts:{Name}:Apps:{App}" or the central "Defaults:App".
    [GeneratedRegex( @"^(AppContexts:[^:]+:App|AppContexts:[^:]+:Apps:[^:]+|Defaults:App)(?::(.*))?$", RegexOptions.IgnoreCase )]
    private static partial Regex InApp();

    // The parties: the local party and the remotes, of the App or of a tenant.
    [GeneratedRegex( @"^AppIdentity(?::Tenants:[^:]+)?:(?:Local|Remotes:[^:]+)", RegexOptions.IgnoreCase )]
    private static partial Regex Anchor();

    /// <summary>
    /// Gets the levels of a section (the section itself first).
    /// </summary>
    /// <param name="path">The path of the section.</param>
    /// <returns>The paths of the section in its levels, the nearest first.</returns>
    public static IReadOnlyList<string> Of( string path )
    {
        var m = InApp().Match( path );
        if( !m.Success ) return [path];
        var app = m.Groups[1].Value;
        var relative = m.Groups[2].Value;
        if( relative.Length == 0 ) return [path];
        var levels = new List<string>();
        foreach( var level in RelativeLevels( relative ) )
        {
            Add( levels, app, level );
            // The central "Defaults:App" is the twin of an App.
            if( !app.Equals( "Defaults:App", StringComparison.OrdinalIgnoreCase ) ) Add( levels, "Defaults:App", level );
        }
        return levels;

        static void Add( List<string> levels, string app, string level )
        {
            var p = level.Length == 0 ? app : $"{app}:{level}";
            if( !levels.Contains( p, StringComparer.OrdinalIgnoreCase ) ) levels.Add( p );
        }
    }

    /// <summary>
    /// Gets whether a section is read by an App: it is in the App (its own "Defaults" included) or in the central
    /// <c>"Defaults:App"</c>, merged under every App.
    /// </summary>
    /// <param name="path">The path of the section.</param>
    /// <param name="appPath">The path of the App.</param>
    /// <returns>True when the App reads the section.</returns>
    public static bool IsReadBy( string path, string appPath )
    {
        var m = InApp().Match( path );
        if( !m.Success || m.Groups[2].Value.Length == 0 ) return false;
        var app = m.Groups[1].Value;
        return app.Equals( appPath, StringComparison.OrdinalIgnoreCase ) || app.Equals( "Defaults:App", StringComparison.OrdinalIgnoreCase );
    }

    // The levels of a path relative to its App, the nearest first.
    static IEnumerable<string> RelativeLevels( string relative )
    {
        var segments = relative.Split( ':' );
        // A section in a "Defaults": the "Defaults" above its owner.
        int defaults = Array.FindIndex( segments, s => s.Equals( "Defaults", StringComparison.OrdinalIgnoreCase ) );
        int owner;
        if( defaults >= 0 )
        {
            yield return relative;
            owner = defaults;
            var below = string.Join( ':', segments, defaults + 1, segments.Length - defaults - 1 );
            foreach( var l in Above( segments, owner, below ) ) yield return l;
            yield break;
        }
        var a = Anchor().Match( relative );
        if( a.Success && (a.Length == relative.Length || relative[a.Length] == ':') )
        {
            owner = a.Value.Split( ':' ).Length;
        }
        else
        {
            // No anchor: the App is the anchor, its own "Defaults" follows.
            owner = 0;
            yield return relative;
            yield return $"Defaults:{relative}";
            yield break;
        }
        var sub = string.Join( ':', segments, owner, segments.Length - owner );
        yield return relative;
        foreach( var l in Above( segments, owner, sub ) ) yield return l;
    }

    // The "Defaults" of the ancestors strictly above the first "count" segments, the nearest first, then the path below.
    static IEnumerable<string> Above( string[] segments, int count, string below )
    {
        for( int n = count - 1; n >= 0; --n )
        {
            var ancestor = string.Join( ':', segments, 0, n );
            var d = ancestor.Length == 0 ? "Defaults" : $"{ancestor}:Defaults";
            yield return below.Length == 0 ? d : $"{d}:{below}";
        }
    }
}
