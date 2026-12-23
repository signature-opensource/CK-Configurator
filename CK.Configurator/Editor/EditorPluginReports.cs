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
/// The central view only: the sections of an App are the ones of the central configuration (a deployment changes no
/// compile time choice).
/// </para>
/// </summary>
sealed class EditorPluginReports
{
    const StringComparison _comparison = StringComparison.OrdinalIgnoreCase;

    // The results of the last update, by request: an update with the same requests asks nothing.
    Dictionary<string, AnalyzeResult?> _cache = new( StringComparer.Ordinal );
    // The models that have analyzers, for an opened catalog (asked once).
    (ConfiguratorCatalogService.OpenedCatalog Catalog, IReadOnlySet<string> Models)? _models;
    IReadOnlyList<SectionReport> _reports = [];
    IReadOnlyList<(string AppPath, string Reason)> _skipped = [];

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
    /// The fix of a plugin that sets the JSON value (the <see cref="EditorProblemData.FixArgument"/>) at the path of the
    /// problem.
    /// </summary>
    public const string SetValueFix = "SetValue";

    /// <summary>
    /// Gets the reports of the sections of the last update.
    /// </summary>
    public IReadOnlyList<SectionReport> Reports => _reports;

    /// <summary>
    /// Clears the reports (the solution is closed).
    /// </summary>
    public void Clear()
    {
        _cache.Clear();
        _models = null;
        _reports = [];
        _skipped = [];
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
    /// <returns>The awaitable.</returns>
    public async Task UpdateAsync( IActivityMonitor monitor,
                                   ConfiguratorCatalogService.OpenedCatalog? opened,
                                   CatalogModel? catalog,
                                   string centralFile,
                                   string centralText,
                                   IReadOnlyList<EditorAppSet> sets )
    {
        _reports = [];
        _skipped = [];
        if( opened == null || catalog == null || sets.Count == 0 ) return;
        var models = await GetModelsAsync( monitor, opened ).ConfigureAwait( false );
        if( models.Count == 0 ) return;
        IReadOnlyList<EditorNodeData> nodes = EditorTree.Parse( centralText ).Flatten( withOrigin: false );
        nodes = EditorAppSets.AddImplicit( nodes, sets, catalog );
        var sectionModels = ConfigurationChecker.SectionModels( nodes, catalog, EditorAppSets.ImplicitFeatures( nodes, sets, catalog ) );
        var cache = new Dictionary<string, AnalyzeResult?>( StringComparer.Ordinal );
        var reports = new List<SectionReport>();
        var skipped = new List<(string, string)>();
        foreach( var set in sets )
        {
            var sections = GetSections( set.AppPath, sectionModels, models );
            if( sections.Count == 0 ) continue;
            var request = new AnalyzeRequest
            {
                AppSet = new AppSetRequest { References = set.References, ExcludedPackages = set.ExcludedPackages, ExcludedTypes = set.ExcludedTypes },
                Types = set.WrittenTypes,
                CentralFile = centralFile,
                Configuration = centralText,
                App = set.AppName,
                AppPath = set.AppPath,
                Sections = sections
            };
            var key = WorkerProtocol.Write( new WorkerRequest { Analyze = request } );
            if( !_cache.TryGetValue( key, out var result ) )
            {
                using( monitor.OpenInfo( $"Analyzing {sections.Count} section(s) of the App '{set.AppName}' with the CKonf plugins." ) )
                {
                    result = await AnalyzeAsync( monitor, opened, request ).ConfigureAwait( false );
                }
            }
            cache[key] = result;
            if( result == null ) continue;
            if( result.Skipped != null ) skipped.Add( (set.AppPath, result.Skipped) );
            reports.AddRange( result.Reports );
        }
        _cache = cache;
        _reports = reports;
        _skipped = skipped;
    }

    async Task<IReadOnlySet<string>> GetModelsAsync( IActivityMonitor monitor, ConfiguratorCatalogService.OpenedCatalog opened )
    {
        if( _models is { } m && m.Catalog == opened ) return m.Models;
        IReadOnlyList<string> names = [];
        if( opened.PluginModels != null )
        {
            names = opened.PluginModels;
        }
        else if( opened.HasWorker && await opened.GetServerAsync( monitor ).ConfigureAwait( false ) is { } server )
        {
            var r = await server.GetPluginsAsync( monitor ).ConfigureAwait( false );
            if( r?.Unavailable != null ) monitor.Warn( r.Unavailable );
            names = r?.Models ?? [];
        }
        var models = names.ToHashSet( StringComparer.Ordinal );
        _models = (opened, models);
        return models;
    }

    static async Task<AnalyzeResult?> AnalyzeAsync( IActivityMonitor monitor, ConfiguratorCatalogService.OpenedCatalog opened, AnalyzeRequest request )
    {
        if( opened.Analyze != null ) return opened.Analyze( request );
        var server = await opened.GetServerAsync( monitor ).ConfigureAwait( false );
        return server == null ? null : await server.AnalyzeAsync( monitor, request ).ConfigureAwait( false );
    }

    // The sections of an App whose models have analyzers, with their owner: the nearest section of the App above them
    // that has a model (the client feature of a frontier).
    static List<AnalyzedSection> GetSections( string appPath, IReadOnlyDictionary<string, string> sectionModels, IReadOnlySet<string> models )
    {
        var prefix = appPath + ":";
        var sections = new List<AnalyzedSection>();
        foreach( var (path, model) in sectionModels )
        {
            if( !path.StartsWith( prefix, _comparison ) || !models.Contains( model ) ) continue;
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
            sections.Add( new AnalyzedSection { Path = path, Model = model, OwnerPath = ownerPath, OwnerModel = ownerModel } );
        }
        return sections.OrderBy( s => s.Path, StringComparer.OrdinalIgnoreCase ).ToList();
    }

    /// <summary>
    /// Adds the problems of the plugins to the ones of the central view: on the deepest property of the view, the fixes
    /// as the editor applies them (an entry of a list: "RemoveEntry" on the list, with the entry).
    /// </summary>
    /// <param name="nodes">The properties of the view.</param>
    /// <param name="problems">The problems of the view.</param>
    public void AddProblems( IReadOnlyList<EditorNodeData> nodes, List<EditorProblemData> problems )
    {
        if( _reports.Count == 0 && _skipped.Count == 0 ) return;
        var byPath = new Dictionary<string, EditorNodeData>( StringComparer.OrdinalIgnoreCase );
        foreach( var n in nodes ) byPath.TryAdd( n.Path, n );
        foreach( var (appPath, reason) in _skipped )
        {
            problems.Add( new EditorProblemData( Deepest( byPath, appPath ), "Info", $"The plugins of the profile don't analyze this App: {reason}", Layer ) );
        }
        foreach( var r in _reports )
        {
            foreach( var p in r.Problems ) problems.Add( ToProblem( byPath, p ) );
        }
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
