using CK.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace CK.Configurator.Catalog;

/// <summary>
/// The worker of a source: a generated project that references the packages of the source and the analyzer
/// (CK.Configurator.Catalog.Worker), restored, built and run. Its folder holds exactly one version of each package:
/// the analyzer loads their types (the TypeCache loads the assemblies of its base directory) and runs their code.
/// <para>
/// One source, one worker process: another source is another worker, nothing is unloaded.
/// </para>
/// </summary>
public static class CatalogWorker
{
    /// <summary>
    /// The exit code of the analysis of the worker when the packages of the profile are too old for the analyzer (they
    /// predate the contracts that it uses): <see cref="AnalyzeAsync"/> raises a <see cref="CatalogProfileTooOldException"/>.
    /// </summary>
    public const int TooOldExitCode = 4;

    /// <summary>
    /// The arguments of the worker program.
    /// </summary>
    public static class Arguments
    {
        /// <summary>
        /// The path of the "project.assets.json" of the worker project: it maps the packages to their assemblies.
        /// </summary>
        public const string Assets = "--assets";

        /// <summary>
        /// The root of the <see cref="CatalogCache"/>.
        /// </summary>
        public const string Cache = "--cache";

        /// <summary>
        /// The path of a text file: one "PackageId@Version" per line, the packages to analyze.
        /// </summary>
        public const string Packages = "--packages";

        /// <summary>
        /// Runs the worker as a server (see <see cref="CatalogWorkerServer"/>): it answers the <see cref="WorkerRequest"/>
        /// lines of its standard input until it is closed.
        /// </summary>
        public const string Serve = "--serve";
    }

