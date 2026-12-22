using CK.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Configurator.Catalog;

/// <summary>
/// The catalog of a source: the analyses of its packages, indexed in memory (a catalog is a few hundred packages).
/// </summary>
public sealed class Catalog
{
    readonly IReadOnlyList<PackageAnalysis> _packages;
    // The packages of the source, without the local code (a package replaced by the local code is back without it).
    readonly IReadOnlyList<PackageAnalysis> _sourcePackages;
    readonly Dictionary<string, (PackageAnalysis Package, AssemblyAnalysis Assembly, TypeAnalysis Type)> _types;
    readonly Dictionary<string, List<(PackageAnalysis Package, TypeAnalysis Type)>> _configurables;
    readonly Dictionary<string, List<(PackageAnalysis Package, TypeAnalysis Type)>> _realObjects;
    readonly Dictionary<string, List<(PackageAnalysis Package, TypeAnalysis Type)>> _singletons;
    readonly Dictionary<string, CommandFamily> _commandsByInterface;
    readonly Dictionary<string, CommandFamily> _commandsByName;

    Catalog( IActivityMonitor monitor, CatalogSource source, IReadOnlyList<PackageAnalysis> packages, IReadOnlyList<PackageAnalysis>? sourcePackages = null )
    {
        Source = source;
        _packages = packages;
        _sourcePackages = sourcePackages ?? packages;
        _types = new Dictionary<string, (PackageAnalysis, AssemblyAnalysis, TypeAnalysis)>( StringComparer.Ordinal );
        _configurables = new Dictionary<string, List<(PackageAnalysis, TypeAnalysis)>>( StringComparer.OrdinalIgnoreCase );
        _realObjects = new Dictionary<string, List<(PackageAnalysis, TypeAnalysis)>>( StringComparer.OrdinalIgnoreCase );
        _singletons = new Dictionary<string, List<(PackageAnalysis, TypeAnalysis)>>( StringComparer.OrdinalIgnoreCase );
        foreach( var p in packages )
        {
            if( p.Assembly is not { } a ) continue;
            foreach( var t in a.Types )
            {
                _types.TryAdd( t.FullName, (p, a, t) );
                if( t.Configurable != null )
                {
                    if( !_configurables.TryGetValue( t.Configurable.Name, out var list ) )
                    {
                        _configurables.Add( t.Configurable.Name, list = new List<(PackageAnalysis, TypeAnalysis)>() );
                    }
                    list.Add( (p, t) );
                }
                if( t.RealObject != null ) Add( _realObjects, t.RealObject, p, t );
                if( t.Singleton != null ) Add( _singletons, t.Singleton, p, t );
            }
        }
        _commandsByInterface = CommandFamily.Compute( monitor, _types );

        static void Add( Dictionary<string, List<(PackageAnalysis, TypeAnalysis)>> byName, string name, PackageAnalysis p, TypeAnalysis t )
        {
            if( !byName.TryGetValue( name, out var list ) ) byName.Add( name, list = new List<(PackageAnalysis, TypeAnalysis)>() );
            list.Add( (p, t) );
        }

        _commandsByName = new Dictionary<string, CommandFamily>( StringComparer.Ordinal );
        foreach( var f in _commandsByInterface.Values.Distinct() )
        {
            if( !_commandsByName.TryAdd( f.Name, f ) )
            {
                monitor.Warn( $"Two commands are named '{f.Name}': '{_commandsByName[f.Name].Primary.Type.CSharpName}' and '{f.Primary.Type.CSharpName}'." );
            }
        }
    }

    /// <summary>
    /// Creates a catalog from analyses (tests: the source can be null).
    /// </summary>
    internal static Catalog Create( IActivityMonitor monitor, CatalogSource source, IReadOnlyList<PackageAnalysis> packages ) => new( monitor, source, packages );

