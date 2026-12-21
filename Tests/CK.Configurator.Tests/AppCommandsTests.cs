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
public class AppCommandsTests
{
    const string _central = """
        {
          "Domain": "CK",
          "AppContexts": { "Front": { "App": {} } }
        }
        """;

    const string _app = "AppContexts:Front:App";

    // The "architecture.json" that the build writes (CK.AppBuilder, the "Cris" section of CK.Cris, the "CrisChannel" section of
    // CK.AppIdentity.Cris.Engine, the "CrisClients" section of CK.Cris.AspNet.Engine), with an unknown section.
    const string _description = """
        {
          "Cris": {
            "Commands": [
              { "Name": "Sample.IWhoAmIQCommand", "Kind": "CommandWithResult", "Exposure": "Public", "Result": "string", "Sensitive": false,
                "AmbientValues": [ "ActorId" ], "Handler": { "Type": "Sample.WhoAmIService", "Method": "HandleAsync" },
                "IncomingValidators": [ "V.Check" ], "HandlingValidators": [], "Configurators": [], "Restorers": [ "R.RestoreAsync" ],
                "PostHandlers": [], "Route": "/.cris" },
              { "Name": "Other.IAddCommand", "Kind": "Command", "Exposure": "Internal", "Result": null, "Sensitive": true,
                "AmbientValues": [], "Handler": null, "IncomingValidators": [], "HandlingValidators": [], "Configurators": [],
                "Restorers": [], "PostHandlers": [], "Future": 3 }
            ],
            "Events": [ { "Name": "Sample.IChanged", "Kind": "LocalEvent", "Exposure": "Internal", "Handlers": [ "Sample.Audit.OnChanged" ] } ]
          },
          "CrisChannel": {
            "Frontiers": [
              { "Name": "AllExchangeable", "AcceptedFromInside": [ "Sample.IWhoAmIQCommand", "Other.IAddCommand" ], "AcceptedFromOutside": [ "Sample.IWhoAmIQCommand" ] },
              { "Name": "Frontier:Who", "AcceptedFromInside": [ "Sample.IWhoAmIQCommand" ], "AcceptedFromOutside": [ "Sample.IWhoAmIQCommand" ] }
            ],
            "Remotes": [
              { "Remote": "AppIdentity:Remotes:Worker", "Frontier": "AllExchangeable", "InsideSystem": true },
              { "Remote": "AppIdentity:Remotes:Partner", "Frontier": "AllExchangeable", "InsideSystem": false },
              { "Remote": "AppIdentity:Remotes:Fleet", "Frontier": "Frontier:Who", "IsTemplate": true,
                "Refused": [ { "Command": "Other.IAddCommand, Other", "Reason": "the App doesn't handle it" } ] }
            ]
          },
          "CrisClients": {
            "Clients": [
              { "Name": "MiniApp", "Frontier": "{ \"Types\": [ \"Sample.IWhoAmIQCommand, Sample\", \"*, Sample.Front\" ] }", "Filter": "Client:MiniApp", "Commands": [ "Sample.IWhoAmIQCommand" ] },
              { "Name": "App", "Frontier": "{ \"Types\": [ \"AllExchangeable\" ] }", "Filter": "Client:App", "Commands": [ "Sample.IWhoAmIQCommand", "Auth.IRelayedCommand" ] }
            ]
          },
          "Other": { "Ignored": true }
        }
        """;

    static ConfiguratorEditorService CreateEditor() => new( new ConfiguratorCatalogService( new ConfiguratorConfiguration() ) );

    static string CreateSolution( string name )
    {
        var folder = Path.Combine( TestHelper.TestProjectFolder, "bin", "AppCommands", name );
        if( Directory.Exists( folder ) ) Directory.Delete( folder, recursive: true );
        Directory.CreateDirectory( folder );
        File.WriteAllText( Path.Combine( folder, "ckonf.jsonc" ), _central );
        Directory.CreateDirectory( Path.Combine( folder, "Deployment", "#Production" ) );
        File.WriteAllText( Path.Combine( folder, "Deployment", "#Production", "ckonf.jsonc" ), "{}" );
        return folder;
    }

