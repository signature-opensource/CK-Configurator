using CK.Core;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace CK.Configurator.Catalog;

/// <summary>
/// A worker running as a server (see <see cref="CatalogWorker.StartServerAsync"/>): the packages of its source are
/// loaded once, the requests run the rules on their real types. The requests are sent one at a time (a request is a
/// line on the standard input of the worker, its response a line on its standard output); the logs of the worker are
/// its standard error, relayed to the monitor of the request that is running.
/// <para>
/// This channel is internal to the configurator's backend: it is never exposed.
/// </para>
/// </summary>
public sealed class CatalogWorkerServer : IAsyncDisposable
{
    readonly Process _process;
    readonly SemaphoreSlim _gate;
    readonly ConcurrentQueue<string> _logs;
    readonly TaskCompletionSource<bool> _ready;
    int _nextId;
    volatile bool _disposed;

    CatalogWorkerServer( Process process )
    {
        _process = process;
        _gate = new SemaphoreSlim( 1, 1 );
        _logs = new ConcurrentQueue<string>();
        _ready = new TaskCompletionSource<bool>( TaskCreationOptions.RunContinuationsAsynchronously );
    }

    internal static CatalogWorkerServer? Start( IActivityMonitor monitor, string workingDirectory, string fileName, string[] args )
    {
        var info = new ProcessStartInfo( fileName, args )
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        try
        {
            process.Start();
        }
        catch( Exception ex )
        {
            monitor.Error( $"Unable to start the worker '{fileName}'.", ex );
            process.Dispose();
            return null;
        }
        var server = new CatalogWorkerServer( process );
        process.ErrorDataReceived += ( _, e ) =>
        {
            if( e.Data != null )
            {
                server._logs.Enqueue( e.Data );
                // The worker logs "Ready." once its packages are loaded (WorkerServer.Run).
                if( e.Data.TrimEnd().EndsWith( "] Ready.", StringComparison.Ordinal ) ) server._ready.TrySetResult( true );
            }
        };
        process.Exited += ( _, _ ) => server._ready.TrySetResult( false );
        process.BeginErrorReadLine();
        // Exited is not raised for a process that exited before it was subscribed.
        if( process.HasExited ) server._ready.TrySetResult( false );
        monitor.Info( $"Worker server started (process {process.Id})." );
        return server;
    }

    /// <summary>
    /// Waits for the worker to be ready: it has loaded its packages (the first launch after a build is the slow one, see
    /// CK.Configurator.Catalog.Worker's PreOpenAssemblies). Its logs are relayed to the monitor.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>True when the worker is ready, false when it has exited.</returns>
    public async Task<bool> WaitReadyAsync( IActivityMonitor monitor, CancellationToken cancel = default )
    {
        var ready = await _ready.Task.WaitAsync( cancel ).ConfigureAwait( false );
        if( !ready )
        {
            monitor.Error( $"The worker has exited before being ready (code {_process.ExitCode})." );
        }
        RelayLogs( monitor );
        return ready;
    }

    /// <summary>
    /// Gets whether the worker process is running (false once the server is disposed).
    /// </summary>
    public bool IsRunning => !_disposed && !_process.HasExited;