    /// <summary>
    /// Loads the catalog of a source from the cache. Every package of the source must have been analyzed
    /// (see <see cref="CatalogWorker.AnalyzeAsync"/>). A package without its assembly (<see cref="PackageAnalysis.Assembly"/>)
    /// is out of the scope of the configurator: it is ignored, except a tombstone (see <see cref="ProfileChain.IsTombstone"/>).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="source">The source.</param>
    /// <param name="cache">The cache.</param>
    /// <returns>The catalog or null when a package is not analyzed.</returns>
    public static Catalog? Load( IActivityMonitor monitor, CatalogSource source, CatalogCache cache )
    {
        var packages = new List<PackageAnalysis>();
        bool success = true;
        foreach( var p in source.CatalogPackages )
        {
            var a = cache.TryLoad( monitor, p.PackageId, p.Version.ToString() );
            if( a == null )
            {
                monitor.Error( $"Package '{p}' has not been analyzed." );
                success = false;
            }
            else if( a.Assembly != null || source.Chain.IsTombstone( a.PackageId ) )
            {
                packages.Add( a );
            }
            else
            {
                monitor.Trace( $"Package '{p}' has no assembly '{a.PackageId}': it is ignored." );
            }
        }
        return success ? new Catalog( monitor, source, packages ) : null;
    }

    /// <summary>
    /// Creates the catalog of this source with the local code of a solution: its assemblies are pseudo packages
    /// (<see cref="PackageAnalysis.IsLocal"/>) after the packages of the source. An assembly analyzed more than once (a
    /// local project that the Apps of two AppContexts reference) is the one of the latest analysis. A local assembly
    /// replaces the package of the source that has its name (the solution builds that package: its Apps use the local
    /// code). The local pseudo packages of this catalog are replaced.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="local">The analyses of the local code.</param>
    /// <returns>The catalog with the local code.</returns>
    public Catalog WithLocalCode( IActivityMonitor monitor, IEnumerable<LocalCodeAnalysis> local )
    {
        var assemblies = new Dictionary<string, PackageAnalysis>( StringComparer.OrdinalIgnoreCase );
        foreach( var a in local.OrderByDescending( l => l.Date ) )
        {
            foreach( var p in a.ToPackages() ) assemblies.TryAdd( p.PackageId, p );
        }
        foreach( var p in _sourcePackages.Where( p => assemblies.ContainsKey( p.PackageId ) ) )
        {
            monitor.Trace( $"The local code '{p.PackageId}' replaces the package '{p.PackageId}/{p.Version}' of the source." );
        }
        return new Catalog( monitor,
                            Source,
                            _sourcePackages.Where( p => !assemblies.ContainsKey( p.PackageId ) )
                                           .Concat( assemblies.Values.OrderBy( p => p.PackageId, StringComparer.OrdinalIgnoreCase ) )
                                           .ToList(),
                            _sourcePackages );
    }

    /// <summary>
    /// Gets the source of this catalog.
    /// </summary>
    public CatalogSource Source { get; }

    /// <summary>
    /// Gets the analyses of the packages, ordered by package identifier (the pseudo packages of the local code, if any,
    /// are last: see <see cref="WithLocalCode"/>).
    /// </summary>
    public IReadOnlyList<PackageAnalysis> Packages => _packages;

    /// <summary>
    /// Gets the configuration names of the configurable types.
    /// </summary>
    public IEnumerable<string> ConfigurableNames => _configurables.Keys;

    /// <summary>
    /// Gets the commands, by name.
    /// </summary>
    public IReadOnlyDictionary<string, CommandFamily> Commands => _commandsByName;

    /// <summary>
    /// Finds the command of one of its interfaces.
    /// </summary>
    /// <param name="interfaceFullName">The full name of a command interface (the primary one or an extension).</param>
    /// <returns>The command or null.</returns>
    public CommandFamily? FindCommandByInterface( string interfaceFullName ) => _commandsByInterface.GetValueOrDefault( interfaceFullName );

    /// <summary>
    /// Gets the client features whose space covers a type (DS2: all its spaces are in their space), the least first (the
    /// smallest space: "TypeScript" before "NgApp" for a TypeScript package); a space is named by its least feature. Empty
    /// for a type in no space, or in spaces that no feature covers.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The names of the client features.</returns>
    public IReadOnlyList<string> GetCoveringFeatures( TypeAnalysis type )
    {
        if( type.Spaces.Count == 0 ) return [];
        return SpaceFeatures.Where( f => type.Spaces.All( f.Space.Contains ) ).Select( f => f.Name ).ToList();
    }

