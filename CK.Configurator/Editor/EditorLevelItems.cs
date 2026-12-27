using System;
using System.Collections.Generic;
using System.Linq;
using CatalogModel = CK.Configurator.Catalog.Catalog;

namespace CK.Configurator;

/// <summary>
/// The items of a level (M1-M3, S18): the configurable types of its kind (the features of a party, the options of a
/// feature, the same for a client) that are in the set of the App or excluded from it, with their state, then the ones
/// that another package brings (state "Package"). A party lists the features of its side only: a local party never has
/// a feature of the remotes, a remote never has a feature of the local parties.
/// What a level inherits is found in its levels (<see cref="EditorLevels"/>: its "Defaults" above, the central
/// "Defaults:App"), as the run time finds it: the client only shows it.
/// </summary>
static class EditorLevelItems
{
    /// <summary>
    /// Gets the kind of the configurable types that a level edits.
    /// </summary>
    /// <param name="levelKind">"Features", "ClientFeatures", "Options" or "ClientOptions".</param>
    /// <returns>The kind of the types ("PartyFeature"...), null for an unknown level kind.</returns>
    public static string? TypeKindOf( string levelKind ) => levelKind switch
    {
        "Features" => "PartyFeature",
        "ClientFeatures" => "PartyClientFeature",
        "Options" => "PartyFeatureOption",
        "ClientOptions" => "PartyClientFeatureOption",
        _ => null
    };

