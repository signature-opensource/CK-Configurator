using CK.Configurator.Catalog;
using CK.Core;
using CK.Setup;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using CatalogModel = CK.Configurator.Catalog.Catalog;

namespace CK.Configurator;

/// <summary>
/// The static checks of the view of a deployment that are specific to it (the merged view is also checked by the
/// <see cref="ConfigurationChecker"/>): the keys that an overlay can't write, its <c>"$BASE"</c>, the builders of its
/// <c>"Deployment"</c> settings, and the values per deployment that it inherits instead of writing them (the rule of the
/// build, <see cref="CentralDeployment.FindInheritedValues"/>). The values per deployment are the ones of the
/// <c>"$PER_DEPLOYMENT"</c> markers and of the <c>[ConfigurationPerDeployment]</c> of the configurable types of the
/// catalog on the local party, its defaults and its clients, on the configurable singletons of the Apps and the
/// configurable real objects of the AppContexts; the ones that only the code declares (the contributors, the
/// remotes, the size of a fleet) are checked by the builders (the "Build" layer).
/// </summary>
static class DeploymentChecker
{
    static readonly JsonNodeOptions _nodeOptions = new() { PropertyNameCaseInsensitive = true };
    static readonly JsonDocumentOptions _documentOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>
    /// A layer of a deployment: its name and the text of its overlay.
    /// </summary>
    public sealed record Layer( string Name, string Text );

    /// <summary>
    /// Checks the view of a deployment.
    /// </summary>
    /// <param name="centralText">The text of the central configuration.</param>
    /// <param name="bases">The overlays of the bases of the deployment, from the farthest to the nearest.</param>
    /// <param name="self">The overlay of the deployment.</param>
    /// <param name="selfTree">The tree of the overlay of the deployment.</param>
    /// <param name="nodes">The typed properties of the merged view.</param>
    /// <param name="catalog">The catalog, null when the document has none.</param>
    /// <param name="problems">Collects the problems.</param>
    public static void Check( string centralText,
                              IReadOnlyList<Layer> bases,
                              Layer self,
                              EditorTree selfTree,
                              IReadOnlyList<EditorNodeData> nodes,
                              CatalogModel? catalog,
                              List<EditorProblemData> problems )
    {
        foreach( var n in selfTree.Root )
        {
            if( n.Name.Equals( "Domain", StringComparison.OrdinalIgnoreCase ) || n.Name.Equals( "Environment", StringComparison.OrdinalIgnoreCase ) )
            {
                problems.Add( new EditorProblemData( n.Name, "Error", $"\"{n.Name}\" can't be written in a deployment: the domain and the environment of a deployment are its path in the \"{CentralDeployment.FolderName}\" folder." ) );
            }
            else if( n.Name.Equals( "GlobalDomainPrefix", StringComparison.OrdinalIgnoreCase ) )
            {
                problems.Add( new EditorProblemData( n.Name, "Error", $"\"{n.Name}\" can't be written in a deployment: it is how the solution names its projects, written in its central configuration only." ) );
            }
            else if( n.Name.Equals( "$configurator", StringComparison.OrdinalIgnoreCase ) || n.Name.Equals( "$schema", StringComparison.OrdinalIgnoreCase ) )
            {
                problems.Add( new EditorProblemData( n.Name, "Warning", $"\"{n.Name}\" is a key of the central configuration: a deployment doesn't need it." ) );
            }
        }
        CheckSettings( nodes, problems );
        CheckInherited( centralText, bases, self, nodes, catalog, problems );
    }

    // "Deployment:AppContexts": the names of AppContexts of the merged configuration.
    static void CheckSettings( IReadOnlyList<EditorNodeData> nodes, List<EditorProblemData> problems )
    {
        var settingsBuilders = nodes.FirstOrDefault( n => n.Path.Equals( $"{CentralDeployment.SettingsKey}:{CentralConfiguration.AppContextsKey}", StringComparison.OrdinalIgnoreCase ) );
        if( settingsBuilders == null || settingsBuilders.Kind == "Null" ) return;
        var builders = nodes.Where( n => n.Depth == 1 && n.Path.StartsWith( "AppContexts:", StringComparison.OrdinalIgnoreCase ) ).Select( n => n.Name ).ToList();
        List<string?>? items = null;
        if( settingsBuilders.Kind == "Array" )
        {
            try
            {
                using var d = JsonDocument.Parse( settingsBuilders.Value!, _documentOptions );
                items = d.RootElement.EnumerateArray().Select( e => e.ValueKind == JsonValueKind.String ? e.GetString() : null ).ToList();
            }
            catch( JsonException )
            {
            }
        }
        if( items == null || items.Any( i => i == null ) )
        {
            problems.Add( new EditorProblemData( settingsBuilders.Path, "Error", $"\"{settingsBuilders.Path}\" is an array of the names of the AppContexts to deploy (all by default)." ) );
            return;
        }
        foreach( var i in items )
        {
            if( !builders.Contains( i!, StringComparer.OrdinalIgnoreCase ) )
            {
                problems.Add( new EditorProblemData( settingsBuilders.Path, "Error", $"Invalid AppContext '{i}' in \"{settingsBuilders.Path}\": the AppContexts are '{string.Join( "', '", builders )}'." ) );
            }
        }
    }

