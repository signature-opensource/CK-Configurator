using CK.Configurator.Catalog;
using CK.Core;
using CK.Setup;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace CK.Configurator;

/// <summary>
/// The set of an App in the editor: what its central configuration and its App project say, and the set that the worker
/// of the catalog computes from them (<see cref="AppSetRequest"/>).
/// <para>
/// The packages of an App are the references of its App project: its heads (its <c>PackageReference</c>s and the local
/// projects of its <c>ProjectReference</c>s) and what they bring. Its references are the catalog packages of the
/// <c>PackageReference</c>s of its App project and of its local projects (followed), and their dependencies that are
/// catalog packages: what NuGet restores in its bin, that the engine sees. Its local code (the App project and its local
/// projects) is not in the catalog of the source: its types are known once it is analyzed (<see cref="EditorLocalCode"/>,
/// they are in the set of this App only), what it brings is read in its project files.
/// </para>
/// </summary>
public sealed class EditorAppSet
{
    internal EditorAppSet( string appPath,
                           string appName,
                           string? projectFile,
                           IReadOnlyList<string> localProjects,
                           IReadOnlyList<string> heads,
                           IReadOnlyList<string> localHeads,
                           IReadOnlyList<string> references,
                           IReadOnlyDictionary<string, IReadOnlyList<string>> broughtBy,
                           IReadOnlyList<string> writtenPackages,
                           IReadOnlyList<string> excludedPackages,
                           IReadOnlyList<string> excludedTypes,
                           IReadOnlyList<string>? writtenTypes = null,
                           IReadOnlyList<string>? deploymentPackages = null )
    {
        AppPath = appPath;
        AppName = appName;
        ProjectFile = projectFile;
        LocalProjects = localProjects;
        Heads = heads;
        LocalHeads = localHeads;
        References = references;
        BroughtBy = broughtBy;
        WrittenPackages = writtenPackages;
        ExcludedPackages = excludedPackages;
        ExcludedTypes = excludedTypes;
        WrittenTypes = writtenTypes ?? [];
        DeploymentPackages = deploymentPackages ?? [];
        Key =string.Join( '|', [appPath, projectFile,
                                 string.Join( ',', references ),
                                 string.Join( ',', excludedPackages ), string.Join( ',', excludedTypes )] );
    }

    /// <summary>
    /// Gets the path of the App in the central configuration ("AppContexts:Front:App").
    /// </summary>
    public string AppPath { get; }

    /// <summary>
    /// Gets the name of the App ("$Front").
    /// </summary>
    public string AppName { get; }

    /// <summary>
    /// Gets the project file of the App project, null when it is not found.
    /// </summary>
    public string? ProjectFile { get; }

    /// <summary>
    /// Gets the assembly names of the local code: the App project and the local projects that it references.
    /// </summary>
    public IReadOnlyList<string> LocalProjects { get; }

    /// <summary>
    /// Gets the heads of the App: the <c>PackageReference</c>s of its App project (as written).
    /// </summary>
    public IReadOnlyList<string> Heads { get; }

    /// <summary>
    /// Gets the local heads of the App: the assembly names of the local projects that its App project references.
    /// </summary>
    public IReadOnlyList<string> LocalHeads { get; }

    /// <summary>
    /// Gets the packages that a deployment adds to the App (<c>"Deployment": { "Apps": { "$Name": { "Packages": [...] } } }</c>
    /// of its merged configuration, its bases included): empty in the central view. The deployment build adds them to the
    /// App (a wrapper of its App project): they are in its set.
    /// </summary>
    public IReadOnlyList<string> DeploymentPackages { get; }

    /// <summary>
    /// Gets the catalog packages that the App references (its project, its local projects and, in a deployment view, the
    /// <see cref="DeploymentPackages"/>) and their dependencies that are catalog packages.
    /// </summary>
    public IReadOnlyList<string> References { get; }

    /// <summary>
    /// Gets the catalog packages that a head brings (a package of the closure of another head, or of the references of
    /// a local head), with the heads that bring them. A head in it is redundant: it can be optimized out.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> BroughtBy { get; }

    /// <summary>
    /// Gets the heads that another head brings: their <c>PackageReference</c> can be optimized out (the set is the same).
    /// </summary>
    public IEnumerable<string> RedundantHeads => Heads.Where( BroughtBy.ContainsKey );

    /// <summary>
    /// Finds the head that an excluded package (<c>"*, X"</c>) is when nothing else brings it: excluding it is removing
    /// its reference while the reference stays (the engine warns too: an excluded root).
    /// </summary>
    /// <param name="package">The excluded package (the assembly name of a local project).</param>
    /// <returns>The head (a package identifier or the assembly name of a local project), null when it is not one.</returns>
    internal string? FindRootHead( string package )
    {
        var local = LocalHeads.FirstOrDefault( h => h.Equals( package, StringComparison.OrdinalIgnoreCase ) );
        if( local != null ) return local;
        var head = Heads.FirstOrDefault( h => h.Equals( package, StringComparison.OrdinalIgnoreCase ) );
        return head == null || BroughtBy.ContainsKey( head ) ? null : head;
    }

    /// <summary>
    /// Gets the packages written in the <c>"Types"</c> (the X of the <c>"*, X"</c>): an error, the packages of an App
    /// are the references of its App project.
    /// </summary>
    public IReadOnlyList<string> WrittenPackages { get; }

    /// <summary>
    /// Gets the single types written in the <c>"Types"</c> (their assembly qualified names).
    /// </summary>
    public IReadOnlyList<string> WrittenTypes { get; }

    /// <summary>
    /// Gets the excluded packages (the <c>"*, X"</c> entries: one package is one assembly, X is the package identifier).
    /// </summary>
    public IReadOnlyList<string> ExcludedPackages { get; }

    /// <summary>
    /// Gets the excluded single types (their names as written).
    /// </summary>
    public IReadOnlyList<string> ExcludedTypes { get; }

    /// <summary>
    /// Gets the set computed by the worker, null when it is not computed (no catalog, or the worker failed).
    /// </summary>
    public AppSetResult? Result { get; internal set; }

    /// <summary>
    /// Gets why the set is not computed, null when it is (or when there is no catalog).
    /// </summary>
    public string? Error { get; internal set; }

    /// <summary>
    /// Gets the full names of the configurable types of the set (empty when it is not computed).
    /// </summary>
    public IReadOnlyList<string> ConfigurableTypes { get; private set; } = [];

    /// <summary>
    /// Gets the configurable types that the exclusions take out of the set (empty when it is not computed).
    /// </summary>
    public IReadOnlyList<EditorExcludedType> ExcludedConfigurableTypes { get; private set; } = [];

    /// <summary>
    /// Gets the Model packages of the set with why they are in it: the local code, a head, or the heads that bring it
    /// (empty when it is not computed).
    /// </summary>
    public IReadOnlyList<EditorKeptPackage> KeptPackages { get; private set; } = [];

    internal string Key { get; }

    // The configurable types of the catalog in the set, and the excluded ones: by a single type entry (the worker tells
    // the types that it excludes, Liskov), by an excluded package, or cut by an exclusion (no entry of their own).
    // The local code of the App is in its set (a root): only a single type entry excludes one of its types.
    internal void ComputeTypes( Catalog.Catalog catalog )
    {
        if( Result == null ) return;
        var kept = new HashSet<string>( Result.Kept, StringComparer.OrdinalIgnoreCase );
        var cut = new HashSet<string>( Result.Cut, StringComparer.OrdinalIgnoreCase );
        var excludedPackages = new HashSet<string>( ExcludedPackages, StringComparer.OrdinalIgnoreCase );
        var excludedTypes = new Dictionary<string, string>( StringComparer.Ordinal );
        foreach( var e in Result.ExcludedModelTypes ) excludedTypes.TryAdd( e.Type, e.ExcludedBy );
        var inSet = new List<string>();
        var excluded = new List<EditorExcludedType>();
        foreach( var p in catalog.Packages )
        {
            if( p.IsLocal )
            {
                if( !LocalProjects.Contains( p.PackageId, StringComparer.OrdinalIgnoreCase ) ) continue;
                foreach( var t in p.Types )
                {
                    if( t.Configurable == null ) continue;
                    if( FindLocalExclusion( p.PackageId, t.FullName ) is string entry ) excluded.Add( new EditorExcludedType( t.FullName, entry ) );
                    else inSet.Add( t.FullName );
                }
                continue;
            }
            var id = p.PackageId;
            foreach( var t in p.Types )
            {
                if( t.Configurable == null ) continue;
                if( excludedTypes.TryGetValue( t.FullName, out var entry ) ) excluded.Add( new EditorExcludedType( t.FullName, entry ) );
                else if( kept.Contains( id ) ) inSet.Add( t.FullName );
                else if( excludedPackages.Contains( id ) ) excluded.Add( new EditorExcludedType( t.FullName, $"*, {id}" ) );
                else if( cut.Contains( id ) ) excluded.Add( new EditorExcludedType( t.FullName, null ) );
            }
        }
        ConfigurableTypes = inSet;
        ExcludedConfigurableTypes = excluded;
        // Why a package is in the set: the local code, a head, or what brings it.
        KeptPackages = Result.Kept.Select( k => LocalProjects.Contains( k, StringComparer.OrdinalIgnoreCase )
                                                    ? new EditorKeptPackage( k, true, false, [] )
                                                    : new EditorKeptPackage( k,
                                                                             false,
                                                                             Heads.Contains( k, StringComparer.OrdinalIgnoreCase ),
                                                                             BroughtBy.GetValueOrDefault( k ) ?? [] ) ).ToList();
    }