    /// <summary>
    /// Gets the client features that declare a space (<see cref="ConfigurableType.Space"/>), the least first (the smallest
    /// space, then by name).
    /// </summary>
    public IReadOnlyList<(string Name, IReadOnlyList<string> Space)> SpaceFeatures
        => _spaceFeatures ??= _types.Values.Select( t => t.Type.Configurable )
                                           .Where( c => c is { Kind: "PartyClientFeature", Space: not null } )
                                           .Select( c => (c!.Name, Space: c.Space!) )
                                           .OrderBy( f => f.Space.Count )
                                           .ThenBy( f => f.Name, StringComparer.Ordinal )
                                           .ToList();
    List<(string Name, IReadOnlyList<string> Space)>? _spaceFeatures;

    /// <summary>
    /// Finds a type by its full name.
    /// </summary>
    /// <param name="fullName">The full name of the type.</param>
    /// <returns>The type, its assembly and its package, or null.</returns>
    public (PackageAnalysis Package, AssemblyAnalysis Assembly, TypeAnalysis Type)? FindType( string fullName )
    {
        return _types.TryGetValue( fullName, out var t ) ? t : null;
    }

    /// <summary>
    /// Finds the configurable types of a configuration name (case insensitive). More than one is a conflict that the
    /// configuration of an application must not reach (two packages that offer the same name are not used together).
    /// </summary>
    /// <param name="name">The configuration name.</param>
    /// <returns>The configurable types (empty when none).</returns>
    public IReadOnlyList<(PackageAnalysis Package, TypeAnalysis Type)> FindConfigurable( string name )
    {
        return _configurables.TryGetValue( name, out var list ) ? list : [];
    }

    /// <summary>
    /// Finds the type that declares a configurable real object (<c>[ConfigurableRealObject]</c>, its configurable type of
    /// kind "ConfigurableRealObject"): its keys are the ones that a configuration can always write.
    /// </summary>
    /// <param name="name">The name of the real object (case insensitive).</param>
    /// <returns>The declaring type and its package, or null.</returns>
    public (PackageAnalysis Package, TypeAnalysis Type)? FindRealObject( string name ) => FindDeclaring( _realObjects, name, "ConfigurableRealObject" );

    /// <summary>
    /// Finds the type that declares a configurable singleton (<c>[ConfigurableSingleton]</c>, its configurable type of
    /// kind "ConfigurableSingleton"): its keys are the ones that a configuration can always write.
    /// </summary>
    /// <param name="name">The name of the singleton (case insensitive).</param>
    /// <returns>The declaring type and its package, or null.</returns>
    public (PackageAnalysis Package, TypeAnalysis Type)? FindSingleton( string name ) => FindDeclaring( _singletons, name, "ConfigurableSingleton" );

    /// <summary>
    /// Finds the specializations of a configurable singleton in the catalog: the types that inherit its name and don't
    /// declare it. As for a real object (see <see cref="FindRealObjectSpecializations(string)"/>), the catalog never
    /// knows which one is the most specialized type of an App: a key of a specialization is valid only if the App holds
    /// it.
    /// </summary>
    /// <param name="name">The name of the singleton (case insensitive).</param>
    /// <returns>The specializations and their packages (empty when none).</returns>
    public IReadOnlyList<(PackageAnalysis Package, TypeAnalysis Type)> FindSingletonSpecializations( string name )
    {
        return _singletons.TryGetValue( name, out var list )
                ? list.Where( t => t.Type.Configurable?.Kind != "ConfigurableSingleton" ).ToList()
                : [];
    }

    static (PackageAnalysis Package, TypeAnalysis Type)? FindDeclaring( Dictionary<string, List<(PackageAnalysis Package, TypeAnalysis Type)>> byName, string name, string kind )
    {
        if( !byName.TryGetValue( name, out var list ) ) return null;
        foreach( var t in list )
        {
            if( t.Type.Configurable?.Kind == kind ) return t;
        }
        return null;
    }

    /// <summary>
    /// Finds the specializations of a configurable real object in the catalog: the types that inherit its name and don't
    /// declare it. The catalog holds every package, not the type set of an AppContext: it never knows which one is the
    /// most specialized type of an AppContext (a key of a specialization is valid only if the AppContext holds it).
    /// </summary>
    /// <param name="name">The name of the real object (case insensitive).</param>
    /// <returns>The specializations and their packages (empty when none).</returns>
    public IReadOnlyList<(PackageAnalysis Package, TypeAnalysis Type)> FindRealObjectSpecializations( string name )
    {
        return _realObjects.TryGetValue( name, out var list )
                ? list.Where( t => t.Type.Configurable?.Kind != "ConfigurableRealObject" ).ToList()
                : [];
    }
}
