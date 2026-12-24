using CK.Core;
using CK.Setup;
using CK.TypeCache;
using CK.TypeSet;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace CK.Configurator.Catalog.Worker;

/// <summary>
/// The CKonf plugins of the profile (the <c>XXX.CKonf</c> assemblies of its packages, see <see cref="CKonfHost"/>) and
/// what an analysis needs to configure an App as its build does: the App builder contributors of the profile. Created
/// once, by <see cref="TryCreate"/>: the types that it uses are the profile's ones, a profile that predates them fails
/// to load them there.
/// </summary>
sealed class WorkerPlugins
{
    const int _cacheSize = 8;
    readonly CKonfHost _host;
    readonly AssemblyCache.Result _assemblies;
    readonly IReadOnlyList<Type> _contributors;
    readonly Dictionary<string, Type> _models;
    // The configurable types of a BinPath (before the contributors add its type sets), by its engine configuration.
    readonly Dictionary<string, Type[]> _configurableTypes = new( StringComparer.Ordinal );
    readonly Queue<string> _configurableTypesOrder = new();

    WorkerPlugins( CKonfHost host, AssemblyCache.Result assemblies, IReadOnlyList<Type> contributors )
    {
        _host = host;
        _assemblies = assemblies;
        _contributors = contributors;
        _models = host.Models.ToDictionary( m => m.FullName!, StringComparer.Ordinal );
    }

    /// <summary>
    /// Gets the full names of the models that have analyzers.
    /// </summary>
    public IReadOnlyList<string> Models => _models.Keys.Order( StringComparer.Ordinal ).ToList();

    /// <summary>
    /// Gets the names of the CKonf assemblies of the worker (the assemblies of the plugin packages).
    /// </summary>
    public IReadOnlyList<string> PluginAssemblies => _assemblies.AssemblyCache.Assemblies.Values
                                                    .Where( a => a.Kind.IsCKonf() )
                                                    .Select( a => a.Name )
                                                    .Distinct( StringComparer.OrdinalIgnoreCase )
                                                    .Order( StringComparer.Ordinal )
                                                    .ToList();

    /// <summary>
    /// Creates the plugins of the worker's folder.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="assemblies">The assemblies of the worker's folder.</param>
    /// <param name="unavailable">Why there is no plugins (a profile that predates them), null otherwise.</param>
    /// <returns>The plugins, null when <paramref name="unavailable"/> is set or on error (errors are logged).</returns>
    public static WorkerPlugins? TryCreate( IActivityMonitor monitor, AssemblyCache.Result assemblies, out string? unavailable )
    {
        unavailable = null;
        try
        {
            return DoCreate( monitor, assemblies );
        }
        catch( Exception ex ) when( IsPredating( ex ) )
        {
            // The worker runs the packages of the profile: the CKonf contract and the public App builder contributors
            // appeared on 2026-12-23.
            unavailable = $"The packages of this profile predate the CKonf plugins: {ex.Message}";
            monitor.Warn( unavailable );
            return null;
        }
    }

    /// <summary>
    /// Whether an exception says that the packages of the profile predate what the worker uses.
    /// </summary>
    internal static bool IsPredating( Exception ex ) => ex is TypeLoadException
                                                            or MissingMethodException
                                                            or MissingFieldException
                                                            or System.IO.FileNotFoundException
                                                            or System.IO.FileLoadException;

    [MethodImpl( MethodImplOptions.NoInlining )]
    static WorkerPlugins? DoCreate( IActivityMonitor monitor, AssemblyCache.Result assemblies )
    {
        var host = CKonfHost.Create( monitor, assemblies );
        var contributors = AppBuilderContributors.FindTypes( monitor, AppContext.BaseDirectory );
        return contributors == null ? null : new WorkerPlugins( host, assemblies, contributors );
    }

