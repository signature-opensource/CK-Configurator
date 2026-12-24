using CK.Core;
using CK.Setup;
using NUnit.Framework;
using Shouldly;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.Configurator.Tests;

[TestFixture]
public class EditorPartytectureTests
{
    const string _central = """
        {
          "Domain": "Sample",
          "Defaults": { "App": { "AppIdentity": { "Defaults": { "CrisChannel": { "Frontier": { "Types": [ "AllExchangeable" ] } } } } } },
          "AppContexts": {
            "Auth3": {
              "App": {
                "AppIdentity": {
                  "Remotes": {
                    "Front": {},
                    "Worker-{Name}": { "CrisChannel": { "Frontier": { "Types": [ /* one */ "Sample.IPingCommand, Sample.Shared", ] } } },
                    "Mailer": { "CrisChannel": false },
                    "Off": false
                  },
                  "Tenants": { "{Name}": { "DomainName": "Sample/Shops/{Name}", "MaxInstanceCount": 5 } }
                }
              }
            },
            "Front": {
              "App": {
                "AppIdentity": {
                  "Local": {
                    "PartyClient": {
                      "App": { "Cris": { "Frontier": { "Types": [ "*, Sample.Shared", "*, CK.IO.Actor" ], "ExcludedTypes": [ "Sample.IPingCommand, Sample.Shared" ] } } },
                      "Mini": { "Cris": { "Frontier": { "Types": [ "*, Sample.Shared" ] } } },
                      "Static": { "Hosting": true }
                    }
                  },
                  "Remotes": { "Auth3": {} }
                }
              }
            },
            "Worker": { "App": { "InstanceCount": 2, "MaxInstanceCount": 4 } }
          }
        }
        """;

    const string _auth3 = "AppContexts:Auth3:App";
    const string _front = "AppContexts:Front:App";

    static ConfiguratorEditorService CreateEditor() => new( new ConfiguratorCatalogService( new ConfiguratorConfiguration() ) );

    static string CreateSolution( string name )
    {
        var folder = Path.Combine( TestHelper.TestProjectFolder, "bin", "Partytecture", name );
        if( Directory.Exists( folder ) ) Directory.Delete( folder, recursive: true );
        Directory.CreateDirectory( folder );
        File.WriteAllText( Path.Combine( folder, "ckonf.jsonc" ), _central );
        return folder;
    }

