using Microsoft.AspNetCore.Http;
using System;
using System.Net;

namespace CK.LocalFileSystem;

/// <summary>
/// Tells whether an HTTP request comes from the machine of the backend: the rule of the incoming validator of the
/// <see cref="IO.LocalFileSystem.ICommandLocalCallerOnly"/> commands.
/// </summary>
public static class LocalCaller
{
    /// <summary>
    /// Gets whether a request comes from the machine of the backend:
    /// <list type="bullet">
    ///   <item>its remote address is a loopback address, its <c>Host</c> is a loopback name ("localhost" or a loopback
    ///   address): a page of another site whose name resolves to a loopback address (DNS rebinding) is refused, and its
    ///   <c>Origin</c>, when it has one (a browser sends it with a cross-site request), is a loopback one: a page of another
    ///   site that posts a command (a "simple" request is sent without preflight) is refused;</item>
    ///   <item>or it has no remote address: the in-process endpoint (only the page of its desktop window calls it) or a
    ///   local transport (a named pipe, a unix socket).</item>
    /// </list>
    /// A reverse proxy on the machine that forwards the requests of other machines without the forwarded headers makes
    /// them local: it must forward them (see the ForwardedHeaders option of the HTTP endpoint).
    /// </summary>
    /// <param name="context">The context of the request. Null (no HTTP request) is not local.</param>
    /// <returns>True for a local caller.</returns>
    public static bool IsLocalRequest( HttpContext? context )
    {
        if( context == null ) return false;
        var remote = context.Connection.RemoteIpAddress;
        if( remote == null ) return true;
        if( !IsLoopback( remote ) || !IsLoopbackHost( context.Request.Host.Host ) ) return false;
        var origin = context.Request.Headers.Origin;
        return origin.Count == 0 || IsLoopbackOrigin( origin.ToString() );
    }

    /// <summary>
    /// Gets whether a host name is a loopback one: "localhost" or a loopback address ("127.0.0.1", "[::1]").
    /// </summary>
    /// <param name="host">The host name (without its port).</param>
    /// <returns>True for a loopback host name.</returns>
    public static bool IsLoopbackHost( string? host )
    {
        if( string.IsNullOrEmpty( host ) ) return false;
        if( host.Equals( "localhost", StringComparison.OrdinalIgnoreCase ) ) return true;
        var address = host.Length > 2 && host[0] == '[' && host[^1] == ']' ? host[1..^1] : host;
        return IPAddress.TryParse( address, out var ip ) && IsLoopback( ip );
    }

    static bool IsLoopbackOrigin( string origin ) => Uri.TryCreate( origin, UriKind.Absolute, out var uri )
                                                     && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                                                     && IsLoopbackHost( uri.Host );

    static bool IsLoopback( IPAddress a ) => IPAddress.IsLoopback( a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a );
}