    /// <summary>
    /// Analyzes the sections of an App. The configuration of the App is the one of its build: the projection of its
    /// AppContext (<see cref="CentralConfiguration.Project"/>), its BinPath of the packages of the App, completed by the
    /// App builder contributors (the type sets of its clients). Its local code is in its BinPath when the worker has it (the
    /// worker of the local code of its AppContext, LW6): in the worker of the catalog, its types are unknown.
    /// <para>
    /// What prevents the configuration of the App (an invalid configuration while it is edited, a failing contributor)
    /// is the reason why it is skipped, not an error of the request: the checker and the Builders report it.
    /// </para>
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="assemblyNames">The assembly names of the references of the App.</param>
    /// <returns>The reports.</returns>
    public AnalyzeResult Analyze( AnalyzeRequest request, IEnumerable<string> assemblyNames )
    {
        // The monitor of the analysis: its errors are the reason why the App is skipped.
        var monitor = new ActivityMonitor( ActivityMonitorOptions.SkipAutoConfiguration );
        monitor.Output.RegisterClient( new ActivityMonitorTextWriterClient( Console.Error.Write ) );
        try
        {
            using( monitor.OpenInfo( $"Analyzing {request.Sections.Count} section(s) of the App '{request.App}'." ) )
            using( monitor.CollectEntries( out var errors, LogLevelFilter.Error ) )
            {
                var app = Configure( monitor, request, assemblyNames, out var appSection, out var appContextSection );
                if( app == null || appSection == null || appContextSection == null )
                {
                    return new AnalyzeResult { Skipped = errors.Count > 0 ? errors[0].Text : "The App can't be configured." };
                }
                var reports = new List<SectionReport>();
                foreach( var s in request.Sections )
                {
                    var section = CreateSection( app, appSection, request.AppPath, s ) ?? CreateRealObjectSection( app, appContextSection, s );
                    if( section != null ) reports.Add( ToReport( s.Path, _host.Analyze( monitor, section ) ) );
                }
                return new AnalyzeResult { Reports = reports };
            }
        }
        finally
        {
            monitor.MonitorEnd();
        }
    }

    // The App as its build configures it, null when it can't be.
    ICKonfApp? Configure( IActivityMonitor monitor,
                          AnalyzeRequest request,
                          IEnumerable<string> assemblyNames,
                          out ImmutableConfigurationSection? appSection,
                          out ImmutableConfigurationSection? appContextSection )
    {
        appSection = null;
        appContextSection = null;
        var central = CentralConfiguration.Parse( monitor, request.CentralFile, request.Configuration );
        if( central == null ) return null;
        var app = central.AllApps.FirstOrDefault( a => a.Name.Equals( request.App, StringComparison.OrdinalIgnoreCase ) );
        if( app == null )
        {
            monitor.Error( $"The App '{request.App}' is not in the configuration." );
            return null;
        }
        // A contributor holds what it computes: new ones for each App. They project the AppContext and complete the App,
        // as the build does.
        var contributors = AppBuilderContributors.Create( monitor, _contributors );
        if( contributors == null ) return null;
        var projected = central.Project( monitor, app.AppContext, contributors );
        if( projected == null ) return null;
        var appNode = projected["App"] as JsonObject
                      ?? (projected["Apps"] as JsonObject)?.FirstOrDefault( kv => kv.Key.Equals( app.Name, StringComparison.OrdinalIgnoreCase ) ).Value as JsonObject;
        if( appNode == null )
        {
            monitor.Error( $"The App '{request.App}' is not in the projection of its AppContext." );
            return null;
        }
        // The App is at its path in the document: the paths of the reports are the ones of the document.
        int split = request.AppPath.LastIndexOf( ':' );
        appSection = split < 0
                        ? ImmutableConfigurationSection.CreateFromJson( null, request.AppPath, appNode.ToJsonString() )
                        : ImmutableConfigurationSection.CreateFromJson( request.AppPath[..split], request.AppPath[(split + 1)..], appNode.ToJsonString() );

        appContextSection = ImmutableConfigurationSection.CreateFromJson( CentralConfiguration.AppContextsKey, app.AppContext.Name, projected.ToJsonString() );

        var engine = CreateEngineConfiguration( request, app, assemblyNames );
        var configurableTypes = GetConfigurableTypes( monitor, request, app, assemblyNames );
        if( configurableTypes == null ) return null;
        var a = new AppConfiguration( app.Name, app.AppProjectFolder, app.HostProjectFolder, appSection, engine.FirstBinPath )
        {
            ConfigurableTypes = configurableTypes
        };
        if( !AppBuilderContributors.Run( monitor, new AppBuilderContext( engine, [a] ), contributors ) ) return null;
        return _host.CreateApp( monitor, app.Name, appSection, engine );
    }

