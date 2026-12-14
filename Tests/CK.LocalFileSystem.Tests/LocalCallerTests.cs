using CK.Core;
using CK.Cris;
using CK.Cris.AspNet;
using CK.IO.LocalFileSystem;
using CK.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Shouldly;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.LocalFileSystem.Tests;

[TestFixture]
public class LocalCallerTests
{
    [TestCase( "127.0.0.1", "localhost", true )]
    [TestCase( "::1", "localhost", true )]
    [TestCase( "::ffff:127.0.0.1", "127.0.0.1", true )]
    [TestCase( "127.0.0.1", "[::1]", true )]
    [TestCase( "127.0.0.1", "LOCALHOST", true )]
    // DNS rebinding: a loopback address, the name of another site.
    [TestCase( "127.0.0.1", "evil.example", false )]
    [TestCase( "127.0.0.1", "", false )]
    [TestCase( "192.168.1.10", "localhost", false )]
    [TestCase( "10.0.0.1", "127.0.0.1", false )]
    public void the_rule_of_a_local_request( string remote, string host, bool expected )
    {
        var c = new DefaultHttpContext();
        c.Connection.RemoteIpAddress = IPAddress.Parse( remote );
        if( host.Length > 0 ) c.Request.Host = new HostString( host );
        LocalCaller.IsLocalRequest( c ).ShouldBe( expected );
    }

    // A page of another site that calls the backend (a "simple" cross-site request): its browser sends its Origin.
    [TestCase( null, true )]
    [TestCase( "http://localhost:4200", true )]
    [TestCase( "http://127.0.0.1:5400", true )]
    [TestCase( "http://[::1]:5400", true )]
    [TestCase( "https://evil.example", false )]
    [TestCase( "http://localhost.evil.example", false )]
    [TestCase( "null", false )]
    [TestCase( "not an origin", false )]
    public void the_origin_of_a_local_request_is_a_loopback_one( string? origin, bool expected )
    {
        var c = new DefaultHttpContext();
        c.Connection.RemoteIpAddress = IPAddress.Loopback;
        c.Request.Host = new HostString( "localhost", 5400 );
        if( origin != null ) c.Request.Headers.Origin = origin;
        LocalCaller.IsLocalRequest( c ).ShouldBe( expected );
        // Without remote address (the in-process endpoint of a desktop window, whose page has its own scheme), the
        // Origin doesn't matter: only the window calls it.
        c.Connection.RemoteIpAddress = null;
        LocalCaller.IsLocalRequest( c ).ShouldBeTrue();
    }

    [Test]
    public void a_request_without_remote_address_is_local_and_no_request_is_not()
    {
        // The in-process endpoint of a desktop window (a TestServer): no remote address.
        var c = new DefaultHttpContext();
        c.Request.Host = new HostString( "app.example" );
        c.Request.Headers.Origin = "app://localhost";
        LocalCaller.IsLocalRequest( c ).ShouldBeTrue();
        LocalCaller.IsLocalRequest( null ).ShouldBeFalse();
    }