    /// <summary>
    /// Analyzes the packages of a source that are not in the cache yet: generates the worker project in
    /// <paramref name="workerFolder"/>, builds it and runs it.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="source">The source.</param>
    /// <param name="cache">The cache of the analyses.</param>
    /// <param name="workerFolder">The folder of the worker project (one per source).</param>
    /// <param name="analyzer">How the worker project references the analyzer.</param>
    /// <param name="onStep">Optional callback of the steps (<see cref="CatalogWorkerStep.Building"/>, <see cref="CatalogWorkerStep.Analyzing"/>).</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>True on success, false on error.</returns>
    /// <exception cref="CatalogProfileTooOldException">The packages of the profile are too old for the analyzer.</exception>
    public static async Task<bool> AnalyzeAsync( IActivityMonitor monitor,
                                                 CatalogSource source,
                                                 CatalogCache cache,
                                                 string workerFolder,
                                                 AnalyzerReference analyzer,
                                                 Action<CatalogWorkerStep>? onStep = null,
                                                 CancellationToken cancel = default )
    {
        var packages = source.CatalogPackages.ToList();
        var missing = packages.Where( p => !cache.Contains( p.PackageId, p.Version.ToString() ) ).ToList();
        if( missing.Count == 0 )
        {
            monitor.Info( $"The {packages.Count} packages of '{source.Profile}' are already analyzed." );
            return true;
        }
        using( monitor.OpenInfo( $"Analyzing {missing.Count} packages (out of {packages.Count}) of '{source.Profile}' in '{workerFolder}'." ) )
        {
            workerFolder = Path.GetFullPath( workerFolder );
            // Always built: the analysis reads the metadata of the packages in the global packages folder (that may
            // have been cleared since the last build).
            if( !await BuildAsync( monitor, source, workerFolder, analyzer, reuse: false, onStep, cancel ).ConfigureAwait( false ) ) return false;
            var packagesFile = Path.Combine( workerFolder, "packages.txt" );
            File.WriteAllLines( packagesFile, missing.Select( p => $"{p.PackageId}@{p.Version}" ) );
            onStep?.Invoke( CatalogWorkerStep.Analyzing );
            int exitCode = await RunProcessAsync( monitor,
                                                  workerFolder,
                                                  GetExecutablePath( workerFolder ),
                                                  [Arguments.Assets, GetAssetsPath( workerFolder ), Arguments.Cache, cache.Root, Arguments.Packages, packagesFile],
                                                  cancel ).ConfigureAwait( false );
            if( exitCode == TooOldExitCode ) throw new CatalogProfileTooOldException( source.Profile.ToString() );
            if( exitCode != 0 )
            {
                monitor.Error( "The worker failed." );
                return false;
            }
            var stillMissing = missing.Where( p => !cache.Contains( p.PackageId, p.Version.ToString() ) ).ToList();
            if( stillMissing.Count > 0 )
            {
                monitor.Error( $"The worker didn't analyze {stillMissing.Count} packages: '{stillMissing.Select( p => p.ToString() ).Concatenate( "', '" )}'." );
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// Starts the worker of a source as a server: the worker project is generated and built (when its generated files
    /// changed since its last build, see <see cref="BuildStampFileName"/>), the worker process loads the packages once
    /// (the returned server is ready) and answers the requests until the returned server is disposed.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="source">The source.</param>
    /// <param name="workerFolder">The folder of the worker project (one per source).</param>
    /// <param name="analyzer">How the worker project references the analyzer.</param>
    /// <param name="onStep">Optional callback of the steps (<see cref="CatalogWorkerStep.Building"/> when the project is built, <see cref="CatalogWorkerStep.Loading"/>).</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The server or null on error.</returns>
    public static async Task<CatalogWorkerServer?> StartServerAsync( IActivityMonitor monitor,
                                                                    CatalogSource source,
                                                                    string workerFolder,
                                                                    AnalyzerReference analyzer,
                                                                    Action<CatalogWorkerStep>? onStep = null,
                                                                    CancellationToken cancel = default )
    {
        workerFolder = Path.GetFullPath( workerFolder );
        if( !await BuildAsync( monitor, source, workerFolder, analyzer, reuse: true, onStep, cancel ).ConfigureAwait( false ) ) return null;
        onStep?.Invoke( CatalogWorkerStep.Loading );
        var server = CatalogWorkerServer.Start( monitor,
                                                workerFolder,
                                                GetExecutablePath( workerFolder ),
                                                [Arguments.Serve, Arguments.Assets, GetAssetsPath( workerFolder )] );
        if( server != null && !await server.WaitReadyAsync( monitor, cancel ).ConfigureAwait( false ) )
        {
            await server.DisposeAsync().ConfigureAwait( false );
            return null;
        }
        return server;
    }

    /// <summary>
    /// The name of the file, in the "obj" folder of a worker project, that holds the hash of the generated files of its
    /// last successful build (see <see cref="StartServerAsync"/>).
    /// </summary>
    public const string BuildStampFileName = "ck-worker-build.stamp";

    // Builds the worker project. When reuse is true and the analyzer is a package, a project whose generated files are
    // the ones of its last successful build (its stamp) and whose outputs are there is not built again (a no-op build
    // costs 3 seconds): its packages have exact versions. The analyzer as a project (the development of the analyzer)
    // can change without the generated files: it is always built.
    static async Task<bool> BuildAsync( IActivityMonitor monitor,
                                        CatalogSource source,
                                        string workerFolder,
                                        AnalyzerReference analyzer,
                                        bool reuse,
                                        Action<CatalogWorkerStep>? onStep,
                                        CancellationToken cancel )
    {
        Directory.CreateDirectory( workerFolder );
        WriteProject( workerFolder, source, source.CatalogPackages.Select( p => (p.PackageId, p.Version.ToString()) ), analyzer );
        if( reuse && IsUpToDate( workerFolder, analyzer ) )
        {
            monitor.Info( "The worker project didn't change since its last build: it is not built again." );
            return true;
        }
        onStep?.Invoke( CatalogWorkerStep.Building );
        // A fresh worker folder has no "obj" folder yet (File.Delete throws on a missing folder).
        var stampPath = Path.Combine( workerFolder, "obj", BuildStampFileName );
        if( File.Exists( stampPath ) ) File.Delete( stampPath );
        if( !await RunAsync( monitor, workerFolder, "dotnet", ["build", "-c", "Release", "-nologo", "-v:q"], cancel ).ConfigureAwait( false ) )
        {
            monitor.Error( "The worker project failed to build." );
            return false;
        }
        WriteBuildStamp( workerFolder );
        return true;
    }

    // Whether the last successful build of a worker project (WriteBuildStamp) is the one of its generated files and its
    // outputs are there. Never with the analyzer as a project.
    internal static bool IsUpToDate( string workerFolder, AnalyzerReference analyzer )
    {
        var stampPath = Path.Combine( workerFolder, "obj", BuildStampFileName );
        return analyzer.ProjectPath == null
               && IsBuilt( workerFolder )
               && File.Exists( stampPath )
               && File.ReadAllText( stampPath ) == ComputeBuildStamp( workerFolder );
    }

    // Records that the generated files of a worker project are built.
    internal static void WriteBuildStamp( string workerFolder )
    {
        File.WriteAllText( Path.Combine( workerFolder, "obj", BuildStampFileName ), ComputeBuildStamp( workerFolder ) );
    }

    // The hash of the generated files of a worker project (WriteProject).
    static string ComputeBuildStamp( string workerFolder ) => ComputeStamp( workerFolder, "CatalogWorker.csproj" );

    // The hash of the generated files of a worker project (its project file is the one of the worker of a source or the
    // one of the worker of the local code).
    static string ComputeStamp( string workerFolder, string projectFile )
    {
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash( System.Security.Cryptography.HashAlgorithmName.SHA256 );
        foreach( var name in (string[])[projectFile, "Program.cs", "nuget.config", "Directory.Build.props", "Directory.Build.targets"] )
        {
            hash.AppendData( Encoding.UTF8.GetBytes( name ) );
            hash.AppendData( File.ReadAllBytes( Path.Combine( workerFolder, name ) ) );
        }
        return Convert.ToHexString( hash.GetHashAndReset() );
    }

    // Whether the outputs that the worker needs to run are there (a clean removes some of them).
    static bool IsBuilt( string workerFolder )
    {
        var exe = GetExecutablePath( workerFolder );
        var bin = Path.GetDirectoryName( exe )!;
        return File.Exists( exe )
               && File.Exists( Path.Combine( bin, "CatalogWorker.dll" ) )
               && File.Exists( Path.Combine( bin, "CatalogWorker.runtimeconfig.json" ) )
               && File.Exists( Path.Combine( bin, "CatalogWorker.deps.json" ) )
               && File.Exists( GetAssetsPath( workerFolder ) );
    }

    /// <summary>
    /// Analyzes the local code of the Apps of an AppContext once: its worker is started (see
    /// <see cref="StartLocalServerAsync"/>), asked (see <see cref="LocalWorkerServer.AnalyzeAsync"/>) and stopped.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="source">The source of the catalog (its feeds).</param>
    /// <param name="solutionFolder">The folder of the solution (its package sources).</param>
    /// <param name="projects">The projects that the worker references (the Builder of the AppContext, or its App projects).</param>
    /// <param name="localAssemblies">The assembly names of their local code (the App projects and the local projects that they reference).</param>
    /// <param name="workerFolder">The folder of the worker project (one per AppContext).</param>
    /// <param name="analyzer">How the worker project references the analyzer.</param>
    /// <param name="previous">The previous analysis, if any.</param>
    /// <param name="onStep">Optional callback of the steps.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The analysis or null on error.</returns>
    public static async Task<LocalCodeAnalysis?> AnalyzeLocalAsync( IActivityMonitor monitor,
                                                                    CatalogSource source,
                                                                    string solutionFolder,
                                                                    IReadOnlyList<string> projects,
                                                                    IReadOnlyList<string> localAssemblies,
                                                                    string workerFolder,
                                                                    AnalyzerReference analyzer,
                                                                    LocalCodeAnalysis? previous = null,
                                                                    Action<CatalogWorkerStep>? onStep = null,
                                                                    CancellationToken cancel = default )
    {
        await using var server = await StartLocalServerAsync( monitor, source, solutionFolder, projects, [], localAssemblies, workerFolder, analyzer, null, onStep, cancel )
                                        .ConfigureAwait( false );
        return server == null ? null : await server.AnalyzeAsync( monitor, previous, onStep, cancel ).ConfigureAwait( false );
    }

    /// <summary>
    /// Starts the worker of the local code of an AppContext as a server (LW1-LW4, LW7): a worker project generated in
    /// <paramref name="workerFolder"/> references the Builder of the AppContext (its App projects, with the NuGet
    /// unification of the build, never the Apps of another AppContext, and its engines: the App builder contributors),
    /// the packages of the CKonf plugins of the profile (at the profile's versions) and the analyzer. It is built in Debug
    /// (the configuration of the check's build of the Builder: the projects are up to date) and started: it analyzes its
    /// local assemblies (<see cref="LocalWorkerServer.AnalyzeAsync"/>) and hosts the plugins with the local code
    /// (<see cref="CatalogWorkerServer.AnalyzeAsync"/> with the <see cref="AnalyzeRequest.LocalAssemblies"/>).
    /// <para>
    /// Its restore uses the package sources of the solution (its nuget.config files) and the feeds of the source. A
    /// <paramref name="running"/> worker whose generated project is the same and whose local assemblies are the ones of
    /// the outputs of the projects (their MVIDs) is returned as is: a running worker locks its assemblies, it is otherwise
    /// stopped before the build.
    /// </para>
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="source">The source of the catalog (its feeds).</param>
    /// <param name="solutionFolder">The folder of the solution (its package sources).</param>
    /// <param name="projects">The projects that the worker references (the Builder of the AppContext, or its App projects).</param>
    /// <param name="pluginPackages">The packages of the CKonf plugins ("PackageId/Version", see <see cref="PluginsResult.Packages"/>).</param>
    /// <param name="localAssemblies">The assembly names of the local code (the App projects and the local projects that they reference).</param>
    /// <param name="workerFolder">The folder of the worker project (one per AppContext).</param>
    /// <param name="analyzer">How the worker project references the analyzer.</param>
    /// <param name="running">The running worker of the AppContext, if any: it is returned or stopped.</param>
    /// <param name="onStep">Optional callback of the steps (<see cref="CatalogWorkerStep.Building"/>, <see cref="CatalogWorkerStep.Loading"/>).</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The server (<paramref name="running"/> when it is up to date) or null on error.</returns>
    public static async Task<LocalWorkerServer?> StartLocalServerAsync( IActivityMonitor monitor,
                                                                       CatalogSource source,
                                                                       string solutionFolder,
                                                                       IReadOnlyList<string> projects,
                                                                       IReadOnlyList<string> pluginPackages,
                                                                       IReadOnlyList<string> localAssemblies,
                                                                       string workerFolder,
                                                                       AnalyzerReference analyzer,
                                                                       LocalWorkerServer? running = null,
                                                                       Action<CatalogWorkerStep>? onStep = null,
                                                                       CancellationToken cancel = default )
    {
        using( monitor.OpenInfo( $"Starting the worker of the local code '{localAssemblies.Concatenate( "', '" )}' in '{workerFolder}'." ) )
        {
            workerFolder = Path.GetFullPath( workerFolder );
            Directory.CreateDirectory( workerFolder );
            // A running worker locks its outputs, not its project.
            WriteLocalProject( workerFolder, source, solutionFolder, projects, pluginPackages, analyzer );
            var stamp = ComputeStamp( workerFolder, "LocalWorker.csproj" );
            if( running != null )
            {
                if( running.IsUpToDate( stamp, projects, localAssemblies ) )
                {
                    monitor.Info( "The local code and the worker project didn't change: the running worker is kept." );
                    return running;
                }
                monitor.Info( "The local code or the worker project changed: the running worker is stopped." );
                await running.DisposeAsync().ConfigureAwait( false );
            }
            onStep?.Invoke( CatalogWorkerStep.Building );
            if( !await RunAsync( monitor,
                                 workerFolder,
                                 "dotnet",
                                 ["build", "-c", "Debug", "-nologo", "-v:q", "-p:CKAppBuilderRunAfterBuild=false"],
                                 cancel ).ConfigureAwait( false ) )
            {
                monitor.Error( "The worker project of the local code failed to build." );
                return null;
            }
            var bin = Path.Combine( workerFolder, "bin", "Debug", "net10.0" );
            var mvids = localAssemblies.Distinct( StringComparer.OrdinalIgnoreCase )
                                       .ToDictionary( n => n, n => ReadMvid( Path.Combine( bin, n + ".dll" ) ), StringComparer.OrdinalIgnoreCase );
            onStep?.Invoke( CatalogWorkerStep.Loading );
            var server = CatalogWorkerServer.Start( monitor,
                                                    workerFolder,
                                                    Path.Combine( bin, OperatingSystem.IsWindows() ? "LocalWorker.exe" : "LocalWorker" ),
                                                    [Arguments.Serve, Arguments.Assets, GetAssetsPath( workerFolder )] );
            if( server == null ) return null;
            if( !await server.WaitReadyAsync( monitor, cancel ).ConfigureAwait( false ) )
            {
                await server.DisposeAsync().ConfigureAwait( false );
                return null;
            }
            return new LocalWorkerServer( server, workerFolder, stamp, mvids, pluginPackages.Count > 0 );
        }
    }

    // The module version identifier of an assembly file (read from its metadata), null when it can't be read.
    internal static Guid? ReadMvid( string path )
    {
        try
        {
            using var pe = new PEReader( File.OpenRead( path ) );
            var md = pe.GetMetadataReader();
            return md.GetGuid( md.GetModuleDefinition().Mvid );
        }
        catch( Exception )
        {
            return null;
        }
    }

    /// <summary>
    /// Writes the worker project of the local code of an AppContext: its csproj (that references the projects, the
    /// packages of the plugins and the analyzer), its program, its nuget.config (the package sources of the solution and
    /// the feeds of the source) and empty Directory.Build.props/.targets.
    /// </summary>
    /// <param name="folder">The worker folder.</param>
    /// <param name="source">The source (for its feeds).</param>
    /// <param name="solutionFolder">The folder of the solution (for its package sources).</param>
    /// <param name="projects">The project files to reference (the Builder of the AppContext, or its App projects).</param>
    /// <param name="pluginPackages">The packages of the CKonf plugins ("PackageId/Version").</param>
    /// <param name="analyzer">How the analyzer is referenced.</param>
    public static void WriteLocalProject( string folder,
                                          CatalogSource source,
                                          string solutionFolder,
                                          IReadOnlyList<string> projects,
                                          IReadOnlyList<string> pluginPackages,
                                          AnalyzerReference analyzer )
    {
        var p = new StringBuilder();
        p.AppendLine( """
            <Project Sdk="Microsoft.NET.Sdk">
              <!-- Generated by CK.Configurator.Catalog: the worker of the local code of an AppContext. -->
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <AssemblyName>LocalWorker</AssemblyName>
                <Nullable>enable</Nullable>
                <ImplicitUsings>disable</ImplicitUsings>
                <WarningsNotAsErrors>NU1605;NU1608</WarningsNotAsErrors>
                <NoWarn>$(NoWarn);NU1603;NU1605;NU1608;NU1701</NoWarn>
                <CopyDocumentationFilesFromPackages>true</CopyDocumentationFilesFromPackages>
                <!-- The App builder (CK.AppBuilder, through the Builder) runs after its build: never this worker. -->
                <CKAppBuilderRunAfterBuild>false</CKAppBuilderRunAfterBuild>
              </PropertyGroup>
              <ItemGroup>
            """ );
        foreach( var project in projects )
        {
            p.AppendLine( $"""    <ProjectReference Include="{SecurityElement.Escape( Path.GetFullPath( project ) )}" />""" );
        }
        foreach( var package in pluginPackages )
        {
            // The plugins at the versions of the profile: the runtime assemblies only.
            int i = package.IndexOf( '/' );
            if( i <= 0 ) continue;
            p.AppendLine( $"""    <PackageReference Include="{SecurityElement.Escape( package[..i] )}" Version="[{SecurityElement.Escape( package[(i + 1)..] )}]" ExcludeAssets="build;buildTransitive;analyzers" />""" );
        }
        AppendAnalyzer( p, analyzer );
        p.AppendLine( """  </ItemGroup>""" );
        if( analyzer.ProjectPath != null )
        {
            // This worker is built in Debug (the Apps') and the SDK makes the project references of the referenced projects
            // direct references of it: the projects of the analyzer would be built in Debug too, in their own bin folder (a
            // test run between the build and the pack of the repository replaced its Debug outputs). After the SDK adds them,
            // they are built in Release, as the analyzer.
            p.AppendLine( """
                  <Target Name="CKAnalyzerProjectsInRelease" AfterTargets="IncludeTransitiveProjectReferences">
                    <ItemGroup>
                """ );
            foreach( var project in GetProjectClosure( analyzer.ProjectPath ) )
            {
                p.AppendLine( $"""
                          <ProjectReference Condition="'%(FullPath)' == '{SecurityElement.Escape( project )}'">
                            <SetConfiguration>Configuration=Release</SetConfiguration>
                          </ProjectReference>
                    """ );
            }
            p.AppendLine( """
                    </ItemGroup>
                  </Target>
                """ );
        }
        p.AppendLine( "</Project>" );
        WriteIfChanged( Path.Combine( folder, "LocalWorker.csproj" ), p.ToString() );
        WriteProgram( folder );
        // The sources of the solution first: its packages are restored as its Builders restore them.
        var sources = ReadSolutionSources( solutionFolder );
        foreach( var f in source.Feeds )
        {
            if( sources.Any( s => s.Url.Equals( f.Url, StringComparison.OrdinalIgnoreCase ) ) ) continue;
            var name = sources.Any( s => s.Name.Equals( f.Name, StringComparison.OrdinalIgnoreCase ) ) ? $"Profile-{f.Name}" : f.Name;
            sources.Add( (name, f.Url) );
        }
        WriteNuGetConfig( folder, sources, source.Feeds.Where( f => sources.Any( s => s.Name == f.Name ) ) );
    }

    /// <summary>
    /// Reads the package sources of a solution: the ones of the nuget.config files of its folder and of its parent folders,
    /// the nearest first, up to a <c>&lt;clear /&gt;</c>. A local source is made absolute (it is relative to its file).
    /// </summary>
    /// <param name="solutionFolder">The folder of the solution.</param>
    /// <returns>The sources (their key and their URL or path).</returns>
    public static List<(string Name, string Url)> ReadSolutionSources( string solutionFolder )
    {
        var result = new List<(string Name, string Url)>();
        for( var d = new DirectoryInfo( Path.GetFullPath( solutionFolder ) ); d != null; d = d.Parent )
        {
            var file = d.Exists
                        ? d.EnumerateFiles().FirstOrDefault( f => f.Name.Equals( "nuget.config", StringComparison.OrdinalIgnoreCase ) )
                        : null;
            if( file == null ) continue;
            System.Xml.Linq.XElement? sources;
            try
            {
                sources = System.Xml.Linq.XDocument.Load( file.FullName ).Root?.Element( "packageSources" );
            }
            catch( XmlException )
            {
                continue;
            }
            if( sources == null ) continue;
            bool cleared = false;
            var level = new List<(string, string)>();
            foreach( var e in sources.Elements() )
            {
                if( e.Name.LocalName == "clear" )
                {
                    cleared = true;
                    level.Clear();
                }
                else if( e.Name.LocalName == "add"
                         && (string?)e.Attribute( "key" ) is string key
                         && (string?)e.Attribute( "value" ) is string value
                         && !result.Any( r => r.Name.Equals( key, StringComparison.OrdinalIgnoreCase ) ) )
                {
                    if( !value.Contains( "://", StringComparison.Ordinal ) && !Path.IsPathRooted( value ) )
                    {
                        value = Path.GetFullPath( Path.Combine( d.FullName, value ) );
                    }
                    level.Add( (key, value) );
                }
            }
            result.AddRange( level );
            if( cleared ) break;
        }
        return result;
    }

    /// <summary>
    /// Gets whether a package is the analyzer itself, or the reader of the configuration models that it runs
    /// (CK.ConfigurationReader). The worker brings its own code: a profile that contains them must not pin another
    /// version (the worker would run the analysis of that version, in its format, or miss the API that it calls), so
    /// these packages are not referenced and the worker analyzes its own assemblies for them. The reader runs on the
    /// CK.Abstractions of the profile: what an older one may not have is read by its name.
    /// </summary>
    /// <param name="packageId">The package identifier.</param>
    /// <returns>True for the analyzer packages.</returns>
    public static bool IsAnalyzerPackage( string packageId ) => packageId == "CK.Configurator.Catalog"
                                                                || packageId == "CK.Configurator.Catalog.Worker"
                                                                || packageId == "CK.ConfigurationReader";

    static string GetExecutablePath( string workerFolder ) => Path.Combine( workerFolder,
                                                                            "bin",
                                                                            "Release",
                                                                            "net10.0",
                                                                            OperatingSystem.IsWindows() ? "CatalogWorker.exe" : "CatalogWorker" );

    static string GetAssetsPath( string workerFolder ) => Path.Combine( workerFolder, "obj", "project.assets.json" );

    /// <summary>
    /// Writes the worker project: its csproj, its program, its nuget.config (the feeds of the source) and empty
    /// Directory.Build.props/.targets (nothing above the folder is imported).
    /// </summary>
    /// <param name="folder">The worker folder.</param>
    /// <param name="source">The source (for its feeds).</param>
    /// <param name="packages">The packages to reference.</param>
    /// <param name="analyzer">How the analyzer is referenced.</param>
    public static void WriteProject( string folder,
                                     CatalogSource source,
                                     IEnumerable<(string Id, string Version)> packages,
                                     AnalyzerReference analyzer )
    {
        var p = new StringBuilder();
        p.AppendLine( """
            <Project Sdk="Microsoft.NET.Sdk">
              <!-- Generated by CK.Configurator.Catalog: the worker of a catalog source. -->
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <AssemblyName>CatalogWorker</AssemblyName>
                <Nullable>enable</Nullable>
                <ImplicitUsings>disable</ImplicitUsings>
                <!-- The packages of a profile are coherent, not necessarily without downgrade warnings. -->
                <WarningsNotAsErrors>NU1605;NU1608</WarningsNotAsErrors>
                <NoWarn>$(NoWarn);NU1603;NU1605;NU1608;NU1701</NoWarn>
                <!-- The Xml documentation files of the packages are next to their assemblies: the analyzer reads them. -->
                <CopyDocumentationFilesFromPackages>true</CopyDocumentationFilesFromPackages>
              </PropertyGroup>
              <ItemGroup>
            """ );
        foreach( var (id, version) in packages )
        {
            if( IsAnalyzerPackage( id ) ) continue;
            // Only the runtime assemblies matter: the build files of a package (an App host, an App builder...) would
            // act on the worker project.
            p.AppendLine( $"""    <PackageReference Include="{SecurityElement.Escape( id )}" Version="[{SecurityElement.Escape( version )}]" ExcludeAssets="build;buildTransitive;analyzers" />""" );
        }
        AppendAnalyzer( p, analyzer );
        p.AppendLine( """
              </ItemGroup>
            </Project>
            """ );
        WriteIfChanged( Path.Combine( folder, "CatalogWorker.csproj" ), p.ToString() );
        WriteProgram( folder );
        WriteNuGetConfig( folder, source.Feeds.Select( f => (f.Name, f.Url) ), source.Feeds );
    }

    // The analyzer as a project is built in Release whatever the configuration of the worker (the local code worker is
    // built in Debug): a worker never rewrites the Debug output of the analyzer project, the one of its own build (a test
    // run between the build and the pack of the repository removed its documentation file: the pack failed).
    // A project and the projects that it references, directly or not (their full paths, the project first).
    internal static List<string> GetProjectClosure( string projectPath )
    {
        var closure = new List<string>();
        var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        Collect( Path.GetFullPath( projectPath ) );
        return closure;

        void Collect( string path )
        {
            if( !visited.Add( path ) || !File.Exists( path ) ) return;
            closure.Add( path );
            var doc = new XmlDocument();
            doc.Load( path );
            var folder = Path.GetDirectoryName( path )!;
            foreach( XmlElement r in doc.GetElementsByTagName( "ProjectReference" ) )
            {
                var include = r.GetAttribute( "Include" );
                // Project files separate their paths with '\' on every platform.
                if( include.Length > 0 ) Collect( Path.GetFullPath( Path.Combine( folder, include.Replace( '\\', Path.DirectorySeparatorChar ) ) ) );
            }
        }
    }

    // The analyzer as a project also pins the analyzer packages that its projects reference (CK.ConfigurationReader) at
    // their versions: the packages of a profile depend on its own versions, and a local build of an exploratory branch
    // ("0.1.1-0.configurator.0.ci.7") sorts below the CI build of the stable line ("0.1.1--ci.1"): NuGet would resolve the
    // profile's one, which misses the API that the analyzer calls. A direct reference wins (NU1605 is not an error). The
    // analyzer as a package sorts with the profiles: its dependencies are enough (the newer reader is resolved).
    static void AppendAnalyzer( StringBuilder p, AnalyzerReference analyzer )
    {
        if( analyzer.ProjectPath == null )
        {
            p.AppendLine( $"""    <PackageReference Include="CK.Configurator.Catalog.Worker" Version="{SecurityElement.Escape( analyzer.PackageVersion )}" />""" );
            return;
        }
        p.AppendLine( $"""    <ProjectReference Include="{SecurityElement.Escape( analyzer.ProjectPath )}" SetConfiguration="Configuration=Release" />""" );
        var pinned = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        foreach( var project in GetProjectClosure( analyzer.ProjectPath ) )
        {
            var doc = new XmlDocument();
            doc.Load( project );
            foreach( XmlElement r in doc.GetElementsByTagName( "PackageReference" ) )
            {
                var id = r.GetAttribute( "Include" );
                var version = r.GetAttribute( "Version" );
                if( IsAnalyzerPackage( id ) && version.Length > 0 && pinned.Add( id ) )
                {
                    p.AppendLine( $"""    <PackageReference Include="{SecurityElement.Escape( id )}" Version="[{SecurityElement.Escape( version )}]" ExcludeAssets="build;buildTransitive;analyzers" />""" );
                }
            }
        }
    }

    static void WriteProgram( string folder )
    {
        WriteIfChanged( Path.Combine( folder, "Program.cs" ),
                        """
                        // Generated by CK.Configurator.Catalog.
                        return CK.Configurator.Catalog.Worker.WorkerProgram.Run( args );

                        """ );
        WriteIfChanged( Path.Combine( folder, "Directory.Build.props" ), "<Project />" );
        WriteIfChanged( Path.Combine( folder, "Directory.Build.targets" ), "<Project />" );
    }

    static void WriteNuGetConfig( string folder, IEnumerable<(string Name, string Url)> sources, IEnumerable<CK.Packaging.Abstractions.PublishedFeed> feeds )
    {
        var n = new StringBuilder();
        n.AppendLine( """
            <configuration>
              <packageSources>
                <clear />
            """ );
        foreach( var (name, url) in sources )
        {
            n.AppendLine( $"""    <add key="{SecurityElement.Escape( name )}" value="{SecurityElement.Escape( url )}" />""" );
        }
        n.AppendLine( "  </packageSources>" );
        // NuGet merges the nuget.config files of the parent folders (and the user's one): a package source mapping
        // defined there would ignore the feeds of the source. The worker is isolated from them.
        n.AppendLine( """
              <packageSourceMapping>
                <clear />
              </packageSourceMapping>
            """ );
        // The public read credentials are not secrets (a GitHub public feed requires an authentication).
        var publicRead = feeds.Where( f => f.PublicReadUserName != null ).ToList();
        if( publicRead.Count > 0 )
        {
            n.AppendLine( "  <packageSourceCredentials>" );
            foreach( var f in publicRead )
            {
                n.AppendLine( $"""    <{XmlConvert.EncodeLocalName( f.Name )}>""" );
                n.AppendLine( $"""      <add key="Username" value="{SecurityElement.Escape( f.PublicReadUserName )}" />""" );
                n.AppendLine( $"""      <add key="ClearTextPassword" value="{SecurityElement.Escape( f.PublicReadPassword )}" />""" );
                n.AppendLine( $"""    </{XmlConvert.EncodeLocalName( f.Name )}>""" );
            }
            n.AppendLine( "  </packageSourceCredentials>" );
        }
        n.AppendLine( "</configuration>" );
        WriteIfChanged( Path.Combine( folder, "nuget.config" ), n.ToString() );
    }

    static void WriteIfChanged( string path, string content )
    {
        if( !File.Exists( path ) || File.ReadAllText( path ) != content ) File.WriteAllText( path, content );
    }

    static async Task<bool> RunAsync( IActivityMonitor monitor, string workingDirectory, string fileName, string[] args, CancellationToken cancel )
        => await RunProcessAsync( monitor, workingDirectory, fileName, args, cancel ).ConfigureAwait( false ) == 0;

    // Runs a process: its exit code (its output is logged, as an error when the code is not 0).
    static async Task<int> RunProcessAsync( IActivityMonitor monitor, string workingDirectory, string fileName, string[] args, CancellationToken cancel )
    {
        using( monitor.OpenInfo( $"{fileName} {args.Concatenate( " " )}" ) )
        {
            var info = new ProcessStartInfo( fileName, args )
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            // The worker project must not inherit the MSBuild environment of a calling build or test.
            info.Environment.Remove( "MSBuildSDKsPath" );
            info.Environment.Remove( "MSBuildExtensionsPath" );
            info.Environment.Remove( "MSBUILD_EXE_PATH" );
            // A build node kept alive for reuse inherits the redirected output: waiting for its end would wait for the
            // node to exit (about 15 minutes).
            info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
            using var process = new Process { StartInfo = info };
            var output = new StringBuilder();
            var gate = new Lock();
            process.OutputDataReceived += ( _, e ) => { if( e.Data != null ) lock( gate ) output.AppendLine( e.Data ); };
            process.ErrorDataReceived += ( _, e ) => { if( e.Data != null ) lock( gate ) output.AppendLine( e.Data ); };
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            try
            {
                await process.WaitForExitAsync( cancel ).ConfigureAwait( false );
            }
            catch( OperationCanceledException )
            {
                // A canceled build must not keep the files of its projects (a solution) busy.
                try { process.Kill( entireProcessTree: true ); } catch( InvalidOperationException ) { }
                throw;
            }
            process.WaitForExit();
            var text = output.ToString();
            if( process.ExitCode != 0 )
            {
                monitor.Error( $"Exit code {process.ExitCode}:{Environment.NewLine}{text}" );
                return process.ExitCode;
            }
            if( text.Length > 0 ) monitor.Trace( text );
            return 0;
        }
    }
}

/// <summary>
/// How the worker project references the analyzer (CK.Configurator.Catalog.Worker): by its package (the regular
/// case) or by its project (the tests and the development of the analyzer).
/// </summary>
public sealed class AnalyzerReference
{
    AnalyzerReference( string? packageVersion, string? projectPath )
    {
        PackageVersion = packageVersion;
        ProjectPath = projectPath;
    }

    /// <summary>
    /// References the CK.Configurator.Catalog.Worker package.
    /// </summary>
    /// <param name="version">The package version.</param>
    /// <returns>The reference.</returns>
    public static AnalyzerReference FromPackage( string version )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace( version );
        return new AnalyzerReference( version, null );
    }

    /// <summary>
    /// References the CK.Configurator.Catalog.Worker project.
    /// </summary>
    /// <param name="projectPath">The path of the csproj.</param>
    /// <returns>The reference.</returns>
    public static AnalyzerReference FromProject( string projectPath )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace( projectPath );
        return new AnalyzerReference( null, Path.GetFullPath( projectPath ) );
    }

    /// <summary>
    /// Gets the package version (null when <see cref="ProjectPath"/> is set).
    /// </summary>
    public string? PackageVersion { get; }

    /// <summary>
    /// Gets the project path (null when <see cref="PackageVersion"/> is set).
    /// </summary>
    public string? ProjectPath { get; }
}
