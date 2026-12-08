using CK.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CK.Configurator;

/// <summary>
/// The check of the saved configuration of a solution by its Builders (the third layer of the validation): the Builder
/// of each of its "AppContexts" ("{RootPath}/{Name}.Builder") is built, then run with <c>--check &lt;file&gt;</c> (CK.AppBuilder's <c>CKomposableAppBuilder.CheckArgument</c>:
/// the run stops before the engine). Two builders at a time; a new check cancels the running one. Their builds (the
/// restore, the build, the work after it: the build of the local code) are one at a time: the Builders of a solution share
/// projects (a library of the solution, its App projects), and two builds of a project write the same files.
/// <para>
/// A builder runs after its build (CK.AppBuilder.targets): it is built with <c>CKAppBuilderRunAfterBuild=false</c>, and
/// only once it is restored and its CK.AppBuilder package has the check (its <c>CheckArgument</c> is in the metadata of
/// the assembly of the package): an older one would run the whole build (the generated code, a database setup).
/// </para>
/// </summary>
sealed class SolutionCheckRunner
{
    const string _checkArgument = "--check";
    const int _maxParallel = 2;

    readonly object _lock = new();
    CancellationTokenSource? _cts;
    int _generation;
    string _status = "None";
    IReadOnlyList<BuilderCheck> _results = [];
    Task _running = Task.CompletedTask;

    /// <summary>
    /// The result of the check of an AppContext by its Builder.
    /// </summary>
    /// <param name="AppContext">The name of the AppContext.</param>
    /// <param name="Entries">The warnings and the errors of its run.</param>
    /// <param name="Failure">Why it couldn't be checked (no result), or null.</param>
    public sealed record BuilderCheck( string AppContext, IReadOnlyList<(string Level, string Text)> Entries, string? Failure )
    {
        public bool HasErrors => Failure != null || Entries.Any( e => e.Level is "Error" or "Fatal" );
    }

    /// <summary>
    /// Gets the status ("None", "Running", "Succeeded" or "Failed") and the results of the last check.
    /// </summary>
    public (string Status, IReadOnlyList<BuilderCheck> Results) Get()
    {
        lock( _lock ) return (_status, _results);
    }

    /// <summary>
    /// Forgets the check (a solution is closed or opened).
    /// </summary>
    public void Reset()
    {
        lock( _lock )
        {
            _cts?.Cancel();
            _cts = null;
            ++_generation;
            _status = "None";
            _results = [];
        }
    }

    /// <summary>
    /// Forgets the check and waits for the end of the running one (its processes are killed): the folders of its
    /// projects can be deleted.
    /// </summary>
    public void Stop()
    {
        Task running;
        lock( _lock ) running = _running;
        Reset();
        try { running.Wait( TimeSpan.FromSeconds( 30 ) ); } catch( AggregateException ) { }
    }

    /// <summary>
    /// Starts the check of the AppContexts of a solution by their Builders (the running one is canceled).
    /// </summary>
    /// <param name="folder">The folder of the solution.</param>
    /// <param name="builders">The AppContexts and the paths of their Builder ("Front/Front.Builder").</param>
    /// <param name="afterBuild">
    /// Optional work to do after the build of the Builder of an AppContext succeeded, when its projects are fresh (the
    /// analysis of its local code): its failure is its own business, the check goes on.
    /// </param>
    public void Start( string folder,
                       IReadOnlyList<(string AppContext, string Builder)> builders,
                       Func<IActivityMonitor, string, CancellationToken, Task>? afterBuild = null )
    {
        Start( folder, builders, ( monitor, appContext, builder, builds, cancel ) => CheckBuilderAsync( monitor, folder, appContext, builder, afterBuild, builds, cancel ) );
    }

    // Starts the check with the check of a Builder (the tests use another one). Its gate of the builds is the run's one:
    // the builds of the Builders are one at a time.
    internal void Start( string folder,
                         IReadOnlyList<(string AppContext, string Builder)> builders,
                         Func<IActivityMonitor, string, string, SemaphoreSlim, CancellationToken, Task<BuilderCheck>> checkBuilder )
    {
        CancellationTokenSource cts;
        int generation;
        lock( _lock )
        {
            _cts?.Cancel();
            _cts = cts = new CancellationTokenSource();
            generation = ++_generation;
            _status = builders.Count == 0 ? "Succeeded" : "Running";
            _results = [];
        }
        if( builders.Count > 0 )
        {
            var running = RunAsync( folder, builders, checkBuilder, generation, cts.Token );
            lock( _lock ) _running = running;
        }
    }