    static CentralApp ParseApp( string folder )
    {
        var central = CentralConfiguration.Parse( TestHelper.Monitor, new NormalizedPath( Path.Combine( folder, "ckonf.jsonc" ) ), _central );
        return central.ShouldNotBeNull().AllApps.Single();
    }

    static void WriteDescription( string hostFolder, string text, DateTime date )
    {
        Directory.CreateDirectory( hostFolder );
        var file = Path.Combine( hostFolder, "architecture.json" );
        File.WriteAllText( file, text );
        File.SetLastWriteTimeUtc( file, date );
    }

    [Test]
    public async Task the_commands_of_an_App_are_the_ones_of_its_last_build_Async()
    {
        var folder = CreateSolution( "central" );
        var app = ParseApp( folder );
        var editor = CreateEditor();
        await editor.OpenAsync( TestHelper.Monitor, folder );

        // Never built: nothing is said.
        var r = await editor.GetAppCommandsAsync( TestHelper.Monitor, null, _app );
        r.File.ShouldBe( Path.Combine( Path.GetFullPath( app.HostProjectFolder ), "architecture.json" ) );
        r.BuiltAt.ShouldBeNull();
        r.Commands.ShouldBeEmpty();

        // Built after the last change of the configuration.
        var built = DateTime.UtcNow.AddMinutes( 1 );
        WriteDescription( app.HostProjectFolder, _description, built );
        r = await editor.GetAppCommandsAsync( TestHelper.Monitor, null, _app );
        r.BuiltAt.ShouldBe( built );
        r.ChangedSince.ShouldBeFalse();
        r.Error.ShouldBeNull();
        // Ordered by name; an unknown field or section is ignored.
        r.Commands.Select( c => c.Command.Name ).ShouldBe( ["Other.IAddCommand", "Sample.IWhoAmIQCommand"] );
        var whoAmI = r.Commands[1].Command;
        whoAmI.Handler.ShouldBe( "Sample.WhoAmIService.HandleAsync" );
        whoAmI.AmbientValues.ShouldBe( ["ActorId"] );
        whoAmI.IncomingValidators.ShouldBe( ["V.Check"] );
        whoAmI.Restorers.ShouldBe( ["R.RestoreAsync"] );
        whoAmI.Route.ShouldBe( "/.cris" );
        var add = r.Commands[0].Command;
        add.Handler.ShouldBeNull();
        add.Result.ShouldBeNull();
        add.Sensitive.ShouldBeTrue();
        add.Route.ShouldBeNull();
        // The catalog is not opened: no summary, no package.
        r.Commands.ShouldAllBe( c => c.Summary == null && c.Package == null );
        r.Events.ShouldHaveSingleItem().Handlers.ShouldBe( ["Sample.Audit.OnChanged"] );
        // The remotes, ordered by path: their commands are the ones that their frontier accepts from inside the System or
        // from outside (a template counts as inside). Each command knows the remotes that can send it.
        r.Remotes.Select( x => x.Path ).ShouldBe( ["AppIdentity:Remotes:Fleet", "AppIdentity:Remotes:Partner", "AppIdentity:Remotes:Worker"] );
        var fleet = r.Remotes[0];
        fleet.IsTemplate.ShouldBeTrue();
        fleet.InsideSystem.ShouldBeNull();
        fleet.Commands.ShouldBe( ["Sample.IWhoAmIQCommand"] );
        fleet.Refused.ShouldHaveSingleItem().ShouldBe( new EditorAppCommands.RefusedCommand( "Other.IAddCommand, Other", "the App doesn't handle it" ) );
        r.Remotes[1].Commands.ShouldBe( ["Sample.IWhoAmIQCommand"] );
        r.Remotes[2].Commands.ShouldBe( ["Other.IAddCommand", "Sample.IWhoAmIQCommand"] );
        add.Remotes.ShouldBe( ["AppIdentity:Remotes:Worker"] );
        whoAmI.Remotes.ShouldBe( ["AppIdentity:Remotes:Fleet", "AppIdentity:Remotes:Partner", "AppIdentity:Remotes:Worker"] );
        // The client applications, ordered by name, with their commands (ordered): no verdict, a command that the App
        // doesn't describe may be relayed by its host. Each command knows the clients that can send it.
        r.Clients.Select( x => x.Name ).ShouldBe( ["App", "MiniApp"] );
        r.Clients[0].ShouldSatisfyAllConditions( c => c.Frontier.ShouldBe( "{ \"Types\": [ \"AllExchangeable\" ] }" ),
                                                 c => c.Filter.ShouldBe( "Client:App" ),
                                                 c => c.Commands.ShouldBe( ["Auth.IRelayedCommand", "Sample.IWhoAmIQCommand"] ) );
        r.Clients[1].Frontier.ShouldBe( "{ \"Types\": [ \"Sample.IWhoAmIQCommand, Sample\", \"*, Sample.Front\" ] }" );
        whoAmI.Clients.ShouldBe( ["App", "MiniApp"] );
        add.Clients.ShouldBeEmpty();

        // The configuration changed since the build.
        File.SetLastWriteTimeUtc( r.File, DateTime.UtcNow.AddMinutes( -10 ) );
        (await editor.GetAppCommandsAsync( TestHelper.Monitor, null, _app )).ChangedSince.ShouldBeTrue();

        // An unreadable file: its error, no command.
        WriteDescription( app.HostProjectFolder, "{ \"Cris\": ", built );
        r = await editor.GetAppCommandsAsync( TestHelper.Monitor, null, _app );
        r.Error.ShouldNotBeNull().ShouldContain( "can't be read" );
        r.Commands.ShouldBeEmpty();
        r.Remotes.ShouldBeEmpty();
        r.Clients.ShouldBeEmpty();
        // A remote whose frontier is not described: the file is invalid (written later: the file is read again).
        WriteDescription( app.HostProjectFolder, """{ "CrisChannel": { "Remotes": [ { "Remote": "R", "Frontier": "Nope" } ] } }""", built.AddSeconds( 1 ) );
        (await editor.GetAppCommandsAsync( TestHelper.Monitor, null, _app )).Error.ShouldNotBeNull().ShouldContain( "The frontier 'Nope' of the remote 'R' is not described." );

        await Should.ThrowAsync<CKException>( () => editor.GetAppCommandsAsync( TestHelper.Monitor, null, "AppContexts:Front:Nope" ) );
    }