    // The configurable types of the App: the contributors find the type of a section by its name (the builder computes
    // them before it runs them).
    Type[]? GetConfigurableTypes( IActivityMonitor monitor, AnalyzeRequest request, CentralApp app, IEnumerable<string> assemblyNames )
    {
        var engine = CreateEngineConfiguration( request, app, assemblyNames );
        var key = engine.ToXml().ToString( SaveOptions.DisableFormatting );
        if( _configurableTypes.TryGetValue( key, out var cached ) ) return cached;
        var groups = BinPathTypeGroup.Run( monitor, engine );
        if( groups == null || !groups.Success ) return null;
        var types = groups.Groups.Where( g => !g.IsUnifiedPure ).SelectMany( g => g.ConfigurableTypes ).Select( t => t.Type ).ToArray();
        _configurableTypes.Add( key, types );
        _configurableTypesOrder.Enqueue( key );
        if( _configurableTypesOrder.Count > _cacheSize ) _configurableTypes.Remove( _configurableTypesOrder.Dequeue() );
        return types;
    }

    // The BinPath of the App, as the build creates it (AppContextConfiguration): the folder of its packages (here the
    // assemblies of its references in the worker's folder, without the engines and the CKonf assemblies, as the discovery
    // of a folder does), its "ExcludedTypes" and its single "Types".
    EngineConfiguration CreateEngineConfiguration( AnalyzeRequest request, CentralApp app, IEnumerable<string> assemblyNames )
    {
        var engine = new EngineConfiguration();
        var b = engine.FirstBinPath;
        b.Name = AppContextConfiguration.GetBinPathName( app.Name, null );
        b.Path = AppContext.BaseDirectory;
        b.ProjectPath = app.HostProjectFolder;
        b.Assemblies.UnionWith( assemblyNames.Where( n => _assemblies.AssemblyCache.Assemblies.TryGetValue( n, out var a )
                                                          && !a.Kind.IsEngine()
                                                          && !a.Kind.IsCKonf() ) );
        b.ExcludedPackages.UnionWith( request.AppSet.ExcludedPackages );
        foreach( var n in request.AppSet.ExcludedTypes )
        {
            if( Type.GetType( n, throwOnError: false ) is Type t ) b.ExcludedTypes.Add( t );
        }
        foreach( var n in request.Types )
        {
            if( Type.GetType( n, throwOnError: false ) is Type t ) b.Types.Add( t );
        }
        return engine;
    }