    static void CheckInherited( string centralText,
                                IReadOnlyList<Layer> bases,
                                Layer self,
                                IReadOnlyList<EditorNodeData> nodes,
                                CatalogModel? catalog,
                                List<EditorProblemData> problems )
    {
        // The markers are read (and removed) as the build does; their syntax is checked by the ConfigurationChecker.
        var monitor = new ActivityMonitor( ActivityMonitorOptions.SkipAutoConfiguration );
        var markers = new List<PerDeploymentMarker>();
        var merged = Read( monitor, centralText, $"'{CK.Packaging.Abstractions.CKonfFile.FileName}'", markers );
        JsonObject? overlay = null;
        foreach( var layer in bases.Append( self ) )
        {
            var o = Read( monitor, layer.Text, $"'{CentralDeployment.FolderName}/{layer.Name}/{CK.Packaging.Abstractions.CKonfFile.FileName}'", markers );
            if( o == null ) return;
            foreach( var key in o.Select( kv => kv.Key ).Where( k => k.Equals( CentralDeployment.BaseKey, StringComparison.OrdinalIgnoreCase ) ).ToList() )
            {
                o.Remove( key );
            }
            merged = CentralDeployment.MergePatch( merged, o ) as JsonObject;
            overlay = o;
        }
        if( merged == null || overlay == null ) return;
        var patterns = markers.Select( m => new PerDeploymentPattern( m.ObjectPath, m.Pattern, $"\"{CentralDeployment.PerDeploymentKey}\" of {m.Source}" ) ).ToList();
        if( catalog != null )
        {
            patterns.AddRange( EditorAnchors.Place( nodes, catalog, t => t.PerDeployment.Select( p => (p, p) ) )
                                            .Select( p => new PerDeploymentPattern( p.ObjectPath, p.Pattern, $"[ConfigurationPerDeployment( \"{p.Declaration}\" )] of '{p.Type.CSharpName}'", p.IsApp ) ) );
        }
        var inherited = CentralDeployment.FindInheritedValues( merged, overlay, patterns, out _ );
        if( inherited.Count == 0 ) return;
        // One problem per property that an overlay writes as a whole: an item of an array is its array (the merge patch
        // replaces an array). It can be fixed by writing the inherited value in the overlay ("WriteHere").
        var paths = new HashSet<string>( nodes.Select( n => n.Path ), StringComparer.OrdinalIgnoreCase );
        var reported = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        foreach( var v in inherited )
        {
            var path = NearestNode( paths, v.Path );
            if( !reported.Add( path ) ) continue;
            problems.Add( new EditorProblemData( path,
                                                 "Error",
                                                 $"The deployment '{self.Name}' inherits \"{(path.Length > 0 ? path : v.Path)}\" ({v.Source}): a value per deployment is written by the deployment itself (null removes it).",
                                                 Fix: path.Length > 0 ? EditorProblemData.WriteHereFix : null ) );
        }
    }

    static JsonObject? Read( IActivityMonitor monitor, string text, string source, List<PerDeploymentMarker> markers )
    {
        try
        {
            if( JsonNode.Parse( text, _nodeOptions, _documentOptions ) is not JsonObject o ) return null;
            return PerDeploymentMarker.Extract( monitor, o, "", source, markers ) ? o : null;
        }
        catch( JsonException )
        {
            // A duplicate key: the JSON(C) analyzer of the editor accepts it, the build doesn't.
            return null;
        }
    }

    // The deepest property of the view on the path (an item of an array is in its array).
    static string NearestNode( HashSet<string> paths, string path )
    {
        var p = path;
        while( p.Length > 0 && !paths.Contains( p ) )
        {
            int i = p.LastIndexOf( ':' );
            p = i < 0 ? "" : p.Substring( 0, i );
        }
        return p;
    }
}
