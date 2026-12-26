using CK.Configurator.Catalog;
using CK.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CatalogModel = CK.Configurator.Catalog.Catalog;

namespace CK.Configurator;

/// <summary>
/// The analysis of the sections of the Apps by the CKonf plugins of the profile (KP4): the worker of the catalog
/// configures each App as its build does and runs the analyzers of the models of its sections
/// (<see cref="AnalyzeRequest"/>). Their problems join the ones of the view (the layer "Plugin"), their entries and
/// previews are the state of the sections (<see cref="Reports"/>): the editors of the sections show them.
/// <para>
/// The problems and the reports are the ones of the central view only: the sections of an App are the ones of the central
/// configuration (a deployment changes no compile time choice). The merged configuration of a deployment is analyzed for
/// its drawings (its URLs are its own ones), when its architecture is read (<see cref="EditorPartytecture"/>).
/// </para>
/// <para>
/// A section is analyzed as the application reads it (DF1): with the values of the "Defaults" above it
/// (<see cref="EditorLevels"/>). So is a section that a party doesn't write and that a "Defaults" gives it. A problem of an
/// inherited value is on the value where it is written, once (DF2).
/// </para>
/// <para>
/// An App whose AppContext has a running worker of its local code (<see cref="EditorLocalCode.FindServer"/>) is analyzed
/// by it, with its local code (LW5, LW6). The worker of the catalog analyzes it otherwise, or when the plugins can't run
/// with the local code (LW8): an information on the AppContext says why. The worker of the catalog doesn't know the types
/// of the local code: what it says of their entries is ignored.
/// </para>
/// </summary>
sealed class EditorPluginReports
{
    const StringComparison _comparison = StringComparison.OrdinalIgnoreCase;

    // The results of the last update, by request (and worker of the local code): an update with the same requests asks
    // nothing.
    Dictionary<string, (AnalyzeResult? Result, string? Fallback)> _cache = new( StringComparer.Ordinal );
    // The plugins of an opened catalog (asked once).
    sealed record Plugins( ConfiguratorCatalogService.OpenedCatalog Catalog, IReadOnlySet<string> Models, IReadOnlyList<string> Packages );
    volatile Plugins? _plugins;
    IReadOnlyList<SectionReport> _reports = [];
    // The Apps that have a configurable real object, by the path of its section.
    IReadOnlyDictionary<string, IReadOnlyList<string>> _realObjectApps = new Dictionary<string, IReadOnlyList<string>>();
    IReadOnlyList<(string AppPath, string Reason)> _skipped = [];
    IReadOnlyList<(string AppContextPath, string Reason)> _fallbacks = [];
    // The entries of the local code that no worker of the local code checked, by App.
    IReadOnlyList<(string AppPath, IReadOnlyList<string> Entries)> _unchecked = [];

    /// <summary>
    /// The layer of the problems of the plugins.
    /// </summary>
    public const string Layer = "Plugin";

    /// <summary>
    /// The fix of a plugin that adds an entry (the <see cref="EditorProblemData.FixArgument"/>) to the list of type names
    /// at the path of the problem.
    /// </summary>
    public const string AddEntryFix = "AddEntry";

    /// <summary>
    /// The fix of a plugin, or of an ambiguous duration, that sets the JSON value (the
    /// <see cref="EditorProblemData.FixArgument"/>) at the path of the problem.
    /// </summary>
    public const string SetValueFix = "SetValue";

    /// <summary>
    /// Gets the reports of the sections of the last update.
    /// </summary>
    public IReadOnlyList<SectionReport> Reports => _reports;

    /// <summary>
    /// Gets the paths of the Apps whose types have a configurable real object, by the path of its section: a section that
    /// the plugins don't analyze is not here.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> RealObjectApps => _realObjectApps;

