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

    // The "architecture.json" that the build writes (CK.AppBuilder, the "Cris" section of CK.Cris), with an unknown section.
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
        var r = await editor.GetAppCommandsAsync( null, _app );
        r.File.ShouldBe( Path.Combine( Path.GetFullPath( app.HostProjectFolder ), "architecture.json" ) );
        r.BuiltAt.ShouldBeNull();
        r.Commands.ShouldBeEmpty();

        // Built after the last change of the configuration.
        var built = DateTime.UtcNow.AddMinutes( 1 );
        WriteDescription( app.HostProjectFolder, _description, built );
        r = await editor.GetAppCommandsAsync( null, _app );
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

        // The configuration changed since the build.
        File.SetLastWriteTimeUtc( r.File, DateTime.UtcNow.AddMinutes( -10 ) );
        (await editor.GetAppCommandsAsync( null, _app )).ChangedSince.ShouldBeTrue();

        // An unreadable file: its error, no command.
        WriteDescription( app.HostProjectFolder, "{ \"Cris\": ", built );
        r = await editor.GetAppCommandsAsync( null, _app );
        r.Error.ShouldNotBeNull().ShouldContain( "can't be read" );
        r.Commands.ShouldBeEmpty();

        await Should.ThrowAsync<CKException>( () => editor.GetAppCommandsAsync( null, "AppContexts:Front:Nope" ) );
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
        var r = await editor.GetAppCommandsAsync( "#Production", _app );
        r.BuiltAt.ShouldBeNull();
        var generated = CentralDeployment.GetGeneratedHostFolder( "#Production", app );
        r.File.ShouldBe( Path.Combine( Path.GetFullPath( generated ), "architecture.json" ) );
        r.File.ShouldContain( Path.Combine( "Deployment", ".build", "Production" ) );

        WriteDescription( generated, """{ "Cris": { "Commands": [ { "Name": "A.ICommand", "Exposure": "Public" } ] } }""", DateTime.UtcNow.AddMinutes( 1 ) );
        r = await editor.GetAppCommandsAsync( "#Production", _app );
        r.Commands.ShouldHaveSingleItem().Command.ShouldSatisfyAllConditions( c => c.Name.ShouldBe( "A.ICommand" ),
                                                                              c => c.Handler.ShouldBeNull(),
                                                                              c => c.AmbientValues.ShouldBeEmpty() );
    }
}