    async Task RunAsync( string folder,
                         IReadOnlyList<(string AppContext, string Builder)> builders,
                         Func<IActivityMonitor, string, string, SemaphoreSlim, CancellationToken, Task<BuilderCheck>> checkBuilder,
                         int generation,
                         CancellationToken cancel )
    {
        var monitor = new ActivityMonitor( $"Checking the configuration of '{folder}'." );
        try
        {
            using var slots = new SemaphoreSlim( _maxParallel );
            using var builds = new SemaphoreSlim( 1 );
            var checks = await Task.WhenAll( builders.Select( async b =>
            {
                await slots.WaitAsync( cancel ).ConfigureAwait( false );
                // The Builders are checked in parallel: each one has its own monitor (a monitor is not thread safe).
                var builderMonitor = new ActivityMonitor( $"Checking the Builder of '{b.AppContext}' in '{folder}'." );
                try
                {
                    return await checkBuilder( builderMonitor, b.AppContext, b.Builder, builds, cancel ).ConfigureAwait( false );
                }
                catch( Exception ex ) when( ex is not OperationCanceledException )
                {
                    // Its failure is its own: the other Builders are checked.
                    builderMonitor.Error( ex );
                    return new BuilderCheck( b.AppContext, [], $"The check failed: {ex.Message}" );
                }
                finally
                {
                    builderMonitor.MonitorEnd();
                    slots.Release();
                }
            } ) ).ConfigureAwait( false );
            lock( _lock )
            {
                if( generation != _generation ) return;
                _results = checks;
                _status = checks.Any( c => c.HasErrors ) ? "Failed" : "Succeeded";
            }
        }
        catch( OperationCanceledException )
        {
            // A new check (or a close) replaced this one.
        }
        catch( Exception ex )
        {
            monitor.Error( ex );
            lock( _lock )
            {
                if( generation != _generation ) return;
                _results = [new BuilderCheck( "", [], $"The check failed: {ex.Message}" )];
                _status = "Failed";
            }
        }
        finally
        {
            monitor.MonitorEnd();
        }
    }

    static async Task<BuilderCheck> CheckBuilderAsync( IActivityMonitor monitor,
                                                       string folder,
                                                       string appContext,
                                                       string builder,
                                                       Func<IActivityMonitor, string, CancellationToken, Task>? afterBuild,
                                                       SemaphoreSlim builds,
                                                       CancellationToken cancel )
    {
        var projectFolder = Path.GetFullPath( Path.Combine( folder, builder ) );
        var project = Path.Combine( projectFolder, Path.GetFileName( builder.TrimEnd( '/' ) ) + ".csproj" );
        if( !File.Exists( project ) )
        {
            return new BuilderCheck( appContext, [], $"The project '{project}' doesn't exist." );
        }
        var output = new List<string>();
        await builds.WaitAsync( cancel ).ConfigureAwait( false );
        try
        {
            // A builder runs after its build (CK.AppBuilder.targets): the CK.AppBuilder that it references is checked
            // before it is built, from the restored package, so that an older one is neither built nor run.
            if( await RunAsync( monitor, ["restore", project, "--nologo", "-v", "q"], projectFolder, output, cancel ).ConfigureAwait( false ) != 0 )
            {
                return new BuilderCheck( appContext, [], $"The restore of the Builder failed: {Summarize( output )}" );
            }
            var support = FindAppBuilderSupport( projectFolder );
            if( support != null )
            {
                return new BuilderCheck( appContext, [], support );
            }
            output.Clear();
            if( await RunAsync( monitor, ["build", project, "-c", "Debug", "--nologo", "-v", "q", "-p:CKAppBuilderRunAfterBuild=false"], projectFolder, output, cancel ).ConfigureAwait( false ) != 0 )
            {
                return new BuilderCheck( appContext, [], $"The build of the Builder failed: {Summarize( output )}" );
            }
        }
        finally
        {
            builds.Release();
        }
        var resultFile = Path.Combine( Path.GetTempPath(), $"ck-configurator-check-{Guid.NewGuid():N}.json" );
        try
        {
            output.Clear();
            await RunAsync( monitor, ["run", "--no-build", "-c", "Debug", "--project", project, "--", _checkArgument, resultFile], projectFolder, output, cancel ).ConfigureAwait( false );
            if( !File.Exists( resultFile ) )
            {
                return new BuilderCheck( appContext, [], $"The Builder wrote no result: {Summarize( output )}" );
            }
            using var d = JsonDocument.Parse( File.ReadAllText( resultFile ) );
            var entries = d.RootElement.GetProperty( "Entries" ).EnumerateArray()
                           .Select( e => (e.GetProperty( "Level" ).GetString() ?? "Error", e.GetProperty( "Text" ).GetString() ?? "") )
                           .ToList();
            if( afterBuild != null )
            {
                // The work after the build builds too (the local code builds the App projects): one build at a time.
                await builds.WaitAsync( cancel ).ConfigureAwait( false );
                try
                {
                    await afterBuild( monitor, appContext, cancel ).ConfigureAwait( false );
                }
                catch( Exception ex ) when( ex is not OperationCanceledException )
                {
                    monitor.Error( $"After the build of the Builder of '{appContext}'.", ex );
                }
                finally
                {
                    builds.Release();
                }
            }
            return new BuilderCheck( appContext, entries, null );
        }
        finally
        {
            try { File.Delete( resultFile ); } catch( IOException ) { }
        }
    }

