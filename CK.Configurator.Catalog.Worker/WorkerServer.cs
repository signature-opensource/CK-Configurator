using CK.Core;
using CK.Setup;
using CK.TypeCache;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Configurator.Catalog.Worker;

/// <summary>
/// The server mode of a worker: the packages are loaded once, the <see cref="WorkerRequest"/> lines of the standard
/// input are answered on the standard output until the input is closed.
/// </summary>
static class WorkerServer
{
    public static bool Run( IActivityMonitor monitor, Dictionary<string, List<string>> packageAssemblies )
    {
        var result = WorkerProgram.LoadTypes( monitor );
        if( result == null ) return false;
        // The package identifier (without its version) to its assemblies.
        var byPackage = new Dictionary<string, List<string>>( StringComparer.OrdinalIgnoreCase );
        foreach( var (key, names) in packageAssemblies )
        {
            byPackage[key[..key.IndexOf( '/' )]] = names;
        }
        // The CKonf plugins: created by the first request that needs them.
        WorkerPlugins? plugins = null;
        string? pluginsUnavailable = null;
        bool pluginsCreated = false;
        monitor.Info( "Ready." );
        string? line;
        while( (line = Console.In.ReadLine()) != null )
        {
            if( line.Length == 0 ) continue;
            WorkerResponse response;
            int id = 0;
            using( monitor.CollectEntries( out var errors, LogLevelFilter.Error ) )
            {
                ClosureResult? closure = null;
                AppSetResult? appSet = null;
                PublicTypesResult? publicTypes = null;
                PluginsResult? pluginsResult = null;
                AnalyzeResult? analyze = null;
                LocalResult? local = null;
                HandlerSourcesResult? handlerSources = null;
                try
                {
                    var request = WorkerProtocol.ReadRequest( line );
                    id = request.Id;
                    if( request.Closure != null )
                    {
                        closure = ComputeClosure( monitor, result, byPackage, request.Closure );
                    }
                    else if( request.AppSet != null )
                    {
                        try
                        {
                            appSet = ComputeAppSet( monitor, result, byPackage, request.AppSet );
                        }
                        catch( Exception ex ) when( ex is TypeLoadException or MissingMethodException or MissingFieldException )
                        {
                            // The worker runs the packages of the profile: CK.TypeCache.PackageSelection appeared on 2026-12-04.
                            monitor.Error( $"The packages of this profile predate the sets of the Apps (CK.TypeCache.PackageSelection): {ex.Message}" );
                        }
                    }
                    else if( request.PublicTypes != null )
                    {
                        publicTypes = ComputePublicTypes( monitor, result, byPackage, request.PublicTypes );
                    }
                    else if( request.Plugins != null )
                    {
                        EnsurePlugins();
                        pluginsResult = new PluginsResult { Models = plugins?.Models ?? [], Unavailable = pluginsUnavailable, Packages = PluginPackages() };
                    }
                    else if( request.Analyze != null )
                    {
                        EnsurePlugins();
                        if( plugins == null )
                        {
                            analyze = new AnalyzeResult { Skipped = pluginsUnavailable };
                        }
                        else
                        {
                            try
                            {
                                // The local assemblies are in the BinPath when the worker has them: the worker of the
                                // local code of the AppContext (LW6).
                                var names = AssemblyNames( byPackage, request.Analyze.AppSet.References ).Concat( request.Analyze.LocalAssemblies );
                                analyze = plugins.Analyze( request.Analyze, names );
                            }
                            catch( Exception ex ) when( WorkerPlugins.IsPredating( ex ) )
                            {
                                analyze = new AnalyzeResult { Skipped = $"The packages of the worker predate the analysis of an App, or their versions don't match: {ex.Message}", IsLoadError = true };
                            }
                        }
                    }
                    else if( request.Local != null )
                    {
                        if( WorkerProgram.AnalyzeLocal( monitor, result, request.Local.Assemblies, request.Local.Output ) )
                        {
                            local = new LocalResult { Output = request.Local.Output };
                        }
                    }
                    else if( request.HandlerSources != null )
                    {
                        handlerSources = HandlerLocator.Locate( monitor, result, request.HandlerSources );
                    }
                    else
                    {
                        monitor.Error( "Empty request." );
                    }
                }
                catch( Exception ex )
                {
                    monitor.Error( "Request failed.", ex );
                }
                response = errors.Count > 0
                            ? new WorkerResponse { Id = id, Errors = errors.Select( e => e.Text ).ToList() }
                            : new WorkerResponse { Id = id, Closure = closure, AppSet = appSet, PublicTypes = publicTypes, Plugins = pluginsResult, Analyze = analyze, Local = local, HandlerSources = handlerSources };
            }
            Console.Out.WriteLine( WorkerProtocol.Write( response ) );
            Console.Out.Flush();
        }
        monitor.Info( "Input closed: stopping." );
        return true;

        // The packages of the plugins, "PackageId/Version": the ones of their CKonf assemblies.
        List<string> PluginPackages()
        {
            if( plugins == null ) return [];
            var names = plugins.PluginAssemblies.ToHashSet( StringComparer.OrdinalIgnoreCase );
            return packageAssemblies.Where( kv => kv.Value.Any( names.Contains ) ).Select( kv => kv.Key ).Order( StringComparer.Ordinal ).ToList();
        }

        // A profile without plugins (none of its packages has a CKonf assembly) has no models: it is not unavailable.
        void EnsurePlugins()
        {
            if( pluginsCreated ) return;
            pluginsCreated = true;
            plugins = WorkerPlugins.TryCreate( monitor, result, out pluginsUnavailable );
            if( plugins == null ) pluginsUnavailable ??= "The CKonf plugins of the profile can't be created (see the logs of the worker).";
        }
    }