    /// <summary>
    /// The preview group of all the Poco types of a frontier (CK.Cris.CKonf). It is long: the state of the editor has only
    /// its count, <see cref="GetFrontierTypes"/> gets it.
    /// </summary>
    public const string TypesPreview = "All types";

    /// <summary>
    /// Gets the Poco types of a frontier: the items of its preview <see cref="TypesPreview"/>.
    /// </summary>
    /// <param name="path">The path of the frontier.</param>
    /// <returns>The items, empty when no report has them.</returns>
    public IReadOnlyList<ReportPreview> GetFrontierTypes( string path )
    {
        return _reports.FirstOrDefault( r => r.Path.Equals( path, _comparison ) )?.Previews.Where( p => p.Group == TypesPreview ).ToList() ?? [];
    }

    /// <summary>
    /// Clears the reports (the solution is closed).
    /// </summary>
    public void Clear()
    {
        _cache.Clear();
        _plugins = null;
        _reports = [];
        _realObjectApps = new Dictionary<string, IReadOnlyList<string>>();
        _skipped = [];
        _fallbacks = [];
        _unchecked = [];
    }

    /// <summary>
    /// Analyzes the sections of the Apps of the central view whose models have analyzers.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="opened">The opened catalog, null when it is not opened.</param>
    /// <param name="catalog">The catalog (with the local code of the Apps).</param>
    /// <param name="centralFile">The file of the central configuration.</param>
    /// <param name="centralText">Its text.</param>
    /// <param name="sets">The sets of the Apps of the central view.</param>
    /// <param name="localCode">The local code of the Apps (the workers of their AppContexts).</param>
    /// <returns>The awaitable.</returns>
    public async Task UpdateAsync( IActivityMonitor monitor,
                                   ConfiguratorCatalogService.OpenedCatalog? opened,
                                   CatalogModel? catalog,
                                   string centralFile,
                                   string centralText,
                                   IReadOnlyList<EditorAppSet> sets,
                                   EditorLocalCode localCode )
    {
        _reports = [];
        _realObjectApps = new Dictionary<string, IReadOnlyList<string>>();
        _skipped = [];
        _fallbacks = [];
        _unchecked = [];
        if( opened == null || catalog == null || sets.Count == 0 ) return;
        var models = (await GetPluginsAsync( monitor, opened ).ConfigureAwait( false )).Models;
        if( models.Count == 0 ) return;
        IReadOnlyList<EditorNodeData> nodes = EditorTree.Parse( centralText ).Flatten( withOrigin: false );
        nodes = EditorAppSets.AddImplicit( nodes, sets, catalog );
        var implicitFeatures = EditorAppSets.ImplicitFeatures( nodes, sets, catalog );
        var byPath = ByPath( nodes );
        var written = ConfigurationChecker.SectionModels( nodes, catalog, implicitFeatures );
        var sectionModels = WithInherited( written, implicitFeatures, byPath, catalog );
        var cache = new Dictionary<string, (AnalyzeResult?, string?)>( StringComparer.Ordinal );
        var reports = new List<SectionReport>();
        var realObjectApps = new Dictionary<string, IReadOnlyList<string>>( StringComparer.OrdinalIgnoreCase );
        var skipped = new List<(string, string)>();
        var fallbacks = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
        var notChecked = new List<(string, IReadOnlyList<string>)>();
        foreach( var set in sets )
        {
            var sections = GetSections( set.AppPath, sectionModels, written, models );
            if( sections.Count == 0 ) continue;
            var appContext = EditorLocalCode.AppContextOf( set );
            var (local, pluginsFailure) = appContext != null ? localCode.FindServer( appContext ) : default;
            var request = new AnalyzeRequest
            {
                AppSet = new AppSetRequest { References = set.References, ExcludedPackages = set.ExcludedPackages, ExcludedTypes = set.ExcludedTypes },
                Types = set.WrittenTypes,
                LocalAssemblies = local != null ? set.LocalProjects : [],
                CentralFile = centralFile,
                Configuration = centralText,
                App = set.AppName,
                AppPath = set.AppPath,
                Sections = sections
            };
            // The results of a worker of the local code change with its code.
            var key = $"{local?.Identity}\n{WorkerProtocol.Write( new WorkerRequest { Analyze = request } )}";
            if( !_cache.TryGetValue( key, out var cached ) )
            {
                using( monitor.OpenInfo( $"Analyzing {sections.Count} section(s) of the App '{set.AppName}' with the CKonf plugins." ) )
                {
                    cached = await AnalyzeAsync( monitor, opened, local, pluginsFailure, request ).ConfigureAwait( false );
                }
            }
            // A failed request is asked again by the next update.
            if( cached.Result != null ) cache[key] = cached;
            if( cached.Fallback != null ) fallbacks.TryAdd( set.AppPath[..set.AppPath.IndexOf( ':', "AppContexts:".Length )], cached.Fallback );
            var result = cached.Result;
            if( result == null ) continue;
            if( result.Skipped != null ) skipped.Add( (set.AppPath, result.Skipped) );
            // A real object is analyzed for each App that has it: one report, the one of the first App.
            var own = new List<SectionReport>();
            foreach( var r in result.Reports )
            {
                if( r.Path.StartsWith( set.AppPath + ":", _comparison ) ) own.Add( r );
                else if( realObjectApps.TryGetValue( r.Path, out var apps ) ) ((List<string>)apps).Add( set.AppPath );
                else
                {
                    realObjectApps.Add( r.Path, new List<string> { set.AppPath } );
                    own.Add( r );
                }
            }
            if( local != null && cached.Fallback == null )
            {
                reports.AddRange( own );
                continue;
            }
            var localEntries = new List<string>();
            reports.AddRange( own.Select( r => WithoutLocalEntries( r, byPath, set.LocalProjects, localEntries ) ) );
            // The information of a fallback already says that the local types are unknown.
            if( localEntries.Count > 0 && cached.Fallback == null ) notChecked.Add( (set.AppPath, localEntries) );
        }
        _cache = cache;
        _reports = reports;
        _realObjectApps = realObjectApps;
        _skipped = skipped;
        _fallbacks = fallbacks.Select( kv => (kv.Key, kv.Value) ).ToList();
        _unchecked = notChecked;
    }