    /// <summary>
    /// Finds the entry of the <see cref="ExcludedTypes"/> that excludes a type of the local code ("Full.Name, Assembly").
    /// </summary>
    /// <param name="assembly">The local assembly.</param>
    /// <param name="fullName">The full name of the type.</param>
    /// <returns>The entry or null.</returns>
    internal string? FindLocalExclusion( string assembly, string fullName )
    {
        foreach( var e in ExcludedTypes )
        {
            int comma = e.IndexOf( ',' );
            if( comma > 0
                && e.AsSpan( 0, comma ).Trim().Equals( fullName, StringComparison.Ordinal )
                && e.AsSpan( comma + 1 ).Trim().Equals( assembly, StringComparison.OrdinalIgnoreCase ) )
            {
                return e;
            }
        }
        return null;
    }
}

/// <summary>
/// A Model package of the set of an App, with why it is in it.
/// </summary>
/// <param name="PackageId">The package identifier (the assembly name of a local project).</param>
/// <param name="IsLocal">Whether it is the local code of the App (its project or a local project).</param>
/// <param name="IsHead">Whether it is a head of the App (a <c>PackageReference</c> of its App project).</param>
/// <param name="BroughtBy">The heads that bring it (package identifiers, or the assembly names of local projects).</param>
public sealed record EditorKeptPackage( string PackageId, bool IsLocal, bool IsHead, IReadOnlyList<string> BroughtBy );

/// <summary>
/// A configurable type that the exclusions of an App take out of its set.
/// </summary>
/// <param name="TypeName">The full name of the type.</param>
/// <param name="Entry">
/// The entry of the <c>"ExcludedTypes"</c> that excludes it (the type or its package), null when its package is cut by the
/// exclusion of another one.
/// </param>
public sealed record EditorExcludedType( string TypeName, string? Entry );

/// <summary>
/// The sets of the Apps of the opened solution: read from the central configuration and the App projects, computed by
/// the worker of the catalog and cached by what they depend on.
/// </summary>
sealed class EditorAppSets
{
    const StringComparison _comparison = StringComparison.OrdinalIgnoreCase;

    /// <summary>
    /// The kind of a configurable real object or singleton that the document doesn't write: its type is in the set of an
    /// App, so it is there with its defaults (it has no activation, T1). Writing one of its values writes its section.
    /// Also the kind of the structure of an "AppIdentity" that is not written ("Local", "Remotes", "Tenants"; "Local" and
    /// "Remotes" of a tenant) and of a party feature that is active in a party (a local party, a remote) without being
    /// written there (<see cref="AddImplicitParties"/>).
    /// </summary>
    public const string ImplicitKind = "Implicit";

    readonly Dictionary<string, (AppSetResult? Result, string? Error)> _cache = new( StringComparer.Ordinal );
    IReadOnlyList<EditorAppSet> _current = [];
    IReadOnlyDictionary<string, IReadOnlyList<EditorAppSet>> _deployments = new Dictionary<string, IReadOnlyList<EditorAppSet>>();

    /// <summary>
    /// Gets the sets of the Apps of the last update (the central view).
    /// </summary>
    public IReadOnlyList<EditorAppSet> Current => _current;

    /// <summary>
    /// Gets the sets of the Apps of a view: the central ones (null), or the ones of a deployment (with the packages that
    /// it adds). Empty for a deployment whose merged configuration is invalid (its checker says why).
    /// </summary>
    /// <param name="deployment">The name of the deployment, null for the central view.</param>
    /// <returns>The sets.</returns>
    public IReadOnlyList<EditorAppSet> For( string? deployment )
        => deployment == null ? _current : _deployments.GetValueOrDefault( deployment ) ?? [];

    /// <summary>
    /// Clears the sets (the solution is closed).
    /// </summary>
    public void Clear()
    {
        _cache.Clear();
        _current = [];
        _deployments = new Dictionary<string, IReadOnlyList<EditorAppSet>>();
    }

    /// <summary>
    /// Reads the Apps of the central configuration and computes their sets (the ones that are not cached).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="centralFile">The file of the central configuration.</param>
    /// <param name="centralText">The text of the central configuration.</param>
    /// <param name="opened">The opened catalog of the solution, null when it is not opened.</param>
    /// <param name="catalog">
    /// The catalog of the solution: the one of <paramref name="opened"/> with the local code of the Apps (their
    /// configurable types are in their sets).
    /// </param>
    /// <param name="readText">Reads a file (a project), null when it doesn't exist.</param>
    /// <param name="deployments">
    /// The deployments: their name and their layers (the texts of their bases, the farthest first, then their own).
    /// </param>
    /// <returns>The awaitable.</returns>
    public async Task UpdateAsync( IActivityMonitor monitor,
                                   string centralFile,
                                   string centralText,
                                   ConfiguratorCatalogService.OpenedCatalog? opened,
                                   Catalog.Catalog? catalog,
                                   Func<string, string?> readText,
                                   IReadOnlyList<(string Name, IReadOnlyList<string> Layers)> deployments )
    {
        _current = [];
        _deployments = new Dictionary<string, IReadOnlyList<EditorAppSet>>();
        if( opened == null ) return;
        catalog ??= opened.Catalog;
        // The central configuration may be invalid while it is edited: the checker reports it.
        var silent = new ActivityMonitor( ActivityMonitorOptions.SkipAutoConfiguration );
        var central = CentralConfiguration.Parse( silent, centralFile, centralText );
        if( central == null ) return;
        var catalogPackages = CatalogDependencies( catalog: opened.Catalog );
        _current = await ComputeSetsAsync( monitor, opened, catalog, central, _ => [], catalogPackages, readText ).ConfigureAwait( false );
        // The sets of a deployment: its merged configuration (its "Types" and "ExcludedTypes" too) and the packages that
        // it adds (a set that doesn't change is cached).
        var result = new Dictionary<string, IReadOnlyList<EditorAppSet>>( StringComparer.OrdinalIgnoreCase );
        foreach( var (name, layers) in deployments )
        {
            var merged = ReadDeployment( silent, centralFile, centralText, layers );
            if( merged == null ) continue;
            var (configuration, settings) = merged.Value;
            result[name] = await ComputeSetsAsync( monitor, opened, catalog, configuration, settings.GetPackages, catalogPackages, readText ).ConfigureAwait( false );
        }
        _deployments = result;
    }

    // The merged configuration of a deployment and its settings, null when it is invalid (while it is edited: its
    // checker reports it). The configuration is the solution's file: its paths are the ones of the solution.
    internal static (CentralConfiguration Configuration, CentralDeploymentSettings Settings)? ReadDeployment( IActivityMonitor monitor,
                                                                                                         string centralFile,
                                                                                                         string centralText,
                                                                                                         IReadOnlyList<string> layers )
    {
        var root = MergeDeployment( centralText, layers );
        if( root == null ) return null;
        var configuration = CentralConfiguration.Parse( monitor, centralFile, root.ToJsonString() );
        if( configuration == null ) return null;
        var settings = CentralDeploymentSettings.Read( monitor, root[CentralDeployment.SettingsKey], configuration, "the deployment" );
        return settings == null ? null : (configuration, settings);
    }

