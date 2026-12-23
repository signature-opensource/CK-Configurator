using CK.Core;
using CK.Setup;
using CK.TypeCache;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace CK.Configurator.Catalog.Worker;

/// <summary>
/// The program of a worker (see <see cref="CatalogWorker"/>): its base directory holds the packages of one source, it
/// analyzes the requested ones and saves their analyses in the cache. The worker of the local code of an AppContext
/// (<see cref="CatalogWorker.StartLocalServerAsync"/>) holds what its Builder holds: it analyzes its local assemblies
/// (<see cref="LocalRequest"/>) and hosts the CKonf plugins with them.
/// </summary>
public static class WorkerProgram
{
    /// <summary>
    /// Whether an exception of the analysis says that the packages of the profile predate what the analyzer uses (a type
    /// or a member is missing).
    /// </summary>
    /// <param name="ex">The exception.</param>
    /// <returns>True when the profile is too old for the analyzer.</returns>
    internal static bool IsTooOld( Exception ex ) => ex is TypeLoadException or MissingMemberException
                                                     || (ex.InnerException is { } inner && IsTooOld( inner ));

    /// <summary>
    /// Runs the worker.
    /// </summary>
    /// <param name="args">The arguments (see <see cref="CatalogWorker.Arguments"/>).</param>
    /// <returns>The exit code: 0 on success.</returns>
    public static int Run( string[] args )
    {
        bool serve = Array.IndexOf( args, CatalogWorker.Arguments.Serve ) >= 0;
        var monitor = new ActivityMonitor( "CK.Configurator.Catalog.Worker" );
        // A server answers on its standard output: its logs go to its standard error.
        monitor.Output.RegisterClient( serve
                                        ? new ActivityMonitorTextWriterClient( Console.Error.Write )
                                        : new ActivityMonitorConsoleClient() );
        try
        {
            var assets = GetArgument( args, CatalogWorker.Arguments.Assets );
            if( serve )
            {
                if( assets == null )
                {
                    monitor.Error( $"Usage: {CatalogWorker.Arguments.Serve} {CatalogWorker.Arguments.Assets} <project.assets.json>" );
                    return 1;
                }
                return WorkerServer.Run( monitor, ReadPackageAssemblies( assets ) ) ? 0 : 2;
            }
            var cacheRoot = GetArgument( args, CatalogWorker.Arguments.Cache );
            var packagesFile = GetArgument( args, CatalogWorker.Arguments.Packages );
            if( assets == null || cacheRoot == null || packagesFile == null )
            {
                monitor.Error( $"Usage: {CatalogWorker.Arguments.Assets} <project.assets.json> {CatalogWorker.Arguments.Cache} <folder> {CatalogWorker.Arguments.Packages} <file>" );
                return 1;
            }
            var requested = File.ReadAllLines( packagesFile )
                                .Select( l => l.Trim() )
                                .Where( l => l.Length > 0 )
                                .Select( l => { int i = l.LastIndexOf( '@' ); return (Id: l[..i], Version: l[(i + 1)..]); } )
                                .ToList();
            var packageAssemblies = ReadPackageAssemblies( assets );
            var metadata = ReadPackageMetadata( monitor, assets );
            return Analyze( monitor, new CatalogCache( cacheRoot ), requested, packageAssemblies, metadata ) ? 0 : 2;
        }
        catch( Exception ex ) when( !serve && IsTooOld( ex ) )
        {
            // The worker runs the packages of the profile: they predate a type or a member that the analyzer uses.
            monitor.Error( "The packages of the profile are too old for this analyzer.", ex );
            return CatalogWorker.TooOldExitCode;
        }
        catch( Exception ex )
        {
            monitor.Error( ex );
            return 3;
        }
        finally
        {
            monitor.MonitorEnd();
        }
    }