    // Removes what the worker of the catalog says of the entries of the local assemblies ("Type, Assembly" or
    // "*, Assembly"): it doesn't have them, "is not a Poco type" would be a false error (and its fix would remove a valid
    // entry).
    static SectionReport WithoutLocalEntries( SectionReport report,
                                              Dictionary<string, EditorNodeData> byPath,
                                              IReadOnlyList<string> localAssemblies,
                                              List<string> localEntries )
    {
        bool IsLocal( string path )
        {
            if( EntryOf( byPath, OriginOf( byPath, path ) ) is not { } e || !IsOfAssembly( e.Entry, localAssemblies ) ) return false;
            if( !localEntries.Contains( e.Entry ) ) localEntries.Add( e.Entry );
            return true;
        }
        return new SectionReport
        {
            Path = report.Path,
            Entries = report.Entries.Where( e => !IsLocal( e.Path ) ).ToList(),
            Problems = report.Problems.Where( p => !IsLocal( p.Path ) ).ToList(),
            Previews = report.Previews,
            Drawing = report.Drawing
        };
    }

    // The assembly name follows the first comma after the type arguments; a version may follow it.
    static bool IsOfAssembly( string entry, IReadOnlyList<string> assemblies )
    {
        var parts = entry[(entry.LastIndexOf( ']' ) + 1)..].Split( ',' );
        return parts.Length > 1 && assemblies.Contains( parts[1].Trim(), StringComparer.OrdinalIgnoreCase );
    }