    // The errors of MSBuild, or the end of the output.
    static string Summarize( List<string> output )
    {
        var errors = output.Where( l => l.Contains( ": error " ) ).Distinct().Take( 10 ).ToList();
        return string.Join( Environment.NewLine, errors.Count > 0 ? errors : output.TakeLast( 15 ) );
    }

    // Null when the CK.AppBuilder package that the restored builder references has the check, otherwise why it can't be
    // checked. A project reference (the CK-AppBuilder repository itself) is its current source: it has it.
    internal static string? FindAppBuilderSupport( string projectFolder )
    {
        const string noCheck = "Its CK.AppBuilder can't check a configuration (it has no --check): a newer version is needed. The builder is not built nor run (a build runs it: the whole build).";
        var assets = Path.Combine( projectFolder, "obj", "project.assets.json" );
        if( !File.Exists( assets ) ) return $"'{assets}' doesn't exist: the builder is not restored.";
        using var d = JsonDocument.Parse( File.ReadAllText( assets ) );
        var root = d.RootElement;
        foreach( var library in root.GetProperty( "libraries" ).EnumerateObject() )
        {
            if( !library.Name.StartsWith( "CK.AppBuilder/", StringComparison.OrdinalIgnoreCase ) ) continue;
            var l = library.Value;
            if( l.TryGetProperty( "type", out var type ) && type.GetString() == "project" ) return null;
            var path = l.GetProperty( "path" ).GetString()!;
            var dll = l.GetProperty( "files" ).EnumerateArray()
                       .Select( f => f.GetString()! )
                       .Where( f => f.StartsWith( "lib/", StringComparison.Ordinal ) && f.EndsWith( "/CK.AppBuilder.dll", StringComparison.OrdinalIgnoreCase ) )
                       .OrderByDescending( f => f, StringComparer.Ordinal )
                       .FirstOrDefault();
            if( dll == null ) return noCheck;
            foreach( var folder in root.GetProperty( "packageFolders" ).EnumerateObject() )
            {
                var file = Path.Combine( folder.Name, path, dll );
                if( !File.Exists( file ) ) continue;
                // The check, and the build that doesn't run the builder.
                var targets = Path.Combine( folder.Name, path, "buildTransitive", "CK.AppBuilder.targets" );
                return HasCheck( file ) && File.Exists( targets ) && File.ReadAllText( targets ).Contains( "CKAppBuilderRunAfterBuild", StringComparison.Ordinal )
                        ? null
                        : noCheck;
            }
            return noCheck;
        }
        return "The builder doesn't reference CK.AppBuilder.";
    }

    // Whether the CK.AppBuilder assembly declares CKomposableAppBuilder.CheckArgument (read from its metadata: the
    // assembly is not loaded).
    internal static bool HasCheck( string assemblyPath )
    {
        try
        {
            using var stream = File.OpenRead( assemblyPath );
            using var pe = new PEReader( stream );
            var md = pe.GetMetadataReader();
            foreach( var h in md.TypeDefinitions )
            {
                var t = md.GetTypeDefinition( h );
                if( !md.StringComparer.Equals( t.Name, "CKomposableAppBuilder" ) || !md.StringComparer.Equals( t.Namespace, "CK.Setup" ) ) continue;
                return t.GetFields().Any( f => md.StringComparer.Equals( md.GetFieldDefinition( f ).Name, "CheckArgument" ) );
            }
            return false;
        }
        catch( Exception )
        {
            return false;
        }
    }

    static async Task<int> RunAsync( IActivityMonitor monitor, IEnumerable<string> arguments, string workingDirectory, List<string> output, CancellationToken cancel )
    {
        var info = new ProcessStartInfo( "dotnet" )
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach( var a in arguments ) info.ArgumentList.Add( a );
        // The builder's own console: no color codes in the captured output.
        info.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        // A build node kept alive for reuse inherits the redirected output: waiting for its end would wait for the node
        // to exit (about 15 minutes).
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        using var p = new Process { StartInfo = info };
        void OnLine( object sender, DataReceivedEventArgs e )
        {
            if( e.Data == null ) return;
            lock( output ) output.Add( e.Data );
        }
        p.OutputDataReceived += OnLine;
        p.ErrorDataReceived += OnLine;
        monitor.Info( $"dotnet {string.Join( ' ', info.ArgumentList )}" );
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        try
        {
            await p.WaitForExitAsync( cancel ).ConfigureAwait( false );
        }
        catch( OperationCanceledException )
        {
            try
            {
                p.Kill( entireProcessTree: true );
                // Its files are released when it has exited.
                p.WaitForExit( 10_000 );
            }
            catch( InvalidOperationException ) { }
            throw;
        }
        return p.ExitCode;
    }
}