    // The assembly names of packages (the ones that the worker doesn't have are skipped).
    static IEnumerable<string> AssemblyNames( Dictionary<string, List<string>> byPackage, IEnumerable<string> packages )
    {
        return packages.SelectMany( p => byPackage.TryGetValue( p, out var names ) ? names : [] ).Distinct( StringComparer.OrdinalIgnoreCase );
    }

    static PublicTypesResult ComputePublicTypes( IActivityMonitor monitor,
                                                 AssemblyCache.Result result,
                                                 Dictionary<string, List<string>> byPackage,
                                                 PublicTypesRequest request )
    {
        var types = new SortedSet<string>( StringComparer.Ordinal );
        foreach( var p in request.Packages )
        {
            if( !byPackage.TryGetValue( p, out var names ) )
            {
                monitor.Warn( $"Package '{p}' is not in the worker." );
                continue;
            }
            foreach( var name in names )
            {
                if( !result.AssemblyCache.Assemblies.TryGetValue( name, out var a ) ) continue;
                Type?[] exported;
                try
                {
                    exported = a.Assembly.GetExportedTypes();
                }
                catch( System.Reflection.ReflectionTypeLoadException ex )
                {
                    exported = ex.Types;
                }
                foreach( var t in exported )
                {
                    if( t != null && t.FullName != null && !t.IsGenericTypeDefinition ) types.Add( $"{t.FullName}, {name}" );
                }
            }
        }
        return new PublicTypesResult { Types = types.ToList() };
    }