    static Dictionary<string, EditorNodeData> ByPath( IReadOnlyList<EditorNodeData> nodes )
    {
        var byPath = new Dictionary<string, EditorNodeData>( StringComparer.OrdinalIgnoreCase );
        foreach( var n in nodes ) byPath.TryAdd( n.Path, n );
        return byPath;
    }

    /// <summary>
    /// Gets the packages of the CKonf plugins of the profile of an opened catalog ("PackageId/Version", see
    /// <see cref="PluginsResult.Packages"/>): the worker of the local code of an AppContext references them.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="opened">The opened catalog.</param>
    /// <returns>The packages (empty when the profile has no plugins).</returns>
    public async Task<IReadOnlyList<string>> GetPluginPackagesAsync( IActivityMonitor monitor, ConfiguratorCatalogService.OpenedCatalog opened )
    {
        return (await GetPluginsAsync( monitor, opened ).ConfigureAwait( false )).Packages;
    }

    // The plugins of an opened catalog: asked once to the worker of the catalog (by the update of the reports or by the
    // check of the builders, concurrently: the last answer is kept).
    async Task<Plugins> GetPluginsAsync( IActivityMonitor monitor, ConfiguratorCatalogService.OpenedCatalog opened )
    {
        if( _plugins is { } p && p.Catalog == opened ) return p;
        IReadOnlyList<string> names = [];
        IReadOnlyList<string> packages = [];
        if( opened.PluginModels != null )
        {
            names = opened.PluginModels;
        }
        else if( opened.HasWorker && await opened.GetServerAsync( monitor ).ConfigureAwait( false ) is { } server )
        {
            var r = await server.GetPluginsAsync( monitor ).ConfigureAwait( false );
            if( r?.Unavailable != null ) monitor.Warn( r.Unavailable );
            names = r?.Models ?? [];
            packages = r?.Packages ?? [];
        }
        var plugins = new Plugins( opened, names.ToHashSet( StringComparer.Ordinal ), packages );
        _plugins = plugins;
        return plugins;
    }

    static async Task<(AnalyzeResult?, string?)> AnalyzeAsync( IActivityMonitor monitor,
                                                               ConfiguratorCatalogService.OpenedCatalog opened,
                                                               LocalWorkerServer? local,
                                                               string? pluginsFailure,
                                                               AnalyzeRequest request )
    {
        if( opened.Analyze != null ) return (opened.Analyze( request ), null);
        return await RouteAsync( request,
                                 local == null ? null : () => local.GetPluginsAsync( monitor ),
                                 pluginsFailure,
                                 r => local!.Server.AnalyzeAsync( monitor, r ),
                                 async r => await opened.GetServerAsync( monitor ).ConfigureAwait( false ) is { } server
                                                ? await server.AnalyzeAsync( monitor, r ).ConfigureAwait( false )
                                                : null ).ConfigureAwait( false );
    }

