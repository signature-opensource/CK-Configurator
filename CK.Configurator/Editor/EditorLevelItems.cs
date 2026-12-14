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
                            : new EditorLevelItem( t.FullName, on ? "On" : "Off", "Type", null, inheritedOn, null );
            result.Add( (c.Name, item with { Requires = requires }) );
        }
        return WithTurnsOff( result.Select( r => r.Item ).ToList(), catalog, typeKind )
                    .Zip( result, ( item, r ) => (r.Name, Item: item) )
                    .OrderBy( r => r.Item.State switch { "Excluded" => 1, "Package" => 2, _ => 0 } )
                    .ThenBy( r => r.Name, StringComparer.Ordinal )
                    .Select( r => r.Item )
                    .ToList();
    }

    // What turning off an item that is on turns off with it (TurnsOff): the items that are on and that lose a requirement,
    // transitively. The run time doesn't turn a feature off when its requirement is missing: the party fails to start (an
    // option, that is disabled with its requirement, is turned off explicitly too: its state is the one that is shown).
    // Only the requirements between the items of the level are followed: a type of another kind is not the level's.
    static IReadOnlyList<EditorLevelItem> WithTurnsOff( IReadOnlyList<EditorLevelItem> items, CatalogModel catalog, string typeKind )
    {
        var on = items.Where( i => i.State == "On" ).Select( i => i.TypeName ).ToHashSet( StringComparer.Ordinal );
        if( on.Count < 2 ) return items;
        // The requirements of an item that is on: each one is a set of the types of the level that satisfy it.
        var requirements = new Dictionary<string, List<HashSet<string>>>( StringComparer.Ordinal );
        foreach( var name in on )
        {
            var groups = new List<HashSet<string>>();
            if( catalog.FindType( name )?.Type is { } t )
            {
                foreach( var r in EditorRequirements.Of( t, catalog ) )
                {
                    IReadOnlyList<Catalog.TypeAnalysis> satisfiers = r.Type != null ? [r.Type] : r.Implementations;
                    // A requirement that a type of another kind may satisfy is not the level's.
                    if( satisfiers.Count == 0 || satisfiers.Any( s => s.Configurable!.Kind != typeKind ) ) continue;
                    groups.Add( satisfiers.Select( s => s.FullName ).ToHashSet( StringComparer.Ordinal ) );
                }
            }
            requirements.Add( name, groups );
        }
        return items.Select( i =>
        {
            if( i.State != "On" ) return i;
            var still = new HashSet<string>( on, StringComparer.Ordinal );
            still.Remove( i.TypeName );
            bool changed = true;
            while( changed )
            {
                changed = false;
                foreach( var o in still.ToList() )
                {
                    if( requirements[o].Any( g => !g.Overlaps( still ) ) )
                    {
                        still.Remove( o );
                        changed = true;
                    }
                }
            }
            var turnsOff = on.Where( o => o != i.TypeName && !still.Contains( o ) ).Order( StringComparer.Ordinal ).ToList();
            return turnsOff.Count == 0 ? i : i with { TurnsOff = turnsOff };
        } ).ToList();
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
/// Where the state comes from: "Here" (written on the level), "Defaults" (a level above: <paramref name="From"/>) or
/// "Type" (opt-out: on, opt-in: off).
/// </param>
/// <param name="From">The path of the property of the level above that gives the state, when <paramref name="Source"/> is "Defaults".</param>
/// <param name="InheritedOn">The state without what the level writes (a level above, or the type).</param>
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
    /// Gets the full names of the items that are on and that turning this one off turns off with it: they require it
    /// (transitively). A feature whose requirement is missing fails its party (the run time doesn't turn it off).
    /// </summary>
    public IReadOnlyList<string> TurnsOff { get; init; } = [];
}