    /// <summary>
    /// Computes the items of a level.
    /// </summary>
    /// <param name="nodes">The properties of the view (its removed and absent ones are ignored).</param>
    /// <param name="catalog">The catalog.</param>
    /// <param name="set">The set of the App of the level, null when it has none (all the types of the kind are items).</param>
    /// <param name="path">The path of the level (a party, a "Defaults", a client, a feature).</param>
    /// <param name="typeKind">The kind of the configurable types (<see cref="TypeKindOf"/>).</param>
    /// <param name="ownerTypeName">For the options of a feature, the full name of the type of the feature.</param>
    /// <returns>The items: by name, the excluded ones, then the ones of another package, last.</returns>
    public static IReadOnlyList<EditorLevelItem> Compute( IReadOnlyList<EditorNodeData> nodes,
                                                          CatalogModel catalog,
                                                          EditorAppSet? set,
                                                          string path,
                                                          string typeKind,
                                                          string? ownerTypeName )
    {
        var byPath = new Dictionary<string, EditorNodeData>( StringComparer.OrdinalIgnoreCase );
        foreach( var n in nodes )
        {
            // An implicit property is not written: a feature active without being written comes from a level or its type.
            if( n.Origin != EditorTree.RemovedOrigin && n.Kind != EditorAnnotations.AbsentKind && n.Kind != EditorAppSets.ImplicitKind ) byPath.TryAdd( n.Path, n );
        }
        // Without a computed set, every type of the kind is an item.
        var inSet = set?.Result != null ? new HashSet<string>( set.ConfigurableTypes, StringComparer.Ordinal ) : null;
        var excluded = new Dictionary<string, EditorExcludedType>( StringComparer.Ordinal );
        foreach( var e in set?.ExcludedConfigurableTypes ?? [] ) excluded.TryAdd( e.TypeName, e );
        var result = new List<(string Name, EditorLevelItem Item)>();
        // The side of a party: its features are the ones of its side and the ones of every party ("Party").
        var side = typeKind != "PartyFeature"
                    ? null
                    : path.EndsWith( ":Local", StringComparison.OrdinalIgnoreCase )
                        ? "Local"
                        : System.Text.RegularExpressions.Regex.IsMatch( path, ":Remotes:[^:]+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase )
                            ? "Remote"
                            : null;
        // The options enabled by default that a requirement disables, as the checker finds them (in a party or a client:
        // a "Defaults" is not a scope, its items say what it gives). The checker reads what is written, and the features
        // active without being written in the party of the App of the level.
        var disabled = typeKind is "PartyFeatureOption" or "PartyClientFeatureOption"
                        ? ConfigurationChecker.DisabledOptions( nodes.Where( n => n.Origin != EditorTree.RemovedOrigin
                                                                                  && n.Kind != EditorAnnotations.AbsentKind
                                                                                  && n.Kind != EditorAppSets.ImplicitKind ).ToList(),
                                                                catalog,
                                                                set != null ? EditorAppSets.ImplicitFeatures( nodes, [set], catalog ) : null )
                                              .Where( d => d.LevelPath.Equals( path, StringComparison.OrdinalIgnoreCase ) )
                                              .GroupBy( d => d.TypeName, StringComparer.Ordinal )
                                              .ToDictionary( g => g.Key, g => g.First().Requirement, StringComparer.Ordinal )
                        : null;
        // The client features that the ones of the client require: they are on without being written.
        var requiredBy = typeKind == "PartyClientFeature" && EditorRequirements.IsClient( path )
                            ? EditorRequirements.RequiredClientFeatures( catalog, byPath.Values.Where( n => n.Path.Length > path.Length
                                                                                                            && n.Path.StartsWith( path + ":", StringComparison.OrdinalIgnoreCase )
                                                                                                            && n.Path.IndexOf( ':', path.Length + 1 ) < 0 ) )
                                                .ToDictionary( r => r.Type.FullName, r => r.RequiredBy, StringComparer.Ordinal )
                            : null;
        var seen = new HashSet<string>( StringComparer.Ordinal );
        foreach( var t in catalog.Packages.SelectMany( p => p.Types ) )
        {
            if( t.Configurable is not { } c || c.Kind != typeKind || !seen.Add( t.FullName ) ) continue;
            if( ownerTypeName != null && !t.OptionOwners.Contains( ownerTypeName, StringComparer.Ordinal ) ) continue;
            if( side != null && c.ParentSectionKind != null && c.ParentSectionKind != "Party" && c.ParentSectionKind != side ) continue;
            var x = excluded.GetValueOrDefault( t.FullName );
            var key = $"{path}:{c.Name}";
            if( inSet != null && !inSet.Contains( t.FullName ) && x == null )
            {
                // Another package brings it: the App must reference it (its local code is the one of another App).
                if( catalog.FindType( t.FullName ) is { } found && !found.Package.IsLocal )
                {
                    result.Add( (c.Name, new EditorLevelItem( t.FullName, "Package", "Type", null, false, null )) );
                }
                continue;
            }
            // The nearest level above that writes it (a value or a section), as the run time looks it up.
            var inherited = EditorLevels.Of( key ).Skip( 1 )
                                        .Select( l => byPath.GetValueOrDefault( l ) )
                                        .FirstOrDefault( n => n != null && n.Kind != "Null" );
            bool inheritedOn = inherited != null ? IsOn( inherited ) : c.OptOut;
            var required = EditorRequirements.Of( t, catalog ).Select( r => r.DisplayName ).ToList();
            IReadOnlyList<string> requires = required.Count > 0 ? required : Array.Empty<string>();
            if( x != null )
            {
                result.Add( (c.Name, new EditorLevelItem( t.FullName, "Excluded", "Type", null, inheritedOn, x.Entry ) { Requires = requires }) );
                continue;
            }
            var own = byPath.GetValueOrDefault( key );
            bool on = own != null ? IsOn( own ) : inheritedOn;
            var item = own != null
                        ? new EditorLevelItem( t.FullName, on ? "On" : "Off", "Here", null, inheritedOn, null )
                        : inherited != null
                            ? new EditorLevelItem( t.FullName, on ? "On" : "Off", "Defaults", inherited.Path, inheritedOn, null )
                            : requiredBy != null && requiredBy.TryGetValue( t.FullName, out var by )
                                ? new EditorLevelItem( t.FullName, "On", "RequiredBy", null, inheritedOn, null ) { RequiredBy = by }
                            : disabled != null && disabled.TryGetValue( t.FullName, out var requirement )
                                // Nothing declares it: enabled by default, a requirement that is off disables it (plugging
                                // it writes it, with its requirement).
                                ? new EditorLevelItem( t.FullName, "Off", "Requirement", null, false, null ) { DisabledBy = requirement }
                                : new EditorLevelItem( t.FullName, on ? "On" : "Off", "Type", null, inheritedOn, null );
            result.Add( (c.Name, item with { Requires = requires }) );
        }
        return result.OrderBy( r => r.Item.State switch { "Excluded" => 1, "Package" => 2, _ => 0 } )
                     .ThenBy( r => r.Name, StringComparer.Ordinal )
                     .Select( r => r.Item )
                     .ToList();
    }

    // A property turns its configurable type on: a section, or any value but false.
    static bool IsOn( EditorNodeData n ) => n.Kind == "Object" || n.Value != "false";
}

/// <summary>
/// An item of a level: a configurable type and its state there.
/// </summary>
/// <param name="TypeName">The full name of the type.</param>
/// <param name="State">
/// "On", "Off", "Excluded" (the exclusions of the App take it out of its set) or "Package" (not in the set of the App:
/// another package brings it, the App must reference it).
/// </param>
/// <param name="Source">
/// Where the state comes from: "Here" (written on the level), "Defaults" (a level above: <paramref name="From"/>),
/// "Type" (opt-out: on, opt-in: off), "RequiredBy" (a client feature that another feature of the client requires:
/// <see cref="RequiredBy"/>) or "Requirement" (an option enabled by default that a requirement that is off
/// disables: <see cref="DisabledBy"/>).
/// </param>
/// <param name="From">The path of the property of the level above that gives the state, when <paramref name="Source"/> is "Defaults".</param>
/// <param name="InheritedOn">The state without what the level writes (a level above, the type, or a requirement that is off).</param>
/// <param name="ExcludedBy">
/// The entry of the "ExcludedTypes" that excludes it, null when its package is cut by another exclusion (or it is not excluded).
/// </param>
public sealed record EditorLevelItem( string TypeName, string State, string Source, string? From, bool InheritedOn, string? ExcludedBy )
{
    /// <summary>
    /// Gets what the type requires (R4, <see cref="EditorRequirements"/>): the names of the required features, or of the
    /// required abstractions with the features that implement them ("IWebAppBuild (NgApp)").
    /// </summary>
    public IReadOnlyList<string> Requires { get; init; } = [];

    /// <summary>
    /// Gets the name of the requirement that is off when <see cref="Source"/> is "Requirement": an option enabled by
    /// default is disabled with its requirement (the run time does the same).
    /// </summary>
    public string? DisabledBy { get; init; }

    /// <summary>
    /// Gets the name of the feature that requires this one when <see cref="Source"/> is "RequiredBy": it is on as long as
    /// this feature is.
    /// </summary>
    public string? RequiredBy { get; init; }
}
