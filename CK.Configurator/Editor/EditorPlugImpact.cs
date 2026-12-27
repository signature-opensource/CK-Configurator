using System;
using System.Collections.Generic;
using System.Linq;
using CK.Configurator.Catalog;
using CK.Core;
using CatalogModel = CK.Configurator.Catalog.Catalog;

namespace CK.Configurator;

/// <summary>
/// What plugging or unplugging an item of a level changes (the "Plug"/"Unplug" confirmations). The run time never
/// unplugs a feature whose requirement is missing: its party fails to start. So unplugging an item unplugs the items
/// that lose a requirement (transitively), and plugging an item plugs its requirements: the one that a single available
/// item satisfies, or the one that the user chooses (an abstraction that several items implement, or a requirement that
/// only another package brings).
/// <para>
/// The scope of a click is the levels whose items can require each other: a local party and its clients (a client
/// feature can require a party feature of its party, a party feature never requires a client feature), or the level
/// alone (a remote, the options of a feature: an option is disabled with its requirement, it is unplugged explicitly
/// only when it is in the level).
/// </para>
/// </summary>
static class EditorPlugImpact
{
    /// <summary>
    /// Computes the impact of plugging or unplugging an item.
    /// </summary>
    /// <param name="nodes">The properties of the view (its removed and absent ones are ignored).</param>
    /// <param name="catalog">The catalog.</param>
    /// <param name="set">The set of the App of the level, null when it has none.</param>
    /// <param name="path">The path of the level of the item (a party, a client, a feature).</param>
    /// <param name="typeKind">The kind of the configurable types of the level (<see cref="EditorLevelItems.TypeKindOf"/>).</param>
    /// <param name="ownerTypeName">For the options of a feature, the full name of the type of the feature.</param>
    /// <param name="typeName">The full name of the type of the item.</param>
    /// <param name="plug">True to plug the item, false to unplug it.</param>
    /// <param name="chosen">
    /// The full names of the items chosen for the requirements to choose (<see cref="EditorPlugImpactData.Choices"/>):
    /// they are plugged with their own requirements, that may have to be chosen in turn.
    /// </param>
    /// <returns>The edits (the item first) and the requirements that remain to be chosen.</returns>
    public static EditorPlugImpactData Compute( IReadOnlyList<EditorNodeData> nodes,
                                                CatalogModel catalog,
                                                EditorAppSet? set,
                                                string path,
                                                string typeKind,
                                                string? ownerTypeName,
                                                string typeName,
                                                bool plug,
                                                IReadOnlyCollection<string> chosen )
    {
        var byPath = new Dictionary<string, EditorNodeData>( StringComparer.OrdinalIgnoreCase );
        foreach( var n in nodes )
        {
            if( n.Origin != EditorTree.RemovedOrigin && n.Kind != EditorAnnotations.AbsentKind && n.Kind != EditorAppSets.ImplicitKind ) byPath.TryAdd( n.Path, n );
        }
        // The levels of the scope: the level of the item first.
        var levels = new List<Level> { new( path, typeKind, EditorLevelItems.Compute( nodes, catalog, set, path, typeKind, ownerTypeName ) ) };
        Level? party = null;
        if( typeKind == "PartyFeature" && path.EndsWith( ":Local", StringComparison.OrdinalIgnoreCase ) )
        {
            // A local party and its clients.
            party = levels[0];
            var prefix = $"{path}:PartyClient:";
            foreach( var n in nodes )
            {
                if( n.Role == "Client"
                    && n.Path.StartsWith( prefix, StringComparison.OrdinalIgnoreCase )
                    && n.Path.IndexOf( ':', prefix.Length ) < 0 )
                {
                    levels.Add( new( n.Path, "PartyClientFeature", EditorLevelItems.Compute( nodes, catalog, set, n.Path, "PartyClientFeature", null ) ) );
                }
            }
        }
        else if( typeKind == "PartyClientFeature" )
        {
            // A client and its party.
            int i = path.LastIndexOf( ":PartyClient:", StringComparison.OrdinalIgnoreCase );
            if( i > 0 )
            {
                var partyPath = path.Substring( 0, i );
                party = new( partyPath, "PartyFeature", EditorLevelItems.Compute( nodes, catalog, set, partyPath, "PartyFeature", null ) );
                levels.Add( party );
            }
        }
        var item = levels[0].Items.FirstOrDefault( i => i.TypeName == typeName )
                   ?? Throw.CKException<EditorLevelItem>( $"The type '{typeName}' is not an item of '{path}'." );
        var all = levels.SelectMany( l => l.Items.Select( i => new Node( l, i, catalog.FindType( i.TypeName )?.Type.Configurable?.Name ?? i.TypeName ) ) ).ToList();
        // The level of the item comes first in all.
        var start = all.First( n => ReferenceEquals( n.Item, item ) );

        // The requirements of a node: each one is its name and the nodes that satisfy it.
        var requirementCache = new Dictionary<Node, List<(string Name, List<Node> Satisfiers)>>();
        List<(string Name, List<Node> Satisfiers)> RequirementsOf( Node n )
        {
            if( requirementCache.TryGetValue( n, out var cached ) ) return cached;
            var groups = new List<(string, List<Node>)>();
            if( catalog.FindType( n.Item.TypeName )?.Type is { } t )
            {
                foreach( var r in EditorRequirements.Of( t, catalog ) )
                {
                    IReadOnlyList<TypeAnalysis> satisfiers = r.Type != null ? [r.Type] : r.Implementations;
                    if( satisfiers.Count == 0 ) continue;
                    // A requirement of the kind of the level is satisfied there, a party feature that a client feature
                    // requires is satisfied by its party; another one is not the scope's.
                    Level? target = satisfiers.All( s => s.Configurable!.Kind == n.Level.Kind )
                                    ? n.Level
                                    : n.Level.Kind == "PartyClientFeature" && satisfiers.All( s => s.Configurable!.Kind == "PartyFeature" )
                                        ? party
                                        : null;
                    if( target == null ) continue;
                    var names = satisfiers.Select( s => s.FullName ).ToHashSet( StringComparer.Ordinal );
                    groups.Add( (r.DisplayName, all.Where( x => x.Level == target && names.Contains( x.Item.TypeName ) ).ToList()) );
                }
            }
            requirementCache.Add( n, groups );
            return groups;
        }

        var on = all.Where( n => n.Item.State == "On" ).ToHashSet();
        var edits = new List<EditorPlugEdit>();
        var choices = new List<EditorPlugChoice>();
        if( !plug )
        {
            if( item.State != "On" ) Throw.CKException( $"'{typeName}' is not plugged in '{path}'." );
            // The nodes that are on and that lose a requirement that they had: transitively.
            var still = new HashSet<Node>( on );
            still.Remove( start );
            bool changed = true;
            while( changed )
            {
                changed = false;
                foreach( var o in still.ToList() )
                {
                    if( RequirementsOf( o ).Any( g => g.Satisfiers.Any( on.Contains ) && !g.Satisfiers.Any( still.Contains ) ) )
                    {
                        still.Remove( o );
                        changed = true;
                    }
                }
            }
            edits.Add( EditOf( start, false ) );
            edits.AddRange( all.Where( n => n != start && on.Contains( n ) && !still.Contains( n ) ).Select( n => EditOf( n, false ) ) );
        }
        else
        {
            if( item.State != "Off" ) Throw.CKException( $"'{typeName}' cannot be plugged in '{path}' (it is {item.State})." );
            // The requirements that are not on: the single available node, or the chosen one, is planned (and its own
            // requirements); the others are to be chosen.
            var planned = new List<Node> { start };
            var implied = new List<Node>();
            var queue = new Queue<Node>();
            queue.Enqueue( start );
            while( queue.TryDequeue( out var y ) )
            {
                foreach( var (name, satisfiers) in RequirementsOf( y ) )
                {
                    if( satisfiers.Any( s => on.Contains( s ) || planned.Contains( s ) || implied.Contains( s ) ) ) continue;
                    var available = satisfiers.Where( s => s.Item.State == "Off" ).ToList();
                    var pick = available.FirstOrDefault( s => chosen.Contains( s.Item.TypeName ) )
                               ?? (available.Count == 1 ? available[0] : null);
                    if( pick != null )
                    {
                        // A client has the client features that its features require: nothing to write, unless it is turned off.
                        bool isImplied = pick.Level.Kind == "PartyClientFeature"
                                         && !byPath.ContainsKey( $"{pick.Level.Path}:{pick.Name}" )
                                         && catalog.FindType( y.Item.TypeName )?.Type is { } t
                                         && EditorRequirements.Of( t, catalog ).Any( r => r.Type?.FullName == pick.Item.TypeName );
                        (isImplied ? implied : planned).Add( pick );
                        queue.Enqueue( pick );
                    }
                    else if( !choices.Any( c => c.LevelPath == y.Level.Path && c.Requirement == name ) )
                    {
                        choices.Add( new EditorPlugChoice( y.Level.Path, name, satisfiers.Select( s => CandidateOf( s ) ).ToList() ) );
                    }
                }
            }
            edits.AddRange( planned.Select( n => EditOf( n, true ) ) );
        }
        return new EditorPlugImpactData( edits, choices );

        // What plugging or unplugging a node writes: what differs from what it inherits (true or false), or the removal
        // of what its level writes otherwise.
        EditorPlugEdit EditOf( Node n, bool value )
        {
            var key = $"{n.Level.Path}:{n.Name}";
            var own = byPath.GetValueOrDefault( key );
            return new EditorPlugEdit( n.Level.Path, n.Item.TypeName, n.Name,
                                       own?.Path ?? key,
                                       value == n.Item.InheritedOn ? null : value ? "true" : "false" );
        }

        static EditorPlugCandidate CandidateOf( Node n )
            => new( n.Level.Path, n.Item.TypeName, n.Name, n.Item.State, n.Item.ExcludedBy );
    }