    [Test]
    public async Task the_parties_and_their_connections_Async()
    {
        var editor = CreateEditor();
        await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "central" ) );
        var a = await editor.GetPartytectureAsync( TestHelper.Monitor, null );

        a.AppContexts.Select( c => c.Name ).ShouldBe( ["Auth3", "Front", "Worker"] );
        var parties = a.AppContexts.SelectMany( c => c.Parties ).ToList();
        parties.Select( p => p.Name ).ShouldBe( ["$Auth3", "$Front", "$Worker"] );
        parties.ShouldAllBe( p => p.BuiltAt == null );
        parties[2].ShouldSatisfyAllConditions( p => p.IsFleet.ShouldBeTrue(), p => p.InstanceCount.ShouldBe( 2 ), p => p.MaxInstanceCount.ShouldBe( 4 ) );
        var tenant = parties[0].Tenants.ShouldHaveSingleItem();
        tenant.ShouldSatisfyAllConditions( t => t.Name.ShouldBe( "{Name}" ), t => t.IsTemplate.ShouldBeTrue(), t => t.MaxInstanceCount.ShouldBe( 5 ) );

        // The clients: a frontier with several types has no name; a client without Cris has no frontier.
        var clients = parties[1].Clients;
        clients.Select( c => c.Name ).ShouldBe( ["App", "Mini", "Static"] );
        clients[0].Frontier.ShouldBe( new PartytectureFrontierData( $"{_front}:AppIdentity:Local:PartyClient:App:Cris:Frontier", null, false, "*, Sample.Shared\n*, CK.IO.Actor\n- Sample.IPingCommand, Sample.Shared", null, false ) );
        clients[1].Frontier!.Name.ShouldBe( "Sample.Shared" );
        clients[2].Frontier.ShouldBeNull();

        a.Connections.Count.ShouldBe( 3 );
        // Two sides, one connection: each end has its remote and its frontier (inherited: its path is the one of the remote).
        var front = a.Connections[0];
        front.IsOneSided.ShouldBeFalse();
        front.From.ShouldBe( new PartytectureEndData( _auth3, $"{_auth3}:AppIdentity:Remotes:Front",
                                                      new PartytectureFrontierData( $"{_auth3}:AppIdentity:Remotes:Front", "AllExchangeable", true, "AllExchangeable", null, false ) ) );
        front.To.PartyPath.ShouldBe( _front );
        front.To.RemotePath.ShouldBe( $"{_front}:AppIdentity:Remotes:Auth3" );
        // The Worker has no reverse: one-sided.
        var worker = a.Connections[1];
        worker.IsOneSided.ShouldBeTrue();
        worker.From.Frontier.ShouldBe( new PartytectureFrontierData( $"{_auth3}:AppIdentity:Remotes:Worker-{{Name}}:CrisChannel:Frontier", "IPingCommand", false, "Sample.IPingCommand, Sample.Shared", null, false ) );
        worker.To.ShouldBe( new PartytectureEndData( "AppContexts:Worker:App", null, null ) );
        // A party outside the solution, without a Cris channel.
        var mailer = a.Connections[2];
        mailer.ExternalName.ShouldBe( "Mailer" );
        mailer.IsOneSided.ShouldBeFalse();
        mailer.From.Frontier.ShouldBeNull();
        mailer.To.PartyPath.ShouldBeNull();
    }

    [Test]
    public async Task the_counts_are_the_ones_of_the_last_build_Async()
    {
        var folder = CreateSolution( "counts" );
        var central = CentralConfiguration.Parse( TestHelper.Monitor, new NormalizedPath( Path.Combine( folder, "ckonf.jsonc" ) ), _central ).ShouldNotBeNull();
        var host = central.AllApps.Single( x => x.Name == "$Front" ).HostProjectFolder;
        Directory.CreateDirectory( host );
        var file = Path.Combine( host, "architecture.json" );
        File.WriteAllText( file, """
            {
              "CrisChannel": {
                "Frontiers": [ { "Name": "AllExchangeable", "AcceptedFromInside": [ "A", "B" ], "AcceptedFromOutside": [ "A" ] } ],
                "Remotes": [ { "Remote": "AppIdentity:Remotes:Auth3", "Frontier": "AllExchangeable", "InsideSystem": true } ]
              },
              "CrisClients": { "Clients": [ { "Name": "App", "Frontier": "{}", "Filter": "Client:App", "Commands": [ "A", "B", "C" ] } ] }
            }
            """ );
        File.SetLastWriteTimeUtc( file, DateTime.UtcNow.AddMinutes( 1 ) );
        var editor = CreateEditor();
        await editor.OpenAsync( TestHelper.Monitor, folder );

        var a = await editor.GetPartytectureAsync( TestHelper.Monitor, null );
        var front = a.AppContexts[1].Parties[0];
        front.BuiltAt.ShouldNotBeNull();
        front.Clients[0].Frontier.ShouldNotBeNull().ShouldSatisfyAllConditions( f => f.Count.ShouldBe( 3 ), f => f.IsOutdated.ShouldBeFalse() );
        front.Clients[1].Frontier.ShouldNotBeNull().Count.ShouldBeNull();
        var end = a.Connections[0].To.Frontier.ShouldNotBeNull();
        end.Count.ShouldBe( 2 );
        // Auth3 was never built.
        a.Connections[0].From.Frontier.ShouldNotBeNull().Count.ShouldBeNull();

        // An unsaved edit: the counts are outdated, the names are the current ones.
        await editor.SetValueAsync( TestHelper.Monitor, null, $"{_front}:AppIdentity:Remotes:Auth3:CrisChannel:Frontier:Types", "[ \"Some\" ]", createPath: true );
        end = (await editor.GetPartytectureAsync( TestHelper.Monitor, null )).Connections[0].To.Frontier.ShouldNotBeNull();
        end.ShouldBe( new PartytectureFrontierData( $"{_front}:AppIdentity:Remotes:Auth3:CrisChannel:Frontier", "Some", false, "Some", 2, true ) );

        // The view of a deployment: what it removes is not there, its own build is not there either.
        await editor.CreateDeploymentAsync( TestHelper.Monitor, "#Production", null );
        await editor.RemovePropertyAsync( TestHelper.Monitor, "#Production", $"{_auth3}:AppIdentity:Remotes:Front" );
        a = await editor.GetPartytectureAsync( TestHelper.Monitor, "#Production" );
        a.Connections.Count.ShouldBe( 2 );
        a.AppContexts[1].Parties[0].BuiltAt.ShouldBeNull();
    }
}