    /// <summary>
    /// Routes the analysis of an App (LW5, LW8): to the worker of the local code of its AppContext when there is one and
    /// it has the plugins (a load error falls back), to the worker of the catalog otherwise, without the local assemblies.
    /// </summary>
    /// <param name="request">The request (with the local assemblies when there is a worker of the local code).</param>
    /// <param name="localPlugins">The plugins of the worker of the local code, null when there is none.</param>
    /// <param name="pluginsFailure">Why the worker of the local code doesn't have the plugins, or null.</param>
    /// <param name="local">Asks the worker of the local code.</param>
    /// <param name="catalog">Asks the worker of the catalog.</param>
    /// <returns>The result and, when the worker of the local code didn't analyze the App, why.</returns>
    internal static async Task<(AnalyzeResult? Result, string? Fallback)> RouteAsync( AnalyzeRequest request,
                                                                                    Func<Task<PluginsResult?>>? localPlugins,
                                                                                    string? pluginsFailure,
                                                                                    Func<AnalyzeRequest, Task<AnalyzeResult?>> local,
                                                                                    Func<AnalyzeRequest, Task<AnalyzeResult?>> catalog )
    {
        if( localPlugins == null ) return (await catalog( request ).ConfigureAwait( false ), null);
        string fallback;
        var plugins = await localPlugins().ConfigureAwait( false );
        if( plugins != null && plugins.Models.Count > 0 )
        {
            var r = await local( request ).ConfigureAwait( false );
            // A configuration that doesn't project skips the App in any worker: only a load error falls back.
            if( r != null && !r.IsLoadError ) return (r, null);
            fallback = r?.Skipped ?? "the worker of its local code failed (see the logs)";
        }
        else
        {
            fallback = pluginsFailure
                       ?? plugins?.Unavailable
                       ?? (plugins == null ? "the worker of its local code failed (see the logs)" : "the worker of its local code has no CKonf plugins");
        }
        var withoutLocal = new AnalyzeRequest
        {
            AppSet = request.AppSet,
            Types = request.Types,
            CentralFile = request.CentralFile,
            Configuration = request.Configuration,
            App = request.App,
            AppPath = request.AppPath,
            Sections = request.Sections
        };
        return (await catalog( withoutLocal ).ConfigureAwait( false ), fallback);
    }

    // The sections of an App whose models have analyzers, with their owner: the nearest section of the App above them
    // that has a model (the client feature of a frontier). And the configurable real objects of its AppContext (its root
    // keys): the worker skips the ones that the App doesn't have.
    static List<AnalyzedSection> GetSections( string appPath,
                                              IReadOnlyDictionary<string, string> sectionModels,
                                              IReadOnlyDictionary<string, string> written,
                                              IReadOnlySet<string> models )
    {
        var prefix = appPath + ":";
        var appContextPrefix = appPath[..(appPath.IndexOf( ':', "AppContexts:".Length ) + 1)];
        var sections = new List<AnalyzedSection>();
        foreach( var (path, model) in sectionModels )
        {
            if( !models.Contains( model ) ) continue;
            if( path.StartsWith( appContextPrefix, _comparison ) && path.IndexOf( ':', appContextPrefix.Length ) < 0 )
            {
                sections.Add( new AnalyzedSection { Path = path, Model = model } );
                continue;
            }
            if( !path.StartsWith( prefix, _comparison ) ) continue;
            string? ownerPath = null;
            string? ownerModel = null;
            for( int i = path.LastIndexOf( ':' ); i > appPath.Length; i = path.LastIndexOf( ':', i - 1 ) )
            {
                if( sectionModels.TryGetValue( path[..i], out var m ) )
                {
                    ownerPath = path[..i];
                    ownerModel = m;
                    break;
                }
            }
            sections.Add( new AnalyzedSection
            {
                Path = path,
                Model = model,
                OwnerPath = ownerPath,
                OwnerModel = ownerModel,
                Levels = LevelsAbove( path ),
                OwnerLevels = ownerPath != null ? LevelsAbove( ownerPath ) : [],
                IsInherited = !written.ContainsKey( path )
            } );
        }
        return sections.OrderBy( s => s.Path, StringComparer.OrdinalIgnoreCase ).ToList();

        // The central "Defaults:App" is already in the App (the projection merges it).
        static IReadOnlyList<string> LevelsAbove( string path )
            => EditorLevels.Of( path ).Skip( 1 ).Where( l => !l.StartsWith( "Defaults:", _comparison ) ).ToList();
    }