    [Test]
    public async Task in_a_deployment_the_commands_are_the_ones_of_its_build_Async()
    {
        var folder = CreateSolution( "deployment" );
        var app = ParseApp( folder );
        var editor = CreateEditor();
        await editor.OpenAsync( TestHelper.Monitor, folder );
        WriteDescription( app.HostProjectFolder, _description, DateTime.UtcNow.AddMinutes( 1 ) );

        // The deployment is not built: the central build says nothing about it.
        var r = await editor.GetAppCommandsAsync( TestHelper.Monitor, "#Production", _app );
        r.BuiltAt.ShouldBeNull();
        var generated = CentralDeployment.GetGeneratedHostFolder( "#Production", app );
        r.File.ShouldBe( Path.Combine( Path.GetFullPath( generated ), "architecture.json" ) );
        r.File.ShouldContain( Path.Combine( "Deployment", ".build", "Production" ) );

        WriteDescription( generated, """{ "Cris": { "Commands": [ { "Name": "A.ICommand", "Exposure": "Public" } ] } }""", DateTime.UtcNow.AddMinutes( 1 ) );
        r = await editor.GetAppCommandsAsync( TestHelper.Monitor, "#Production", _app );
        r.Commands.ShouldHaveSingleItem().Command.ShouldSatisfyAllConditions( c => c.Name.ShouldBe( "A.ICommand" ),
                                                                              c => c.Handler.ShouldBeNull(),
                                                                              c => c.AmbientValues.ShouldBeEmpty(),
                                                                              c => c.Remotes.ShouldBeEmpty(),
                                                                              c => c.Clients.ShouldBeEmpty() );
        r.Remotes.ShouldBeEmpty();
        r.Clients.ShouldBeEmpty();
    }
}