    [Test]
    public async Task the_incoming_validator_reads_the_HTTP_request_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( IGetFoldersQCommand ),
                                              typeof( IFolderListing ),
                                              typeof( ILocalFolder ),
                                              typeof( ICreateFolderCommand ),
                                              typeof( LocalFileSystemHandlers ),
                                              typeof( CrisAspNetService ) );
        configuration.FirstBinPath.Path = TestHelper.BinFolder;
        configuration.FirstBinPath.Assemblies.Add( AspNetServerTestHelperExtensions.HttpEndpointAssembly );
        var map = (await configuration.RunSuccessfullyAsync()).LoadMap();
        await using var runningServer = await map.CreateRunningAspNetServerAsync( configureEndpoint: web => web.EnableCris() );
        var pocos = runningServer.Services.GetRequiredService<PocoDirectory>();
        var command = """["CK.IO.LocalFileSystem.IGetFoldersQCommand",{"Folder":null,"MarkerPatterns":[]}]""";

        // The client of the tests calls a loopback address with a loopback host name.
        var r = await runningServer.Client.PostJsonAsync( "/.cris/net", command );
        var result = await ReadAsync( pocos, r );
        var listing = result.Result.ShouldBeAssignableTo<IFolderListing>().ShouldNotBeNull();
        listing.Folder.ShouldBe( LocalFolders.Home );

        // The name of another site (DNS rebinding): refused by the incoming validation.
        using var http = new HttpClient { BaseAddress = runningServer.Client.BaseAddress };
        var request = new HttpRequestMessage( HttpMethod.Post, "/.cris/net" ) { Content = new StringContent( command, Encoding.UTF8, "application/json" ) };
        request.Headers.Host = "evil.example";
        r = await http.SendAsync( request );
        result = await ReadAsync( pocos, r );
        var error = result.Result.ShouldBeAssignableTo<ICrisResultError>().ShouldNotBeNull();
        error.IsValidationError.ShouldBeTrue();
        error.Errors.Select( e => e.ResName ).ShouldContain( "LocalFileSystem.NotLocalCaller" );

        // A page of another site: a "simple" (text/plain) POST is not preflighted by the browser, and the /.cris/net
        // path doesn't require JSON content. Its Origin refuses it.
        request = new HttpRequestMessage( HttpMethod.Post, "/.cris/net" ) { Content = new StringContent( command, Encoding.UTF8, "text/plain" ) };
        request.Headers.Add( "Origin", "https://evil.example" );
        r = await http.SendAsync( request );
        result = await ReadAsync( pocos, r );
        error = result.Result.ShouldBeAssignableTo<ICrisResultError>().ShouldNotBeNull();
        error.Errors.Select( e => e.ResName ).ShouldContain( "LocalFileSystem.NotLocalCaller" );

        // The handling validators: a missing folder, an invalid pattern, an existing folder to create.
        var root = Path.GetFullPath( Path.Combine( TestHelper.TestProjectFolder, "bin", "LocalCaller" ) );
        if( Directory.Exists( root ) ) Directory.Delete( root, recursive: true );
        Directory.CreateDirectory( Path.Combine( root, "Existing" ) );
        r = await runningServer.Client.PostJsonAsync( "/.cris/net", $$"""["CK.IO.LocalFileSystem.IGetFoldersQCommand",{"Folder":{{Json( Path.Combine( root, "Missing" ) )}},"MarkerPatterns":["../*"]}]""" );
        error = (await ReadAsync( pocos, r )).Result.ShouldBeAssignableTo<ICrisResultError>().ShouldNotBeNull();
        error.Errors.Select( e => e.ResName ).ShouldBe( ["LocalFileSystem.InvalidFolder", "LocalFileSystem.InvalidMarkerPattern"], ignoreOrder: true );
        r = await runningServer.Client.PostJsonAsync( "/.cris/net", $$"""["CK.IO.LocalFileSystem.ICreateFolderCommand",{"Parent":{{Json( root )}},"Name":"Existing"}]""" );
        error = (await ReadAsync( pocos, r )).Result.ShouldBeAssignableTo<ICrisResultError>().ShouldNotBeNull();
        error.Errors.Select( e => e.ResName ).ShouldBe( ["LocalFileSystem.InvalidNewFolder"] );

        // A folder is created and listed with its matches.
        r = await runningServer.Client.PostJsonAsync( "/.cris/net", $$"""["CK.IO.LocalFileSystem.ICreateFolderCommand",{"Parent":{{Json( root )}},"Name":"New"}]""" );
        (await ReadAsync( pocos, r )).Result.ShouldBe( Path.Combine( root, "New" ) );
        File.WriteAllText( Path.Combine( root, "New", "ckonf.jsonc" ), "{}" );
        r = await runningServer.Client.PostJsonAsync( "/.cris/net", $$"""["CK.IO.LocalFileSystem.IGetFoldersQCommand",{"Folder":{{Json( root )}},"MarkerPatterns":["ckonf.jsonc"]}]""" );
        listing = (await ReadAsync( pocos, r )).Result.ShouldBeAssignableTo<IFolderListing>().ShouldNotBeNull();
        listing.Folders.Select( f => $"{f.Name}:{string.Join( ',', f.Matches )}" ).ShouldBe( ["Existing:", "New:ckonf.jsonc"] );
    }

    static string Json( string s ) => System.Text.Json.JsonSerializer.Serialize( s );

    static async Task<ICrisCallResult> ReadAsync( PocoDirectory pocos, HttpResponseMessage r )
    {
        var text = await r.Content.ReadAsStringAsync();
        TestHelper.Monitor.Info( text );
        return pocos.Find<ICrisCallResult>()!.ReadJson( Encoding.UTF8.GetBytes( text ) ).ShouldBeAssignableTo<ICrisCallResult>().ShouldNotBeNull();
    }
}