    // The section to analyze, with its effective value (the one that the application reads: its levels combined). Null when
    // it is not in the App (the projection doesn't have it), when it is turned off or when its model is unknown.
    CKonfSection? CreateSection( ICKonfApp app, ImmutableConfigurationSection appSection, string appPath, AnalyzedSection s )
    {
        if( !_models.TryGetValue( s.Model, out var model ) ) return null;
        var value = GetEffective( model, s.Path, s.Levels );
        if( value == null && s.IsInherited ) value = new ImmutableConfigurationSection( new MutableConfigurationSection( s.Path ) );
        if( value == null || "false".Equals( value.Value, StringComparison.OrdinalIgnoreCase ) ) return null;
        CKonfSection? owner = null;
        if( s.OwnerPath != null
            && s.OwnerModel != null
            && FindType( app, s.OwnerModel ) is { } ownerModel
            && GetEffective( ownerModel, s.OwnerPath, s.OwnerLevels ) is { } ownerValue )
        {
            owner = new CKonfSection( ownerValue, ownerModel, null, app );
        }
        return new CKonfSection( value, model, owner, app );

        ImmutableConfigurationSection? GetEffective( Type type, string path, IReadOnlyList<string> levels )
        {
            var layers = levels.Prepend( path ).Select( p => Find( appSection, appPath, p ) ).ToList();
            // What is not a model (it can't be: the analyzers are the ones of models) has only its own section.
            return ConfigurationModelDescription.TryGet( type, out var description, out _ )
                    ? ConfigurationEffectiveSection.Get( description, layers, path )
                    : layers[0];
        }

        static ImmutableConfigurationSection? Find( ImmutableConfigurationSection appSection, string appPath, string path )
        {
            if( path.Length <= appPath.Length + 1
                || !path.StartsWith( appPath, StringComparison.OrdinalIgnoreCase )
                || path[appPath.Length] != ':' )
            {
                return null;
            }
            return appSection.TryGetSection( path[(appPath.Length + 1)..] );
        }

        static Type? FindType( ICKonfApp app, string fullName )
        {
            return app.Types.FirstOrDefault( t => t.Type.FullName == fullName )?.Type
                   ?? AppDomain.CurrentDomain.GetAssemblies().Select( a => a.GetType( fullName, throwOnError: false ) ).FirstOrDefault( t => t != null );
        }
    }

    // The section of a configurable real object (a root key of the AppContext), null when the App doesn't have it: the
    // build gives it only to the Apps whose types have it.
    CKonfSection? CreateRealObjectSection( ICKonfApp app, ImmutableConfigurationSection appContextSection, AnalyzedSection s )
    {
        var prefix = appContextSection.Path + ":";
        if( !_models.TryGetValue( s.Model, out var model )
            || !s.Path.StartsWith( prefix, StringComparison.OrdinalIgnoreCase )
            || s.Path.IndexOf( ':', prefix.Length ) >= 0
            || !app.Types.Any( t => model.IsAssignableFrom( t.Type ) ) )
        {
            return null;
        }
        var value = appContextSection.TryGetSection( s.Path[prefix.Length..] );
        return value == null ? null : new CKonfSection( value, model, null, app );
    }

    // The drawing of a report, null for a profile whose contract predates it: its analyzers draw nothing.
    static ReportDrawing? TryGetDrawing( CKonfReport r )
    {
        try
        {
            return GetDrawing( r );
        }
        catch( Exception ex ) when( IsPredating( ex ) )
        {
            return null;
        }
    }

    // Not inlined: the missing member of an older contract is found when this method is compiled.
    [MethodImpl( MethodImplOptions.NoInlining )]
    static ReportDrawing? GetDrawing( CKonfReport r )
    {
        return r.Drawing is { } d
                ? new ReportDrawing( d.Shape.ToString(),
                                     d.Text,
                                     d.Size.ToString(),
                                     d.Items.Select( i => new ReportDrawingItem( i.Shape.ToString(), i.Text, i.Detail, i.Path ) ).ToList() )
                : null;
    }

    static SectionReport ToReport( string path, CKonfReport r ) => new SectionReport
    {
        Drawing = TryGetDrawing( r ),
        Path = path,
        Entries = r.Entries.Select( e => new ReportEntry( e.Path, e.Kind, e.Detail, e.State.ToString() ) ).ToList(),
        Problems = r.Problems.Select( p => new ReportProblem( p.Path, Severity( p.Level ), p.Message, p.Fix, p.FixArgument ) ).ToList(),
        Previews = r.Previews.Select( p => new ReportPreview( p.Group, p.Text, p.Detail, p.Path, p.Fix, p.FixArgument ) ).ToList()
    };

    static string Severity( LogLevel level ) => (level & LogLevel.Mask) switch
    {
        LogLevel.Fatal or LogLevel.Error => "Error",
        LogLevel.Warn => "Warning",
        _ => "Info"
    };
}