    static string? GetArgument( string[] args, string name )
    {
        int i = Array.IndexOf( args, name );
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    /// <summary>
    /// Reads the runtime assemblies of each package ("PackageId/Version" lower case) from a project.assets.json.
    /// </summary>
    /// <param name="assetsPath">The project.assets.json path.</param>
    /// <returns>The simple assembly names of each package.</returns>
    public static Dictionary<string, List<string>> ReadPackageAssemblies( string assetsPath )
    {
        var result = new Dictionary<string, List<string>>( StringComparer.OrdinalIgnoreCase );
        using var doc = JsonDocument.Parse( File.ReadAllBytes( assetsPath ) );
        foreach( var target in doc.RootElement.GetProperty( "targets" ).EnumerateObject() )
        {
            // The worker has one target (net10.0, no runtime identifier).
            foreach( var lib in target.Value.EnumerateObject() )
            {
                if( lib.Value.GetProperty( "type" ).GetString() != "package" ) continue;
                var names = new List<string>();
                if( lib.Value.TryGetProperty( "runtime", out var runtime ) )
                {
                    foreach( var f in runtime.EnumerateObject() )
                    {
                        if( f.Name.EndsWith( ".dll", StringComparison.OrdinalIgnoreCase ) )
                        {
                            names.Add( Path.GetFileNameWithoutExtension( f.Name ) );
                        }
                    }
                }
                result[lib.Name] = names;
            }
            break;
        }
        return result;
    }

    /// <summary>
    /// What the worker reads of a package beside its assemblies.
    /// </summary>
    /// <param name="ReadmeFile">The readme file path (null when it has none).</param>
    /// <param name="Description">The nuspec description (null when it has none).</param>
    /// <param name="Dependencies">The direct dependencies (for the target framework of the worker).</param>
    public sealed record PackageMetadata( string? ReadmeFile, string? Description, IReadOnlyList<PackageDependency> Dependencies );

    /// <summary>
    /// Reads the metadata of each package ("PackageId/Version" lower case) of a project.assets.json: its direct
    /// dependencies (its "dependencies" in the target of the worker), the <c>&lt;description&gt;</c> of its nuspec and its
    /// readme: the file that the <c>&lt;readme&gt;</c> of its nuspec names (its "Package.md" without one), in its folder of
    /// the package folders.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="assetsPath">The project.assets.json path.</param>
    /// <returns>The metadata of the packages.</returns>
    public static Dictionary<string, PackageMetadata> ReadPackageMetadata( IActivityMonitor monitor, string assetsPath )
    {
        var result = new Dictionary<string, PackageMetadata>( StringComparer.OrdinalIgnoreCase );
        using var doc = JsonDocument.Parse( File.ReadAllBytes( assetsPath ) );
        // The worker has one target (net10.0, no runtime identifier).
        var dependencies = new Dictionary<string, List<PackageDependency>>( StringComparer.OrdinalIgnoreCase );
        foreach( var target in doc.RootElement.GetProperty( "targets" ).EnumerateObject() )
        {
            foreach( var lib in target.Value.EnumerateObject() )
            {
                if( lib.Value.TryGetProperty( "dependencies", out var deps ) )
                {
                    dependencies[lib.Name] = deps.EnumerateObject()
                                                 .Select( d => new PackageDependency( d.Name, d.Value.GetString() ?? "" ) )
                                                 .OrderBy( d => d.PackageId, StringComparer.OrdinalIgnoreCase )
                                                 .ToList();
                }
            }
            break;
        }
        var packageFolders = doc.RootElement.GetProperty( "packageFolders" ).EnumerateObject().Select( f => f.Name ).ToList();
        foreach( var lib in doc.RootElement.GetProperty( "libraries" ).EnumerateObject() )
        {
            if( lib.Value.GetProperty( "type" ).GetString() != "package"
                || !lib.Value.TryGetProperty( "path", out var pathElement )
                || pathElement.GetString() is not string path )
            {
                continue;
            }
            var folder = packageFolders.Select( f => Path.Combine( f, path ) ).FirstOrDefault( Directory.Exists );
            if( folder == null ) continue;
            string? file = null;
            string? description = null;
            var nuspec = Directory.EnumerateFiles( folder, "*.nuspec" ).FirstOrDefault();
            if( nuspec != null )
            {
                try
                {
                    var x = System.Xml.Linq.XDocument.Load( nuspec );
                    description = x.Descendants().FirstOrDefault( e => e.Name.LocalName == "description" )?.Value.Trim();
                    if( string.IsNullOrEmpty( description ) ) description = null;
                    var readme = x.Descendants().FirstOrDefault( e => e.Name.LocalName == "readme" )?.Value;
                    if( !string.IsNullOrWhiteSpace( readme ) )
                    {
                        file = Path.Combine( folder, readme.Replace( '\\', Path.DirectorySeparatorChar ).Replace( '/', Path.DirectorySeparatorChar ) );
                    }
                }
                catch( Exception ex )
                {
                    monitor.Warn( $"Unable to read the nuspec '{nuspec}'.", ex );
                }
            }
            // Without a <readme>, the "Package.md" at the root of the package (the docs/Package.md of a project of the stack).
            if( file == null || !File.Exists( file ) ) file = Path.Combine( folder, "Package.md" );
            result[lib.Name] = new PackageMetadata( File.Exists( file ) ? file : null,
                                                    description,
                                                    dependencies.TryGetValue( lib.Name, out var d ) ? d : [] );
        }
        return result;
    }

    /// <summary>
    /// Loads the assemblies of the worker's folder (the discover mode of the assembly cache on its base directory).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <returns>The assembly cache result or null on error.</returns>
    internal static AssemblyCache.Result? LoadTypes( IActivityMonitor monitor )
    {
        PreOpenAssemblies( monitor, AppContext.BaseDirectory );
        var config = new EngineConfiguration();
        config.FirstBinPath.Path = AppContext.BaseDirectory;
        config.FirstBinPath.DiscoverAssembliesFromPath = true;
        var result = AssemblyCache.Run( monitor, config );
        if( !result.Success )
        {
            monitor.Error( "The assembly cache failed on the worker's folder." );
            return null;
        }
        return result;
    }

    /// <summary>
    /// Opens the assemblies of a folder in parallel, before they are loaded one at a time. An antivirus scans a new file
    /// when it is first opened: on the first launch of a worker (after its build), the sequential load of its 400
    /// assemblies waited for 400 scans in a row (17 s); opened in parallel, they are scanned concurrently (5 s). Once
    /// scanned, opening them costs nothing.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="folder">The folder of the assemblies.</param>
    internal static void PreOpenAssemblies( IActivityMonitor monitor, string folder )
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var files = Directory.GetFiles( folder, "*.dll" );
        System.Threading.Tasks.Parallel.ForEach( files,
                                                 new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 16 },
                                                 f =>
                                                 {
                                                     try
                                                     {
                                                         using var s = File.OpenRead( f );
                                                         s.ReadByte();
                                                     }
                                                     catch( IOException )
                                                     {
                                                         // The load reports it.
                                                     }
                                                     catch( UnauthorizedAccessException )
                                                     {
                                                     }
                                                 } );
        monitor.Trace( $"Opened the {files.Length} assemblies in {System.Diagnostics.Stopwatch.GetElapsedTime( start ).TotalMilliseconds:0} ms." );
    }

    // Analyzes the local assemblies (their simple names) and writes their LocalCodeAnalysis.
    // The analysis of the local assemblies of the worker of the local code (its LocalRequest).
    internal static bool AnalyzeLocal( IActivityMonitor monitor, AssemblyCache.Result result, IReadOnlyCollection<string> names, string output )
    {
        var analyzer = new TypeAnalyzer( result.TypeCache, names.ToHashSet( StringComparer.OrdinalIgnoreCase ) );
        var assemblies = new List<LocalAssembly>();
        bool success = true;
        foreach( var name in names )
        {
            if( !result.AssemblyCache.Assemblies.TryGetValue( name, out var cached ) )
            {
                monitor.Error( $"The local assembly '{name}' has not been loaded by the assembly cache." );
                success = false;
                continue;
            }
            using( monitor.OpenInfo( $"Analyzing the local assembly '{name}'." ) )
            {
                assemblies.Add( new LocalAssembly( cached.Assembly.ManifestModule.ModuleVersionId, analyzer.Analyze( monitor, cached ) ) );
            }
        }
        if( !success || !analyzer.Success ) return false;
        File.WriteAllBytes( output, CatalogJson.WriteLocal( new LocalCodeAnalysis { Date = DateTime.UtcNow, Assemblies = assemblies } ) );
        return true;
    }

    static bool Analyze( IActivityMonitor monitor,
                         CatalogCache cache,
                         List<(string Id, string Version)> requested,
                         Dictionary<string, List<string>> packageAssemblies,
                         Dictionary<string, PackageMetadata> metadata )
    {
        var result = LoadTypes( monitor );
        if( result == null ) return false;
        var analyzer = new TypeAnalyzer( result.TypeCache );
        bool success = true;
        foreach( var (id, version) in requested )
        {
            if( !packageAssemblies.TryGetValue( $"{id}/{version}", out var names ) )
            {
                if( CatalogWorker.IsAnalyzerPackage( id ) )
                {
                    // Not referenced: its assembly is the worker's own one (see CatalogWorker.WriteProject).
                    names = [id];
                }
            }
            if( names == null )
            {
                monitor.Error( $"Package '{id}@{version}' is not in the worker's assets." );
                success = false;
                continue;
            }
            using( monitor.OpenInfo( $"Analyzing '{id}@{version}'." ) )
            {
                // One package is one assembly: the one named as the package, the others are ignored. A package without
                // it is out of the scope of the configurator (a tombstone, a meta package): no assembly.
                AssemblyAnalysis? assembly = null;
                var name = names.FirstOrDefault( n => n.Equals( id, StringComparison.OrdinalIgnoreCase ) );
                if( name == null )
                {
                    monitor.Info( $"Package '{id}' has no assembly '{id}': it has no analysis of its own." );
                }
                else if( !result.AssemblyCache.Assemblies.TryGetValue( name, out var cached ) )
                {
                    monitor.Warn( $"Assembly '{name}' of '{id}' has not been loaded by the assembly cache." );
                }
                else
                {
                    assembly = analyzer.Analyze( monitor, cached );
                }
                metadata.TryGetValue( $"{id}/{version}", out var m );
                cache.Save( new PackageAnalysis
                {
                    PackageId = id,
                    Version = version,
                    Assembly = assembly,
                    Readme = m?.ReadmeFile != null ? File.ReadAllText( m.ReadmeFile ) : null,
                    Description = m?.Description,
                    Dependencies = m?.Dependencies ?? []
                } );
            }
        }
        return success && analyzer.Success;
    }
}