    // Adds to the written sections the ones that the parties inherit: the sections of their active features that a "Defaults"
    // above them writes (a feature, or a section of a feature that the party writes), and the features that are active by
    // default.
    static IReadOnlyDictionary<string, string> WithInherited( IReadOnlyDictionary<string, string> written,
                                                              IReadOnlyDictionary<string, IReadOnlyList<string>> implicitFeatures,
                                                              Dictionary<string, EditorNodeData> byPath,
                                                              CatalogModel catalog )
    {
        var result = new Dictionary<string, string>( written, StringComparer.OrdinalIgnoreCase );
        // The models of the party features, by their key in a party.
        var featureModels = catalog.Packages.SelectMany( p => p.Assembly?.Types ?? [] )
                                            .Where( t => t.Configurable?.Kind == "PartyFeature" && t.ConfigurationModel != null )
                                            .ToLookup( t => t.Configurable!.SectionKey ?? t.Configurable.Name, t => t.ConfigurationModel!, StringComparer.OrdinalIgnoreCase );
        foreach( var (party, features) in implicitFeatures )
        {
            foreach( var key in features )
            {
                if( featureModels[key].FirstOrDefault() is { } model ) result.TryAdd( $"{party}:{key}", model );
            }
            foreach( var level in EditorLevels.Of( party ).Skip( 1 ) )
            {
                foreach( var (path, model) in written )
                {
                    if( path.Length <= level.Length || path[level.Length] != ':' || !path.StartsWith( level, _comparison ) ) continue;
                    var suffix = path[(level.Length + 1)..];
                    int i = suffix.IndexOf( ':' );
                    var feature = i < 0 ? suffix : suffix[..i];
                    // A feature that is neither written nor active here is turned off, or is not one of this side.
                    if( !features.Contains( feature, StringComparer.OrdinalIgnoreCase ) && !byPath.ContainsKey( $"{party}:{feature}" ) ) continue;
                    if( IsOn( party, suffix ) ) result.TryAdd( $"{party}:{suffix}", model );
                }
            }
        }
        return result;

        // Whether no section on the path is turned off by its nearest level.
        bool IsOn( string party, string suffix )
        {
            for( int i = suffix.IndexOf( ':' ); ; i = suffix.IndexOf( ':', i + 1 ) )
            {
                var path = $"{party}:{(i < 0 ? suffix : suffix[..i])}";
                if( byPath.TryGetValue( OriginOf( byPath, path ), out var n ) && (n.Kind == "Null" || (n.Kind == "Boolean" && n.Value == "false")) ) return false;
                if( i < 0 ) return true;
            }
        }
    }

    /// <summary>
    /// Gets where the value at a path of the view is written: the nearest of its levels that has it (an item of a list: in the
    /// nearest list, a list is taken whole). The path itself when no level has it (a missing key).
    /// </summary>
    static string OriginOf( Dictionary<string, EditorNodeData> byPath, string path )
    {
        int i = path.LastIndexOf( ':' );
        var suffix = "";
        var p = path;
        if( i > 0 && int.TryParse( path.AsSpan( i + 1 ), out _ ) )
        {
            suffix = path[i..];
            p = path[..i];
        }
        foreach( var level in EditorLevels.Of( p ) )
        {
            if( byPath.TryGetValue( level, out var n ) && n.Kind != EditorAppSets.ImplicitKind ) return n.Path + suffix;
        }
        return path;
    }