    sealed record Level( string Path, string Kind, IReadOnlyList<EditorLevelItem> Items );

    // A class: a node is its reference (the same type can be an item of several levels).
    sealed class Node( Level level, EditorLevelItem item, string name )
    {
        public Level Level { get; } = level;

        public EditorLevelItem Item { get; } = item;

        // Its property in its level: the name of its configurable type.
        public string Name { get; } = name;
    }
}

/// <summary>
/// The impact of plugging or unplugging an item (<see cref="EditorPlugImpact"/>).
/// </summary>
/// <param name="Edits">The edits: the item first, then the ones that are plugged or unplugged with it.</param>
/// <param name="Choices">The requirements that remain to be chosen (when plugging): the edits are incomplete while there is one.</param>
public sealed record EditorPlugImpactData( IReadOnlyList<EditorPlugEdit> Edits, IReadOnlyList<EditorPlugChoice> Choices );

/// <summary>
/// An item that is plugged or unplugged, and what it writes.
/// </summary>
/// <param name="LevelPath">The path of its level (a party, a client, a feature).</param>
/// <param name="TypeName">The full name of its type.</param>
/// <param name="Name">Its name (the property in its level).</param>
/// <param name="Path">The path of the property.</param>
/// <param name="Json">The value written (<c>true</c> or <c>false</c>), null when the property is removed (the level inherits the state).</param>
public sealed record EditorPlugEdit( string LevelPath, string TypeName, string Name, string Path, string? Json );

/// <summary>
/// A requirement to choose when an item is plugged.
/// </summary>
/// <param name="LevelPath">The path of the level of the item that requires it.</param>
/// <param name="Requirement">The name of the requirement ("IWebAppBuild (NgApp, Vite)").</param>
/// <param name="Candidates">The items that satisfy it, in any state (only an "Off" one can be chosen).</param>
public sealed record EditorPlugChoice( string LevelPath, string Requirement, IReadOnlyList<EditorPlugCandidate> Candidates );

/// <summary>
/// A candidate of a requirement to choose.
/// </summary>
/// <param name="LevelPath">The path of its level.</param>
/// <param name="TypeName">The full name of its type.</param>
/// <param name="Name">Its name.</param>
/// <param name="State">Its state: "Off" (it can be chosen), "Excluded" or "Package" (another package brings it).</param>
/// <param name="ExcludedBy">The entry of the "ExcludedTypes" that excludes it.</param>
public sealed record EditorPlugCandidate( string LevelPath, string TypeName, string Name, string State, string? ExcludedBy );