    /// <summary>
    /// Sends a request and waits for its response.
    /// </summary>
    /// <param name="monitor">The monitor to use (it receives the logs of the worker).</param>
    /// <param name="request">The request (its <see cref="WorkerRequest.Id"/> is set by this method).</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The response or null if the worker failed (it has exited or answered something unreadable).</returns>
    public async Task<WorkerResponse?> SendAsync( IActivityMonitor monitor, WorkerRequest request, CancellationToken cancel = default )
    {
        await _gate.WaitAsync( cancel ).ConfigureAwait( false );
        try
        {
            if( _disposed )
            {
                monitor.Error( "The worker has been stopped." );
                return null;
            }
            if( _process.HasExited )
            {
                monitor.Error( $"The worker has exited (code {_process.ExitCode})." );
                RelayLogs( monitor );
                return null;
            }
            var id = ++_nextId;
            var line = WorkerProtocol.Write( new WorkerRequest
            {
                Id = id,
                Closure = request.Closure,
                AppSet = request.AppSet,
                PublicTypes = request.PublicTypes,
                Plugins = request.Plugins,
                Analyze = request.Analyze,
                Local = request.Local,
                HandlerSources = request.HandlerSources
            } );
            await _process.StandardInput.WriteLineAsync( line.AsMemory(), cancel ).ConfigureAwait( false );
            await _process.StandardInput.FlushAsync( cancel ).ConfigureAwait( false );
            var answer = await _process.StandardOutput.ReadLineAsync( cancel ).ConfigureAwait( false );
            RelayLogs( monitor );
            if( answer == null )
            {
                monitor.Error( "The worker closed its output." );
                return null;
            }
            var response = WorkerProtocol.ReadResponse( answer );
            if( response.Id != id )
            {
                monitor.Error( $"The worker answered request {response.Id} instead of {id}." );
                return null;
            }
            foreach( var e in response.Errors ) monitor.Error( e );
            return response;
        }
        catch( Exception ex ) when( ex is not OperationCanceledException )
        {
            monitor.Error( "The worker failed.", ex );
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Computes the packages that a ResourceSpace keeps (see <see cref="ClosureRequest"/>).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="roots">The full names of the root packages.</param>
    /// <param name="packages">The NuGet packages whose resource groups are the candidates.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The full names of the kept packages or null on error.</returns>
    public async Task<IReadOnlyList<string>?> GetClosureAsync( IActivityMonitor monitor,
                                                              IReadOnlyList<string> roots,
                                                              IReadOnlyList<string> packages,
                                                              CancellationToken cancel = default )
    {
        var r = await SendAsync( monitor, new WorkerRequest { Closure = new ClosureRequest { Roots = roots, Packages = packages } }, cancel )
                        .ConfigureAwait( false );
        return r == null || r.Errors.Count > 0 ? null : r.Closure?.Kept ?? [];
    }

    /// <summary>
    /// Computes the set of an App (see <see cref="AppSetRequest"/>).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The result or null on error.</returns>
    public async Task<AppSetResult?> GetAppSetAsync( IActivityMonitor monitor, AppSetRequest request, CancellationToken cancel = default )
    {
        var r = await SendAsync( monitor, new WorkerRequest { AppSet = request }, cancel ).ConfigureAwait( false );
        return r == null || r.Errors.Count > 0 ? null : r.AppSet;
    }

    /// <summary>
    /// Lists the public types of the assemblies of packages (see <see cref="PublicTypesRequest"/>).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="packages">The package identifiers.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The assembly qualified names or null on error.</returns>
    public async Task<IReadOnlyList<string>?> GetPublicTypesAsync( IActivityMonitor monitor, IReadOnlyList<string> packages, CancellationToken cancel = default )
    {
        var r = await SendAsync( monitor, new WorkerRequest { PublicTypes = new PublicTypesRequest { Packages = packages } }, cancel ).ConfigureAwait( false );
        return r == null || r.Errors.Count > 0 ? null : r.PublicTypes?.Types ?? [];
    }

    /// <summary>
    /// Gets the CKonf plugins of the profile (see <see cref="PluginsRequest"/>).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The result or null on error.</returns>
    public async Task<PluginsResult?> GetPluginsAsync( IActivityMonitor monitor, CancellationToken cancel = default )
    {
        var r = await SendAsync( monitor, new WorkerRequest { Plugins = new PluginsRequest() }, cancel ).ConfigureAwait( false );
        return r == null || r.Errors.Count > 0 ? null : r.Plugins;
    }

    /// <summary>
    /// Analyzes the sections of an App with the CKonf plugins of the profile (see <see cref="AnalyzeRequest"/>).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The result or null on error.</returns>
    public async Task<AnalyzeResult?> AnalyzeAsync( IActivityMonitor monitor, AnalyzeRequest request, CancellationToken cancel = default )
    {
        var r = await SendAsync( monitor, new WorkerRequest { Analyze = request }, cancel ).ConfigureAwait( false );
        return r == null || r.Errors.Count > 0 ? null : r.Analyze;
    }

    /// <summary>
    /// Finds the source files of handler methods (see <see cref="HandlerSourcesRequest"/>).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The sources that are found or null on error.</returns>
    public async Task<HandlerSourcesResult?> GetHandlerSourcesAsync( IActivityMonitor monitor, HandlerSourcesRequest request, CancellationToken cancel = default )
    {
        var r = await SendAsync( monitor, new WorkerRequest { HandlerSources = request }, cancel ).ConfigureAwait( false );
        return r == null || r.Errors.Count > 0 ? null : r.HandlerSources;
    }

    void RelayLogs( IActivityMonitor monitor )
    {
        while( _logs.TryDequeue( out var l ) ) monitor.Trace( l );
    }

    /// <summary>
    /// Analyzes the local code of an AppContext in the worker of its local code (see <see cref="LocalRequest"/>).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="assemblies">The assembly names of the local code.</param>
    /// <param name="output">The file to write.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The analysis or null on error.</returns>
    public async Task<LocalCodeAnalysis?> AnalyzeLocalAsync( IActivityMonitor monitor,
                                                             IReadOnlyList<string> assemblies,
                                                             string output,
                                                             CancellationToken cancel = default )
    {
        System.IO.File.Delete( output );
        var r = await SendAsync( monitor, new WorkerRequest { Local = new LocalRequest { Assemblies = assemblies, Output = output } }, cancel ).ConfigureAwait( false );
        if( r?.Local == null || !System.IO.File.Exists( output ) ) return null;
        return CatalogJson.ReadLocal( await System.IO.File.ReadAllBytesAsync( output, cancel ).ConfigureAwait( false ) );
    }

    /// <summary>
    /// Closes the standard input of the worker (it exits) and waits for it (5 seconds before killing it).
    /// </summary>
    /// <returns>The awaitable.</returns>
    public async ValueTask DisposeAsync()
    {
        // A request in progress ends first (its response is read): the worker answers it before it reads the end of its input.
        if( _disposed ) return;
        _disposed = true;
        bool entered = await _gate.WaitAsync( TimeSpan.FromSeconds( 30 ) ).ConfigureAwait( false );
        try
        {
            if( !_process.HasExited )
            {
                _process.StandardInput.Close();
                using var timeout = new CancellationTokenSource( TimeSpan.FromSeconds( 5 ) );
                try
                {
                    await _process.WaitForExitAsync( timeout.Token ).ConfigureAwait( false );
                }
                catch( OperationCanceledException )
                {
                    _process.Kill( entireProcessTree: true );
                }
            }
        }
        finally
        {
            _process.Dispose();
            // The gate is released, never disposed: the requests that wait for it see that the worker is stopped.
            if( entered ) _gate.Release();
        }
    }
}