    /// <summary>
    /// Adds the problems of the plugins to the ones of the central view: on the deepest property of the view, the fixes
    /// as the editor applies them (an entry of a list: "RemoveEntry" on the list, with the entry).
    /// </summary>
    /// <param name="nodes">The properties of the view.</param>
    /// <param name="problems">The problems of the view.</param>
    public void AddProblems( IReadOnlyList<EditorNodeData> nodes, List<EditorProblemData> problems )
    {
        // The unchecked entries come from a report.
        if( _reports.Count == 0 && _skipped.Count == 0 && _fallbacks.Count == 0 ) return;
        var byPath = ByPath( nodes );
        foreach( var (appContextPath, reason) in _fallbacks )
        {
            problems.Add( new EditorProblemData( appContextPath,
                                                 "Info",
                                                 $"The CKonf plugins of the profile analyze the Apps of this AppContext without their local code: {reason}. Its local types are unknown to them. The versions of the solution that are not the ones of the profile may be the cause: see the fixes \"SyncEngines\" and \"AlignVersions\".",
                                                 Layer ) );
        }
        foreach( var (appPath, reason) in _skipped )
        {
            problems.Add( new EditorProblemData( Deepest( byPath, appPath ), "Info", $"The plugins of the profile don't analyze this App: {reason}", Layer ) );
        }
        foreach( var (appPath, entries) in _unchecked )
        {
            problems.Add( new EditorProblemData( Deepest( byPath, appPath ),
                                                 "Info",
                                                 $"The entries of the local code of this App ('{string.Join( "', '", entries )}') are not checked yet, and the previews don't have its types: the check by the builders loads it.",
                                                 Layer ) );
        }
        // The parties that inherit the same value have the same problem: it is there once.
        var done = new HashSet<EditorProblemData>();
        foreach( var r in _reports )
        {
            foreach( var p in r.Problems )
            {
                var problem = ToProblem( byPath, AtOrigin( byPath, r.Path, p ) );
                if( done.Add( problem ) ) problems.Add( problem );
            }
        }
    }

    // The problem of an inherited value is where the value is written: its message names this section.
    static ReportProblem AtOrigin( Dictionary<string, EditorNodeData> byPath, string sectionPath, ReportProblem p )
    {
        var origin = OriginOf( byPath, p.Path );
        if( origin.Equals( p.Path, _comparison ) || !p.Path.StartsWith( sectionPath, _comparison ) ) return p;
        var originSection = origin[..^(p.Path.Length - sectionPath.Length)];
        return p with { Path = origin, Message = p.Message.Replace( sectionPath, originSection, _comparison ) };
    }

    static EditorProblemData ToProblem( Dictionary<string, EditorNodeData> byPath, ReportProblem p )
    {
        if( p.Fix == "RemoveEntry" && EntryOf( byPath, p.Path ) is { } e )
        {
            return new EditorProblemData( e.List, p.Severity, p.Message, Layer, EditorProblemData.RemoveEntryFix, e.Entry );
        }
        if( p.Fix == "AddEntry" && p.FixArgument != null )
        {
            return new EditorProblemData( p.Path, p.Severity, p.Message, Layer, AddEntryFix, p.FixArgument );
        }
        if( p.Fix == "SetValue" && p.FixArgument != null )
        {
            return new EditorProblemData( p.Path, p.Severity, p.Message, Layer, SetValueFix, p.FixArgument );
        }
        return new EditorProblemData( Deepest( byPath, p.Path ), p.Severity, p.Message, Layer );
    }

    // The list and the text of an entry ("...:Types:2"): the list is a property of the view, its value an array.
    static (string List, string Entry)? EntryOf( Dictionary<string, EditorNodeData> byPath, string path )
    {
        int i = path.LastIndexOf( ':' );
        if( i < 0 || !int.TryParse( path.AsSpan( i + 1 ), out var index ) ) return null;
        var list = path[..i];
        if( !byPath.TryGetValue( list, out var n ) || n.Value == null ) return null;
        try
        {
            using var d = System.Text.Json.JsonDocument.Parse( n.Value, new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true } );
            if( d.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array || index >= d.RootElement.GetArrayLength() ) return null;
            var e = d.RootElement[index];
            return e.ValueKind == System.Text.Json.JsonValueKind.String ? (n.Path, e.GetString()!) : null;
        }
        catch( System.Text.Json.JsonException )
        {
            return null;
        }
    }

    // The deepest property of the view on a path (an entry of a list is not a property: its list is).
    static string Deepest( Dictionary<string, EditorNodeData> byPath, string path )
    {
        var p = path;
        while( p.Length > 0 && !byPath.ContainsKey( p ) )
        {
            int i = p.LastIndexOf( ':' );
            p = i < 0 ? "" : p[..i];
        }
        return byPath.TryGetValue( p, out var n ) ? n.Path : p;
    }
}