    static AppSetResult ComputeAppSet( IActivityMonitor monitor,
                                       AssemblyCache.Result result,
                                       Dictionary<string, List<string>> byPackage,
                                       AppSetRequest request )
    {
        // The heads: the Model assemblies of the references (a reference that the worker doesn't have is skipped: the
        // backend sends the packages of the catalog).
        var heads = new HashSet<CachedAssembly>();
        foreach( var p in request.References )
        {
            if( !byPackage.TryGetValue( p, out var names ) )
            {
                monitor.Warn( $"Package '{p}' is not in the worker." );
                continue;
            }
            foreach( var name in names )
            {
                if( result.AssemblyCache.Assemblies.TryGetValue( name, out var a ) ) heads.Add( a );
            }
        }
        // The packages of an App are the references of its App project: no written package restricts the set.
        var selection = PackageSelection.Compute( heads, [], request.ExcludedPackages );

        // The excluded single types (Liskov: an excluded type excludes everything that is it).
        var excludedTypes = new List<(string Name, Type Type)>();
        var unmatchedTypes = new List<string>();
        foreach( var n in request.ExcludedTypes )
        {
            var t = Type.GetType( n, throwOnError: false );
            if( t != null ) excludedTypes.Add( (n, t) );
            else unmatchedTypes.Add( n );
        }
        var matched = new HashSet<string>();
        var excludedModelTypes = new List<ExcludedModelType>();
        var kept = new List<ICachedType>();
        foreach( var a in selection.Kept )
        {
            foreach( var t in TypeAnalyzer.GetModelTypes( a, result.TypeCache ) )
            {
                var excluder = FindExcluder( t.Type );
                if( excluder != null )
                {
                    matched.Add( excluder );
                    excludedModelTypes.Add( new ExcludedModelType { Type = t.Type.FullName!, ExcludedBy = excluder } );
                }
                else kept.Add( t );
            }
        }
        unmatchedTypes.AddRange( excludedTypes.Select( e => e.Name ).Where( n => !matched.Contains( n ) ) );

        // The requirements that an exclusion breaks: [AlsoRegisterType] and [Requires] (the optional ones never break).
        var broken = new List<BrokenRequirement>();
        var silent = new ActivityMonitor( ActivityMonitorOptions.SkipAutoConfiguration );
        foreach( var k in kept )
        {
            foreach( var also in k.AlsoRegisterTypes ) Check( k, "AlsoRegisterType", also.Type );
            var requires = new RequiresCollector();
            ResPackageRelationReader.Read( silent, k, ref requires );
            if( requires.Targets != null )
            {
                foreach( var r in requires.Targets ) Check( k, "Requires", r );
            }
        }
        return new AppSetResult
        {
            Models = Names( selection.Models ),
            Kept = Names( selection.Kept ),
            Cut = Names( selection.Cut ),
            UnmatchedExclusions = selection.UnmatchedExclusions,
            UnmatchedExcludedTypes = unmatchedTypes.Order( StringComparer.Ordinal ).ToList(),
            ExcludedModelTypes = excludedModelTypes,
            BrokenRequirements = broken
        };

        string? FindExcluder( Type t )
        {
            foreach( var (name, type) in excludedTypes )
            {
                if( type.Excludes( t ) ) return name;
            }
            return null;
        }

        void Check( ICachedType k, string relation, Type target )
        {
            string? excludedBy = null;
            if( result.AssemblyCache.Assemblies.TryGetValue( target.Assembly.GetName().Name!, out var a ) && selection.Cut.Contains( a ) )
            {
                excludedBy = $"*, {a.Name}";
            }
            else if( FindExcluder( target ) is string e )
            {
                excludedBy = e;
            }
            if( excludedBy != null )
            {
                broken.Add( new BrokenRequirement { Type = k.Type.FullName!, Relation = relation, Target = target.FullName ?? target.Name, ExcludedBy = excludedBy } );
            }
        }

        static List<string> Names( IEnumerable<CachedAssembly> assemblies ) => assemblies.Select( a => a.Name ).Order( StringComparer.Ordinal ).ToList();
    }

    // The required (non optional) targets of a type that are types.
    struct RequiresCollector : IResPackageRelationVisitor
    {
        public List<Type>? Targets;

        public void OnPackage( IActivityMonitor monitor, ResPackageDescriptor.Ref package ) { }

        public void OnRelation( IActivityMonitor monitor, ResRelationKind kind, ResPackageDescriptor.Ref target )
        {
            if( kind == ResRelationKind.Requires && !target.IsOptional && target.AsType is Type t ) (Targets ??= []).Add( t );
        }
    }

    static ClosureResult? ComputeClosure( IActivityMonitor monitor,
                                          AssemblyCache.Result result,
                                          Dictionary<string, List<string>> byPackage,
                                          ClosureRequest request )
    {
        // The candidates: the concrete resource groups of the models of the packages (an abstraction is never a package).
        var candidates = new List<ICachedType>();
        foreach( var p in request.Packages )
        {
            if( !byPackage.TryGetValue( p, out var names ) )
            {
                monitor.Error( $"Package '{p}' is not in the worker." );
                continue;
            }
            foreach( var name in names )
            {
                if( !result.AssemblyCache.Assemblies.TryGetValue( name, out var a ) || !a.Kind.IsModel() ) continue;
                foreach( var t in TypeAnalyzer.GetModelTypes( a, result.TypeCache ) )
                {
                    if( !typeof( IResourceGroup ).IsAssignableFrom( t.Type ) || t.Type.IsGenericTypeDefinition ) continue;
                    if( t.TryGetMapping( monitor, out var mapping ) && !mapping.IsKey ) candidates.Add( t );
                }
            }
        }
        var roots = new HashSet<string>( request.Roots, StringComparer.Ordinal );
        foreach( var unknown in roots.Except( candidates.Select( c => c.Type.FullName! ), StringComparer.Ordinal ) )
        {
            monitor.Error( $"Root '{unknown}' is not a package of the requested packages." );
        }
        var kept = ResPackageClosure.Compute( monitor, result.TypeCache, candidates, c => roots.Contains( c.Type.FullName! ) );
        return kept == null
                ? null
                : new ClosureResult { Kept = kept.Select( k => k.Type.FullName! ).Order( StringComparer.Ordinal ).ToList() };
    }
}