    /// <summary>
    /// Merges the overlays of a deployment into the central configuration, as the build does.
    /// </summary>
    /// <param name="centralText">The central configuration.</param>
    /// <param name="layers">The overlays, from the farthest base to the deployment.</param>
    /// <returns>The merged configuration, null when a text is not a valid JSON object (while it is edited).</returns>
    internal static System.Text.Json.Nodes.JsonObject? MergeDeployment( string centralText, IReadOnlyList<string> layers )
    {
        try
        {
            var options = new System.Text.Json.Nodes.JsonNodeOptions { PropertyNameCaseInsensitive = true };
            var documentOptions = new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true };
            System.Text.Json.Nodes.JsonNode? merged = System.Text.Json.Nodes.JsonNode.Parse( centralText, options, documentOptions );
            foreach( var layer in layers )
            {
                if( System.Text.Json.Nodes.JsonNode.Parse( layer, options, documentOptions ) is not System.Text.Json.Nodes.JsonObject overlay ) return null;
                overlay.Remove( CentralDeployment.BaseKey );
                merged = CentralDeployment.MergePatch( merged, overlay );
            }
            return merged as System.Text.Json.Nodes.JsonObject;
        }
        catch( System.Text.Json.JsonException )
        {
            return null;
        }
    }

    async Task<IReadOnlyList<EditorAppSet>> ComputeSetsAsync( IActivityMonitor monitor,
                                                              ConfiguratorCatalogService.OpenedCatalog opened,
                                                              Catalog.Catalog catalog,
                                                              CentralConfiguration configuration,
                                                              Func<string, IReadOnlyList<string>> deploymentPackages,
                                                              IReadOnlyDictionary<string, IReadOnlyList<string>> catalogPackages,
                                                              Func<string, string?> readText )
    {
        var sets = new List<EditorAppSet>();
        foreach( var app in configuration.AllApps )
        {
            var set = Read( app, catalogPackages, readText, deploymentPackages( app.Name ) );
            if( _cache.TryGetValue( set.Key, out var cached ) )
            {
                (set.Result, set.Error) = cached;
            }
            else
            {
                using( monitor.OpenInfo( $"Computing the set of the App '{set.AppName}'." ) )
                using( opened.Activity.Start( "CK.Configurator.Activity.ComputeSet", ("app", set.AppName) ) )
                {
                    (set.Result, set.Error) = await ComputeAsync( monitor, opened, new AppSetRequest
                    {
                        References = set.References,
                        ExcludedPackages = set.ExcludedPackages,
                        ExcludedTypes = set.ExcludedTypes
                    } ).ConfigureAwait( false );
                }
                _cache[set.Key] = (set.Result, set.Error);
            }
            set.ComputeTypes( catalog );
            sets.Add( set );
        }
        return sets;
    }

    /// <summary>
    /// Computes a set with the worker of the catalog.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="opened">The opened catalog.</param>
    /// <param name="request">The request.</param>
    /// <returns>The set, or why it is not computed.</returns>
    public static async Task<(AppSetResult? Result, string? Error)> ComputeAsync( IActivityMonitor monitor,
                                                                               ConfiguratorCatalogService.OpenedCatalog opened,
                                                                               AppSetRequest request )
    {
        // A catalog registered by the tests: its sets are not computed (without error), unless the test computes them.
        if( opened.ComputeSet != null ) return opened.ComputeSet( request );
        if( !opened.HasWorker ) return (null, null);
        var server = await opened.GetServerAsync( monitor ).ConfigureAwait( false );
        if( server == null ) return (null, "The worker of the catalog can't be started (see the logs).");
        AppSetResult? result;
        // The first error of the worker says why (a profile that predates the sets of the Apps...).
        using( monitor.CollectEntries( out var errors, LogLevelFilter.Error ) )
        {
            result = await server.GetAppSetAsync( monitor, request ).ConfigureAwait( false );
            if( result == null && errors.Count > 0 ) return (null, $"The worker failed to compute it: {errors[0].Text}");
        }
        return result == null ? (null, "The worker failed to compute it (see the logs).") : (result, null);
    }

    /// <summary>
    /// Gets the packages of a catalog and their dependencies that are packages of the catalog.
    /// </summary>
    /// <param name="catalog">The catalog.</param>
    /// <returns>The dependencies by package identifier (case insensitive).</returns>
    internal static Dictionary<string, IReadOnlyList<string>> CatalogDependencies( Catalog.Catalog catalog )
    {
        var result = new Dictionary<string, IReadOnlyList<string>>( StringComparer.OrdinalIgnoreCase );
        foreach( var p in catalog.Packages ) result[p.PackageId] = p.Dependencies.Select( d => d.PackageId ).ToList();
        return result;
    }

    // The heads of an App are the references of its App project: its PackageReferences and its local projects
    // (ProjectReference). Its references are what its bin holds: the catalog packages of its PackageReferences and of its
    // local projects (followed) and their dependencies, as NuGet restores them (the engine sees the bin).
    // In a deployment view, the packages that the deployment adds are references too (the deployment build references
    // them with the App project, in a wrapper project): they bring their closure.
    internal static EditorAppSet Read( CentralApp app,
                                       IReadOnlyDictionary<string, IReadOnlyList<string>> catalogPackages,
                                       Func<string, string?> readText,
                                       IReadOnlyList<string>? deploymentPackages = null )
    {
        deploymentPackages ??= [];
        var projectFile = FindProjectFile( app.AppProjectFolder, readText );
        var localProjects = new List<string>();
        var heads = new List<string>();
        var localHeads = new List<string>();
        var references = new SortedSet<string>( StringComparer.OrdinalIgnoreCase );
        var broughtBy = new Dictionary<string, List<string>>( StringComparer.OrdinalIgnoreCase );
        if( projectFile != null && ReadProjectFile( projectFile, readText ) is { } appProject )
        {
            localProjects.Add( appProject.AssemblyName );
            heads.AddRange( appProject.PackageReferences );
            references.UnionWith( appProject.PackageReferences );
            foreach( var h in appProject.PackageReferences )
            {
                foreach( var p in CloseReferences( [h], catalogPackages ) )
                {
                    if( !p.Equals( h, StringComparison.OrdinalIgnoreCase ) ) AddBringer( p, h );
                }
            }
            // Each local head is read with the local projects that it references (what it brings).
            foreach( var local in appProject.ProjectReferences )
            {
                var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase ) { Path.GetFullPath( projectFile ) };
                var names = new List<string>();
                var localReferences = new SortedSet<string>( StringComparer.OrdinalIgnoreCase );
                ReadLocalProject( local, readText, visited, names, localReferences );
                var head = names.Count > 0 ? names[0] : Path.GetFileNameWithoutExtension( local );
                localHeads.Add( head );
                foreach( var n in names )
                {
                    if( !localProjects.Contains( n, StringComparer.OrdinalIgnoreCase ) ) localProjects.Add( n );
                }
                references.UnionWith( localReferences );
                foreach( var p in CloseReferences( localReferences, catalogPackages ) ) AddBringer( p, head );
            }
        }
        references.UnionWith( deploymentPackages );
        foreach( var d in deploymentPackages )
        {
            foreach( var p in CloseReferences( [d], catalogPackages ) )
            {
                if( !p.Equals( d, StringComparison.OrdinalIgnoreCase ) ) AddBringer( p, d );
            }
        }
        var writtenPackages = new List<string>();
        var writtenTypes = new List<string>();
        foreach( var p in ReadEntries( app.Configuration, "Types" ) )
        {
            if( TypeNamePattern.TryGetPackageName( p, out var name, out _ ) )
            {
                if( name != null ) writtenPackages.Add( name );
                else writtenTypes.Add( p );
            }
        }
        var excludedPackages = new List<string>();
        var excludedTypes = new List<string>();
        foreach( var e in ReadEntries( app.Configuration, "ExcludedTypes" ) )
        {
            if( TypeNamePattern.TryGetPackageName( e, out var name, out _ ) )
            {
                if( name != null ) excludedPackages.Add( name );
                else excludedTypes.Add( e );
            }
        }
        // The path of the App in the document: its section path without the key of the root ("ckonf").
        var root = app.AppContext.Central.Configuration.Path.ToString();
        var appPath = app.Configuration.Path.ToString();
        if( appPath.StartsWith( root + ":", StringComparison.Ordinal ) ) appPath = appPath[(root.Length + 1)..];
        return new EditorAppSet( appPath,
                                 app.Name,
                                 projectFile,
                                 localProjects,
                                 heads,
                                 localHeads,
                                 CloseReferences( references, catalogPackages ),
                                 broughtBy.ToDictionary( kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value, StringComparer.OrdinalIgnoreCase ),
                                 writtenPackages,
                                 excludedPackages,
                                 excludedTypes,
                                 writtenTypes,
                                 deploymentPackages );

        void AddBringer( string package, string head )
        {
            if( !broughtBy.TryGetValue( package, out var list ) ) broughtBy.Add( package, list = [] );
            if( !list.Contains( head, StringComparer.OrdinalIgnoreCase ) ) list.Add( head );
        }
    }

    // The catalog packages of the direct references and their dependencies that are catalog packages (a package outside
    // the catalog is not followed: its dependencies are unknown).
    internal static List<string> CloseReferences( IEnumerable<string> direct, IReadOnlyDictionary<string, IReadOnlyList<string>> catalogPackages )
    {
        var closed = new SortedSet<string>( StringComparer.OrdinalIgnoreCase );
        var todo = new Stack<string>( direct.Where( catalogPackages.ContainsKey ) );
        while( todo.TryPop( out var p ) )
        {
            if( !closed.Add( p ) ) continue;
            foreach( var d in catalogPackages[p] )
            {
                if( catalogPackages.ContainsKey( d ) && !closed.Contains( d ) ) todo.Push( d );
            }
        }
        return closed.ToList();
    }

    /// <summary>
    /// Gets the configurable types of a set: the ones of its kept packages that no single type entry excludes (the
    /// worker tells them: <see cref="AppSetResult.ExcludedModelTypes"/>).
    /// </summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="result">The set computed by the worker.</param>
    /// <returns>The full names of the types.</returns>
    public static IReadOnlyList<string> ConfigurableTypesOf( Catalog.Catalog catalog, AppSetResult result )
    {
        var keptSet = new HashSet<string>( result.Kept, StringComparer.OrdinalIgnoreCase );
        var excluded = new HashSet<string>( result.ExcludedModelTypes.Select( e => e.Type ), StringComparer.Ordinal );
        return catalog.Packages.Where( p => keptSet.Contains( p.PackageId ) )
                               .SelectMany( p => p.Types )
                               .Where( t => t.Configurable != null && !excluded.Contains( t.FullName ) )
                               .Select( t => t.FullName )
                               .ToList();
    }

    /// <summary>
    /// Gets the opt-in configurable types of Model packages, available to declare ("Name (Kind)": the features, the
    /// options, the singletons; a configurable real object belongs to the AppContext).
    /// </summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="packages">The package identifiers.</param>
    /// <returns>The types, ordered.</returns>
    public static IReadOnlyList<string> OptInTypes( Catalog.Catalog catalog, IEnumerable<string> packages )
    {
        var names = new HashSet<string>( packages, StringComparer.OrdinalIgnoreCase );
        return catalog.Packages.Where( p => names.Contains( p.PackageId ) )
                               .SelectMany( p => p.Types )
                               .Where( t => t.Configurable is { OptOut: false } c && c.Kind != "ConfigurableRealObject" )
                               .Select( t => $"{t.Configurable!.Name} ({t.Configurable.Kind})" )
                               .Distinct()
                               .Order( StringComparer.Ordinal )
                               .ToList();
    }

    /// <summary>
    /// Gets the opt-out configurable types of Model packages, that come on with them unless the configuration turns them
    /// off ("Name (Kind)"): whatever their kind (party features and options, client feature options, optional resource
    /// groups...); a singleton or a real object has no activation (never opt-out).
    /// </summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="packages">The package identifiers.</param>
    /// <returns>The types, ordered.</returns>
    public static IReadOnlyList<string> OptOutTypes( Catalog.Catalog catalog, IEnumerable<string> packages )
    {
        var names = new HashSet<string>( packages, StringComparer.OrdinalIgnoreCase );
        return catalog.Packages.Where( p => names.Contains( p.PackageId ) )
                               .SelectMany( p => p.Types )
                               .Where( t => t.Configurable is { OptOut: true } )
                               .Select( t => $"{t.Configurable!.Name} ({t.Configurable.Kind})" )
                               .Distinct()
                               .Order( StringComparer.Ordinal )
                               .ToList();
    }

    /// <summary>
    /// Gets the names of the other Apps whose set has a package: it is kept (in their references when the set is not
    /// computed).
    /// </summary>
    /// <param name="sets">The sets of the Apps.</param>
    /// <param name="set">The set of the App that is not considered.</param>
    /// <param name="package">The package.</param>
    /// <returns>The names of the Apps.</returns>
    public static IReadOnlyList<string> OtherAppsWith( IEnumerable<EditorAppSet> sets, EditorAppSet set, Catalog.PackageAnalysis package )
    {
        return sets.Where( s => s != set
                                && (s.Result != null
                                        ? s.Result.Kept.Contains( package.PackageId, StringComparer.OrdinalIgnoreCase )
                                        : s.References.Contains( package.PackageId, StringComparer.OrdinalIgnoreCase )) )
                   .Select( s => s.AppName )
                   .ToList();
    }

    // The entries of "Types" or "ExcludedTypes": their names (an object is a problem).
    static IEnumerable<string> ReadEntries( ImmutableConfigurationSection app, string key )
    {
        var s = app.TryGetSection( key );
        if( s == null ) yield break;
        foreach( var c in s.GetChildren() )
        {
            if( !string.IsNullOrWhiteSpace( c.Value ) ) yield return c.Value.Trim();
        }
    }

    // Whether the JSON text of an array has an object item.
    static bool HasObjectItem( string? json )
    {
        if( json == null ) return false;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse( json, new System.Text.Json.JsonDocumentOptions
            {
                CommentHandling = System.Text.Json.JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            } );
            return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array
                   && doc.RootElement.EnumerateArray().Any( i => i.ValueKind == System.Text.Json.JsonValueKind.Object );
        }
        catch( System.Text.Json.JsonException )
        {
            return false;
        }
    }

    // The project of a folder: "{Folder}.csproj" or its single project file (as the App builder finds it).
    static string? FindProjectFile( string folder, Func<string, string?> readText )
    {
        folder = Path.GetFullPath( folder );
        var named = Path.Combine( folder, Path.GetFileName( folder ) + ".csproj" );
        if( readText( named ) != null ) return named;
        if( !Directory.Exists( folder ) ) return null;
        var all = Directory.GetFiles( folder, "*.csproj" );
        return all.Length == 1 ? all[0] : null;
    }

    // What a project file says: its assembly name, its PackageReferences and the full paths of its ProjectReferences.
    sealed record ProjectRead( string AssemblyName, List<string> PackageReferences, List<string> ProjectReferences );

    static ProjectRead? ReadProjectFile( string projectFile, Func<string, string?> readText )
    {
        var text = readText( projectFile );
        if( text == null ) return null;
        XDocument doc;
        try
        {
            doc = XDocument.Parse( text );
        }
        catch( System.Xml.XmlException )
        {
            return null;
        }
        var assemblyName = doc.Descendants( "AssemblyName" ).Select( e => e.Value.Trim() ).FirstOrDefault( v => v.Length > 0 )
                           ?? Path.GetFileNameWithoutExtension( projectFile );
        var packages = new List<string>();
        foreach( var p in doc.Descendants( "PackageReference" ) )
        {
            if( (string?)p.Attribute( "Include" ) is string id && id.Length > 0 && !packages.Contains( id, StringComparer.OrdinalIgnoreCase ) ) packages.Add( id );
        }
        var dir = Path.GetDirectoryName( projectFile )!;
        var projects = new List<string>();
        foreach( var p in doc.Descendants( "ProjectReference" ) )
        {
            if( (string?)p.Attribute( "Include" ) is string path && path.Length > 0 )
            {
                projects.Add( Path.GetFullPath( Path.Combine( dir, path.Replace( '\\', Path.DirectorySeparatorChar ) ) ) );
            }
        }
        return new ProjectRead( assemblyName, packages, projects );
    }

    // Reads the package references of a local project and of the local projects that it references.
    static void ReadLocalProject( string projectFile,
                                  Func<string, string?> readText,
                                  HashSet<string> visited,
                                  List<string> localProjects,
                                  SortedSet<string> references )
    {
        if( !visited.Add( Path.GetFullPath( projectFile ) ) ) return;
        if( ReadProjectFile( projectFile, readText ) is not { } project ) return;
        localProjects.Add( project.AssemblyName );
        references.UnionWith( project.PackageReferences );
        foreach( var p in project.ProjectReferences ) ReadLocalProject( p, readText, visited, localProjects, references );
    }

    /// <summary>
    /// The roles of the sections of a configurable type that must be in the set of their App.
    /// </summary>
    static readonly HashSet<string> _typedRoles = new( StringComparer.Ordinal )
    {
        "Singleton", "PartyFeature", "PartyFeatureOption", "ClientFeature", "ClientFeatureOption"
    };

    /// <summary>
    /// Gets whether a package belongs to a Host only: CK.AppHost (<see cref="SolutionFiles.AppHostPackage"/>), the bootstrap
    /// of a Host. An App never references it; it may have it through a package that brings it (CK.AppHost.Desktop and the
    /// other runners are App packages).
    /// </summary>
    /// <param name="packageId">The package identifier.</param>
    /// <returns>True for CK.AppHost.</returns>
    public static bool IsHostOnly( string packageId ) => packageId.Equals( SolutionFiles.AppHostPackage, StringComparison.OrdinalIgnoreCase );

    /// <summary>
    /// Gets the Model packages in the set of an App: the kept ones of its computed set; without it (the worker failed,
    /// an old profile), the Model packages of its references but the excluded ones (S17: an excluded package is
    /// not in the set; what an exclusion cuts is unknown without the computed set).
    /// </summary>
    /// <param name="set">The set of the App.</param>
    /// <param name="catalog">The catalog.</param>
    /// <returns>The package identifiers (case insensitive).</returns>
    internal static HashSet<string> InSet( EditorAppSet set, Catalog.Catalog catalog )
    {
        if( set.Result != null ) return new HashSet<string>( set.Result.Kept, StringComparer.OrdinalIgnoreCase );
        var references = new HashSet<string>( set.References, StringComparer.OrdinalIgnoreCase );
        var excluded = new HashSet<string>( set.ExcludedPackages, StringComparer.OrdinalIgnoreCase );
        return new HashSet<string>( catalog.Packages.Where( p => p.IsModel && references.Contains( p.PackageId ) && !excluded.Contains( p.PackageId ) )
                                                    .Select( p => p.PackageId ),
                                    StringComparer.OrdinalIgnoreCase );
    }

    /// <summary>
    /// Gets the feature types of a package: its party features and client features (J1).
    /// </summary>
    /// <param name="package">The package.</param>
    /// <returns>Its feature types.</returns>
    internal static IEnumerable<Catalog.TypeAnalysis> FeatureTypes( Catalog.PackageAnalysis package )
        => package.Types.Where( t => t.Configurable?.Kind is "PartyFeature" or "PartyClientFeature" );

    /// <summary>
    /// Gets the packages of the set of an App that don't open the packages that require them (J1): the ones that bring
    /// features (<see cref="FeatureTypes"/>) none of which is declared in the App (a declaration that is not <c>false</c>,
    /// in the App or in the central <c>"Defaults"</c>; an opt-out feature is declared unless turned off). A package without
    /// features opens them by its presence.
    /// </summary>
    /// <param name="appPath">The path of the App.</param>
    /// <param name="catalog">The catalog.</param>
    /// <param name="kept">The Model assemblies of the set of the App.</param>
    /// <param name="nodes">The annotated properties of the central configuration (their roles and type names).</param>
    /// <param name="comparison">The comparison of the paths.</param>
    /// <returns>The closed packages and the names of their features (one of them to declare).</returns>
    internal static Dictionary<string, IReadOnlyList<string>> ClosedPackages( string appPath,
                                                                               Catalog.Catalog catalog,
                                                                               IReadOnlySet<string> kept,
                                                                               IReadOnlyList<EditorNodeData> nodes,
                                                                               StringComparison comparison )
    {
        var declared = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        var off = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        foreach( var n in nodes )
        {
            if( n.TypeName == null || n.Role is not ("PartyFeature" or "ClientFeature") ) continue;
            if( !n.Path.StartsWith( appPath + ":", comparison ) && !n.Path.StartsWith( "Defaults:", comparison ) ) continue;
            var key = $"{(n.Role == "ClientFeature" ? "PartyClientFeature" : "PartyFeature")}:{n.TypeName}";
            if( n.Kind == "Null" || (n.Kind == "Boolean" && n.Value == "false") ) off.Add( key );
            else declared.Add( key );
        }
        var result = new Dictionary<string, IReadOnlyList<string>>( StringComparer.OrdinalIgnoreCase );
        foreach( var p in catalog.Packages )
        {
            if( !p.IsModel || !kept.Contains( p.PackageId ) ) continue;
            var features = FeatureTypes( p ).ToList();
            if( features.Count == 0 ) continue;
            bool open = features.Any( t =>
            {
                var key = $"{t.Configurable!.Kind}:{t.Configurable.Name}";
                return declared.Contains( key ) || (t.Configurable.OptOut && !off.Contains( key ));
            } );
            if( !open ) result.Add( p.PackageId, features.Select( t => t.Configurable!.Name ).Distinct().Order( StringComparer.Ordinal ).ToList() );
        }
        return result;
    }

    /// <summary>
    /// Gets the requirements of a package (C4/C5): the first Model packages of the catalog that its dependencies reach,
    /// through the other ones (an ".Abstractions" package that depends on a Model package);
    /// a Model package stops the walk (its own requirements are its business), a package outside the catalog is not
    /// followed (its dependencies are unknown).
    /// </summary>
    /// <param name="package">The package.</param>
    /// <param name="packages">The packages of the catalog by identifier.</param>
    /// <returns>The identifiers of its requirements, in the order of its dependencies.</returns>
    internal static IReadOnlyList<string> ModelRequirements( Catalog.PackageAnalysis package, IReadOnlyDictionary<string, Catalog.PackageAnalysis> packages )
    {
        var result = new List<string>();
        var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase ) { package.PackageId };
        Walk( package );
        return result;

        void Walk( Catalog.PackageAnalysis p )
        {
            foreach( var d in p.Dependencies )
            {
                if( !visited.Add( d.PackageId ) || !packages.TryGetValue( d.PackageId, out var dp ) ) continue;
                if( dp.IsModel ) result.Add( dp.PackageId );
                else Walk( dp );
            }
        }
    }

    /// <summary>
    /// Gets the exclusions that cut a Model package from the set of an App: the excluded packages (<c>"*, X"</c> entries)
    /// that bring it, when it is cut and not excluded itself. Adding it can't bring it back: the roots of the engine are
    /// the head assemblies of the bin, and an excluded package that references it keeps it out whatever the App project
    /// references.
    /// </summary>
    /// <param name="set">The set of the App.</param>
    /// <param name="catalog">The catalog.</param>
    /// <param name="package">The package.</param>
    /// <returns>The <c>"*, X"</c> entries that cut it, empty when it is not cut (or excluded itself).</returns>
    internal static IReadOnlyList<string> CutBy( EditorAppSet set, Catalog.Catalog catalog, Catalog.PackageAnalysis package )
    {
        if( set.Result == null
            || !package.IsModel
            || !set.Result.Cut.Contains( package.PackageId, StringComparer.OrdinalIgnoreCase )
            || set.ExcludedPackages.Contains( package.PackageId, StringComparer.OrdinalIgnoreCase ) )
        {
            return [];
        }
        var dependencies = CatalogDependencies( catalog );
        return set.ExcludedPackages.Where( e => CloseReferences( [e], dependencies ).Contains( package.PackageId, StringComparer.OrdinalIgnoreCase ) )
                                   .Select( e => $"*, {e}" )
                                   .ToList();
    }

    /// <summary>
    /// Adds to the properties of a view the configurable real objects and singletons that are there without a section
    /// (<see cref="ImplicitKind"/>): a singleton whose type is in the computed set of its App, a real object whose type is
    /// in the computed set of an App of its AppContext. They are inserted at the end of their App, before the Apps of
    /// their AppContext. A set that is not computed adds nothing.
    /// </summary>
    /// <param name="nodes">The properties of the view (in document order).</param>
    /// <param name="sets">The sets of the Apps of the view (<see cref="For"/>).</param>
    /// <param name="catalog">The catalog.</param>
    /// <returns>The properties with the implicit ones.</returns>
    public static IReadOnlyList<EditorNodeData> AddImplicit( IReadOnlyList<EditorNodeData> nodes, IReadOnlyList<EditorAppSet> sets, Catalog.Catalog catalog )
    {
        // The names to add by the path of their App or AppContext.
        var byParent = new Dictionary<string, SortedSet<string>>( StringComparer.OrdinalIgnoreCase );
        foreach( var set in sets )
        {
            if( set.Result == null ) continue;
            foreach( var fullName in set.ConfigurableTypes )
            {
                if( catalog.FindType( fullName )?.Type.Configurable is not { } c ) continue;
                var parent = c.Kind switch
                {
                    "ConfigurableSingleton" => set.AppPath,
                    "ConfigurableRealObject" => AppContextPath( set ),
                    _ => null
                };
                if( parent == null ) continue;
                if( !byParent.TryGetValue( parent, out var names ) ) byParent.Add( parent, names = new SortedSet<string>( StringComparer.OrdinalIgnoreCase ) );
                names.Add( c.Name );
            }
        }
        if( byParent.Count == 0 ) return nodes;
        var result = new List<EditorNodeData>( nodes );
        foreach( var (parentPath, names) in byParent )
        {
            int i = result.FindIndex( n => n.Path.Equals( parentPath, _comparison ) );
            if( i < 0 || result[i].Kind != "Object" ) continue;
            var parent = result[i];
            var written = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
            int insert = -1;
            int end = i + 1;
            for( ; end < result.Count && result[end].Depth > parent.Depth; ++end )
            {
                var n = result[end];
                if( n.Depth != parent.Depth + 1 ) continue;
                written.Add( n.Name );
                if( insert < 0 && (n.Name.Equals( "App", _comparison ) || n.Name.Equals( "Apps", _comparison )) ) insert = end;
            }
            result.InsertRange( insert < 0 ? end : insert,
                                names.Where( x => !written.Contains( x ) )
                                     .Select( x => new EditorNodeData( $"{parent.Path}:{x}", x, parent.Depth + 1, ImplicitKind, null, null ) ) );
        }
        return result;
    }

    /// <summary>
    /// Gets the party features that are active in the parties of the Apps without being written there: by the path of
    /// each party of an App whose set is computed (the "Local" of its "AppIdentity" or of a tenant, written or not, and
    /// their remotes), the keys of the features of its side (a local party: parent section kind "Local" or "Party"; a
    /// remote: "Remote" or "Party") in the computed set of the App that the party doesn't write while they are active
    /// there: the nearest declaration of their key in the levels of the party (<see cref="EditorLevels"/>: the
    /// "Defaults" above it) is not false or, without declaration, the feature is opt-out (as the run time decides it).
    /// A party of an App whose set is not computed is not there: what is active there is unknown.
    /// <para>
    /// The checker checks them as declared features (<see cref="ConfigurationChecker.Check"/>: their requirements and
    /// their options), the view shows them (<see cref="AddImplicitParties"/>). The properties may already have them: an
    /// implicit property is not written.
    /// </para>
    /// </summary>
    /// <param name="nodes">The properties of the view (in document order).</param>
    /// <param name="sets">The sets of the Apps of the view (<see cref="For"/>).</param>
    /// <param name="catalog">The catalog.</param>
    /// <returns>The keys of the features, by the path of their party.</returns>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> ImplicitFeatures( IReadOnlyList<EditorNodeData> nodes, IReadOnlyList<EditorAppSet> sets, Catalog.Catalog catalog )
    {
        var result = new Dictionary<string, IReadOnlyList<string>>( StringComparer.OrdinalIgnoreCase );
        foreach( var (party, features) in GetImplicitFeatures( nodes, sets, catalog ) ) result.TryAdd( party, features.Select( f => f.Key ).ToList() );
        return result;
    }

    static List<(string Party, List<(string Key, Catalog.ConfigurableType Type)> Features)> GetImplicitFeatures( IReadOnlyList<EditorNodeData> nodes,
                                                                                                                 IReadOnlyList<EditorAppSet> sets,
                                                                                                                 Catalog.Catalog catalog )
    {
        var result = new List<(string, List<(string, Catalog.ConfigurableType)>)>();
        // The properties (a removed one of a deployment is not) and the written ones.
        var all = new Dictionary<string, EditorNodeData>( StringComparer.OrdinalIgnoreCase );
        var written = new Dictionary<string, EditorNodeData>( StringComparer.OrdinalIgnoreCase );
        foreach( var n in nodes )
        {
            if( n.Origin == EditorTree.RemovedOrigin || n.Kind == EditorAnnotations.AbsentKind ) continue;
            all.TryAdd( n.Path, n );
            if( n.Kind != ImplicitKind ) written.TryAdd( n.Path, n );
        }
        foreach( var set in sets )
        {
            if( set.Result == null ) continue;
            var identity = $"{set.AppPath}:AppIdentity";
            if( !all.TryGetValue( identity, out var id ) || id.Kind is not ("Object" or ImplicitKind) ) continue;
            var features = set.ConfigurableTypes.Select( t => catalog.FindType( t )?.Type.Configurable )
                                                .OfType<Catalog.ConfigurableType>()
                                                .Where( c => c.Kind == "PartyFeature" )
                                                .ToList();
            foreach( var party in Children( identity + ":Tenants" ).Where( IsParty ).Select( n => n.Path ).Prepend( identity ) )
            {
                // The local party is there, written (a section) or not.
                var local = $"{party}:Local";
                if( !written.TryGetValue( local, out var l ) || l.Kind == "Object" ) Add( local, "Local" );
                foreach( var remote in Children( party + ":Remotes" ).Where( IsParty ) ) Add( remote.Path, "Remote" );
            }

            void Add( string party, string side )
            {
                var levels = EditorLevels.Of( party );
                var keys = features.Where( c => c.ParentSectionKind == side || c.ParentSectionKind == "Party" )
                                   .Select( c => (Key: c.SectionKey ?? c.Name, Type: c) )
                                   .Where( f => !written.ContainsKey( $"{party}:{f.Key}" ) && IsActive( levels, f.Key, f.Type ) )
                                   .DistinctBy( f => f.Key, StringComparer.OrdinalIgnoreCase )
                                   .OrderBy( f => f.Key, StringComparer.OrdinalIgnoreCase )
                                   .ToList();
                result.Add( (party, keys) );
            }
        }
        return result;

        // The written children of a property, in document order.
        IEnumerable<EditorNodeData> Children( string path )
            => nodes.Where( n => n.Kind != ImplicitKind
                                 && n.Origin != EditorTree.RemovedOrigin
                                 && n.Path.Length > path.Length + 1
                                 && n.Path.StartsWith( path + ":", _comparison )
                                 && n.Path.IndexOf( ':', path.Length + 1 ) < 0 );

        // A tenant or a remote: a section that is not their "Defaults".
        static bool IsParty( EditorNodeData n ) => n.Kind == "Object" && !n.Name.Equals( "Defaults", _comparison );

        // The nearest declaration decides (not false: active), none: an opt-out feature is active.
        bool IsActive( IReadOnlyList<string> levels, string key, Catalog.ConfigurableType c )
        {
            foreach( var level in levels )
            {
                if( written.TryGetValue( $"{level}:{key}", out var d ) ) return !(d.Kind == "Null" || (d.Kind == "Boolean" && d.Value == "false"));
            }
            return c.OptOut;
        }
    }

    /// <summary>
    /// Adds to the properties of a view the structure of the "AppIdentity" of each App and the party features that are
    /// active in its parties without being written there (<see cref="ImplicitKind"/>), with the client features that the
    /// ones of a client require: each one has its page.
    /// <list type="bullet">
    ///   <item>
    ///   The structure: the "AppIdentity" (written or implicit) has its "Local" (role "Party"), its "Remotes" and its
    ///   "Tenants"; each tenant has its "Local" and its "Remotes". The missing ones are inserted at the end of their parent.
    ///   </item>
    ///   <item>
    ///   The features of a party (a "Local" of the "AppIdentity" or of a tenant, a remote of them), role "PartyFeature":
    ///   the ones that are active there without being written (<see cref="ImplicitFeatures"/>), inserted at the end of
    ///   their party.
    ///   </item>
    /// </list>
    /// </summary>
    /// <param name="nodes">The typed properties of the view (in document order).</param>
    /// <param name="sets">The sets of the Apps of the view (<see cref="For"/>).</param>
    /// <param name="catalog">The catalog.</param>
    /// <returns>The properties with the implicit structure and features.</returns>
    public static IReadOnlyList<EditorNodeData> AddImplicitParties( IReadOnlyList<EditorNodeData> nodes, IReadOnlyList<EditorAppSet> sets, Catalog.Catalog catalog )
    {
        var result = new List<EditorNodeData>( nodes );
        bool changed = false;
        // The written properties (a removed one of a deployment is not).
        var byPath = new Dictionary<string, EditorNodeData>( StringComparer.OrdinalIgnoreCase );
        foreach( var n in nodes )
        {
            if( n.Origin != EditorTree.RemovedOrigin ) byPath.TryAdd( n.Path, n );
        }
        foreach( var set in sets )
        {
            var identity = $"{set.AppPath}:AppIdentity";
            if( !byPath.TryGetValue( identity, out var id ) || id.Kind is not ("Object" or ImplicitKind) ) continue;
            var parties = new List<string> { identity };
            var tenants = $"{identity}:Tenants:";
            parties.AddRange( byPath.Values.Where( n => n.Path.StartsWith( tenants, _comparison )
                                                        && n.Path.IndexOf( ':', tenants.Length ) < 0
                                                        && n.Kind == "Object"
                                                        && !n.Name.Equals( "Defaults", _comparison ) )
                                           .Select( n => n.Path ) );
            foreach( var party in parties )
            {
                Ensure( party, "Local", "Party" );
                Ensure( party, "Remotes", null );
                if( party == identity ) Ensure( party, "Tenants", null );
            }
        }
        // The features active without being written, at the end of their party.
        foreach( var (party, features) in GetImplicitFeatures( nodes, sets, catalog ) )
        {
            if( features.Count == 0 ) continue;
            int i = IndexOf( party );
            if( i < 0 ) continue;
            var p = result[i];
            result.InsertRange( SubtreeEnd( i ),
                                features.Select( f => new EditorNodeData( $"{p.Path}:{f.Key}", f.Key, p.Depth + 1, ImplicitKind, null, null,
                                                                          Role: "PartyFeature", TypeName: f.Type.Name ) ) );
            changed = true;
        }
        // The client features that the ones of a client require, at the end of their client.
        foreach( var client in nodes.Where( n => n.Kind == "Object" && n.Origin != EditorTree.RemovedOrigin && EditorRequirements.IsClient( n.Path ) ) )
        {
            if( sets.FirstOrDefault( s => client.Path.StartsWith( $"{s.AppPath}:AppIdentity:", _comparison ) ) is not { Result: not null } set ) continue;
            var written = nodes.Where( n => n.Depth == client.Depth + 1
                                            && n.Kind != ImplicitKind
                                            && n.Kind != EditorAnnotations.AbsentKind
                                            && n.Origin != EditorTree.RemovedOrigin
                                            && n.Path.StartsWith( client.Path + ":", _comparison ) );
            var required = EditorRequirements.RequiredClientFeatures( catalog, written ).Where( r => set.ConfigurableTypes.Contains( r.Type.FullName ) ).ToList();
            int i = required.Count > 0 ? IndexOf( client.Path ) : -1;
            if( i < 0 ) continue;
            result.InsertRange( SubtreeEnd( i ),
                                required.Select( r => r.Type.Configurable!.Name )
                                        .Select( name => new EditorNodeData( $"{client.Path}:{name}", name, client.Depth + 1, ImplicitKind, null, null,
                                                                             Role: "ClientFeature", TypeName: name ) ) );
            changed = true;
        }
        return changed ? result : nodes;

        // A child of the structure, added at the end of its parent when it is not written.
        void Ensure( string parent, string name, string? role )
        {
            var path = $"{parent}:{name}";
            if( IndexOf( path ) >= 0 ) return;
            int i = IndexOf( parent );
            if( i < 0 ) return;
            result.Insert( SubtreeEnd( i ), new EditorNodeData( path, name, result[i].Depth + 1, ImplicitKind, null, null, Role: role ) );
            changed = true;
        }

        int IndexOf( string path ) => result.FindIndex( n => n.Path.Equals( path, _comparison ) && n.Origin != EditorTree.RemovedOrigin );

        // The index after the properties below the one at index i (document order: they follow it, deeper).
        int SubtreeEnd( int i )
        {
            int end = i + 1;
            while( end < result.Count && result[end].Depth > result[i].Depth ) ++end;
            return end;
        }
    }

    // The path of the AppContext of an App ("AppContexts:Front" for "AppContexts:Front:App" or "AppContexts:Front:Apps:$Front").
    static string? AppContextPath( EditorAppSet set )
    {
        var segments = set.AppPath.Split( ':' );
        return segments.Length >= 3 ? $"{segments[0]}:{segments[1]}" : null;
    }

    /// <summary>
    /// Checks the sets of the Apps: their packages and exclusions in the central view, the sections of their
    /// configurable types in every view.
    /// </summary>
    /// <param name="sets">The sets of the Apps of the view (<see cref="For"/>).</param>
    /// <param name="nodes">The typed nodes of the view.</param>
    /// <param name="catalog">The catalog.</param>
    /// <param name="isCentral">
    /// Whether the view is the central configuration (where "Types" is written), otherwise a deployment (a missing package
    /// is added to it).
    /// </param>
    /// <param name="problems">Collects the problems.</param>
    public static void Check( IReadOnlyList<EditorAppSet> sets,
                              IReadOnlyList<EditorNodeData> nodes,
                              Catalog.Catalog catalog,
                              bool isCentral,
                              List<EditorProblemData> problems )
    {
        if( sets.Count == 0 ) return;
        foreach( var set in sets )
        {
            if( isCentral ) CheckPackages( set, nodes, catalog, problems );
            if( set.Result != null ) CheckSections( set, set.Result, nodes, catalog, isCentral, problems );
        }
        CheckSharedRealObjects( sets, nodes, catalog, problems );
    }

    // A real object is there in the AppContext when one of its Apps holds it: an App that excludes it doesn't have it.
    static void CheckSharedRealObjects( IReadOnlyList<EditorAppSet> sets, IReadOnlyList<EditorNodeData> nodes, Catalog.Catalog catalog, List<EditorProblemData> problems )
    {
        foreach( var set in sets )
        {
            if( set.Result == null || AppContextPath( set ) is not { } appContext ) continue;
            foreach( var e in set.ExcludedConfigurableTypes )
            {
                if( catalog.FindType( e.TypeName )?.Type.Configurable is not { Kind: "ConfigurableRealObject" } c ) continue;
                var others = sets.Where( o => o != set
                                              && o.Result != null
                                              && appContext.Equals( AppContextPath( o ), _comparison )
                                              && o.ConfigurableTypes.Contains( e.TypeName, StringComparer.Ordinal ) )
                                 .Select( o => o.AppName )
                                 .ToList();
                if( others.Count == 0 ) continue;
                problems.Add( new EditorProblemData( NodePath( nodes, set.AppPath ), "Info",
                                                     $"The real object '{c.Name}' of the AppContext is excluded from the App '{set.AppName}'{(e.Entry != null ? $" ('{e.Entry}')" : "")}: it is there in {Names( others )} only." ) );
            }
        }
    }

    static void CheckPackages( EditorAppSet set,
                               IReadOnlyList<EditorNodeData> nodes,
                               Catalog.Catalog catalog,
                               List<EditorProblemData> problems )
    {
        var appPath = NodePath( nodes, set.AppPath );
        var typesPath = NodePath( nodes, $"{set.AppPath}:Types" );
        var excludedPath = NodePath( nodes, $"{set.AppPath}:ExcludedTypes" );
        if( set.ProjectFile == null )
        {
            problems.Add( new EditorProblemData( appPath, "Info", $"The project of the App '{set.AppName}' is not found: its references are unknown, its set is not computed." ) );
            return;
        }
        // An object in the "Types" (the build refuses it): a type is its name, its kind is never configured.
        if( HasObjectItem( nodes.FirstOrDefault( n => n.Path.Equals( typesPath, _comparison ) )?.Value ) )
        {
            problems.Add( new EditorProblemData( typesPath, "Error", "A type is its assembly qualified name. The kind of an external type is declared by an adapter package ([assembly: AddType( typeof( X ), kind )]), not by the configuration." ) );
        }
        // A package in the "Types" (the build refuses it): the packages of an App are the references of its App project.
        foreach( var p in set.WrittenPackages )
        {
            var message = $"'*, {p}' is a package: the packages of an App are the references of its App project, its \"Types\" has single types only.";
            if( set.LocalProjects.Contains( p, StringComparer.OrdinalIgnoreCase ) )
            {
                problems.Add( new EditorProblemData( typesPath, "Error", $"{message} '{p}' is its local code: remove the entry.",
                                                     Fix: EditorProblemData.RemoveTypesEntryFix, FixArgument: $"*, {p}" ) );
            }
            else if( catalog.Packages.FirstOrDefault( c => c.PackageId.Equals( p, StringComparison.OrdinalIgnoreCase ) ) is { } package )
            {
                problems.Add( new EditorProblemData( typesPath, "Error", $"{message} Make '{package.PackageId}' a reference of the App project.",
                                                     Fix: EditorProblemData.MakeReferenceFix, FixArgument: package.PackageId ) );
            }
            else
            {
                problems.Add( new EditorProblemData( typesPath, "Error", $"{message} '{p}' is not a package of the catalog." ) );
            }
        }
        // A PackageReference to CK.AppHost: the package of a Host, never of an App (a runner package may bring it).
        foreach( var h in set.Heads.Where( IsHostOnly ) )
        {
            problems.Add( new EditorProblemData( appPath, "Warning",
                                                 $"The App project references '{h}', the package of a Host: an App never references it, remove the reference.",
                                                 Fix: EditorProblemData.RemoveReferenceFix, FixArgument: h ) );
        }
        // A PackageReference that another head brings: optimized out, the set is the same (never silently).
        foreach( var h in set.RedundantHeads.Where( h => !IsHostOnly( h ) ) )
        {
            problems.Add( new EditorProblemData( appPath, "Info",
                                                 $"The PackageReference '{h}' of the App project is brought by {Names( set.BroughtBy[h] )}: it can be optimized out (the set is the same; the package then comes at the version that they require).",
                                                 Fix: EditorProblemData.OptimizeOutFix, FixArgument: h ) );
        }
        // An excluded head that nothing else brings (the engine warns too): its reference is removed, never excluded.
        foreach( var p in set.ExcludedPackages )
        {
            var head = set.FindRootHead( p );
            if( head == null ) continue;
            if( set.LocalHeads.Contains( head, StringComparer.OrdinalIgnoreCase ) )
            {
                problems.Add( new EditorProblemData( excludedPath, "Warning",
                                                     $"'*, {p}' excludes the local project '{head}' that the App project references: remove its ProjectReference rather than excluding it." ) );
            }
            else
            {
                problems.Add( new EditorProblemData( excludedPath, "Warning",
                                                     $"'*, {p}' excludes the PackageReference '{head}' of the App project, that nothing else brings: remove the reference rather than excluding it.",
                                                     Fix: EditorProblemData.RemoveReferenceFix, FixArgument: head ) );
            }
        }
        if( set.Error != null )
        {
            problems.Add( new EditorProblemData( appPath, "Warning", $"The set of the App '{set.AppName}' is not computed: {set.Error}" ) );
            return;
        }
        var r = set.Result;
        if( r == null ) return;
        foreach( var p in r.UnmatchedExclusions )
        {
            problems.Add( new EditorProblemData( excludedPath, "Warning",
                                                 $"The excluded package '*, {p}' is not a package of the App: the exclusion matches nothing, remove it.",
                                                 Fix: EditorProblemData.RemoveExclusionFix, FixArgument: $"*, {p}" ) );
        }
        foreach( var t in r.UnmatchedExcludedTypes )
        {
            // The worker knows the packages only: a type of the local code of the App is excluded by the build.
            if( IsLocalExclusion( set, catalog, t ) ) continue;
            problems.Add( new EditorProblemData( excludedPath, "Warning",
                                                 $"The excluded type '{t}' excludes no type of the set of the App: remove it.",
                                                 Fix: EditorProblemData.RemoveExclusionFix, FixArgument: t ) );
        }
        foreach( var b in r.BrokenRequirements )
        {
            var exclude = catalog.FindType( b.Type ) is { } found ? $"{b.Type}, {found.Assembly.Name}" : null;
            problems.Add( new EditorProblemData( excludedPath, "Error",
                                                 $"The type '{b.Type}' of the set requires '{b.Target}' ({b.Relation}) that '{b.ExcludedBy}' excludes: exclude it as well, or include the target again.",
                                                 Fix: exclude != null ? EditorProblemData.ExcludeFix : null, FixArgument: exclude ) );
        }
    }

    static void CheckSections( EditorAppSet set,
                               AppSetResult r,
                               IReadOnlyList<EditorNodeData> nodes,
                               Catalog.Catalog catalog,
                               bool isCentral,
                               List<EditorProblemData> problems )
    {
        var prefix = set.AppPath + ":";
        var kept = new HashSet<string>( r.Kept, StringComparer.OrdinalIgnoreCase );
        var cut = new HashSet<string>( r.Cut, StringComparer.OrdinalIgnoreCase );
        foreach( var n in nodes )
        {
            if( n.Role == null || n.TypeName == null || !_typedRoles.Contains( n.Role ) ) continue;
            if( !n.Path.StartsWith( prefix, _comparison ) || n.Value == "false" ) continue;
            var packages = catalog.FindConfigurable( n.TypeName )
                                  .Select( c => c.Package.PackageId )
                                  .Distinct( StringComparer.OrdinalIgnoreCase )
                                  .ToList();
            // Unknown to the catalog (the checker says so), in the set, or its local code.
            if( packages.Count == 0
                || packages.Any( kept.Contains )
                || packages.Any( p => set.LocalProjects.Contains( p, StringComparer.OrdinalIgnoreCase ) ) )
            {
                continue;
            }
            var packageId = packages[0];
            // The local code of another App: no package brings it.
            if( catalog.FindConfigurable( n.TypeName ).All( c => c.Package.IsLocal ) )
            {
                problems.Add( new EditorProblemData( n.Path, "Warning",
                                                     $"'{n.TypeName}' is not in the set of the App '{set.AppName}': it is the local code '{packageId}' of another App (a type of the local code exists only in its App)." ) );
                continue;
            }
            if( packages.Any( cut.Contains ) )
            {
                problems.Add( new EditorProblemData( n.Path, "Warning",
                                                     $"'{n.TypeName}' is not in the set of the App '{set.AppName}': its package '{packageId}' is cut by an exclusion." ) );
            }
            else if( isCentral )
            {
                problems.Add( new EditorProblemData( n.Path, "Warning",
                                                     $"'{n.TypeName}' is not in the set of the App '{set.AppName}': the App doesn't reference its package '{packageId}'.",
                                                     Fix: EditorProblemData.AddPackageFix, FixArgument: packageId ) );
            }
            else
            {
                // In a deployment view, the fix adds the package to the deployment ("Deployment:Apps:$Name:Packages").
                problems.Add( new EditorProblemData( n.Path, "Warning",
                                                     $"'{n.TypeName}' is not in the set of the App '{set.AppName}': neither the App nor the deployment references its package '{packageId}' (the deployment can add it; its version is a '//ck-package' line of the script that builds the assets).",
                                                     Fix: EditorProblemData.AddPackageFix, FixArgument: packageId ) );
            }
        }
    }

    // Whether an excluded type ("Full.Name, Assembly") is a type of the local code of the App.
    static bool IsLocalExclusion( EditorAppSet set, Catalog.Catalog catalog, string entry )
    {
        int comma = entry.IndexOf( ',' );
        if( comma <= 0 ) return false;
        var assembly = entry[(comma + 1)..].Trim();
        return set.LocalProjects.Contains( assembly, StringComparer.OrdinalIgnoreCase )
               && catalog.FindType( entry[..comma].Trim() ) is { } t
               && t.Package.IsLocal
               && t.Assembly.Name.Equals( assembly, StringComparison.OrdinalIgnoreCase );
    }

    // At most 3 quoted names, then how many more.
    internal static string Names( IReadOnlyList<string> names )
    {
        var shown = string.Join( ", ", names.Take( 3 ).Select( n => $"'{n}'" ) );
        return names.Count > 3 ? $"{shown} and {names.Count - 3} more" : shown;
    }

    // The path of a node as the document writes it (the configuration paths are case insensitive).
    static string NodePath( IReadOnlyList<EditorNodeData> nodes, string path )
        => nodes.FirstOrDefault( n => n.Path.Equals( path, _comparison ) )?.Path ?? path;
}
