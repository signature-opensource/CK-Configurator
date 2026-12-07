using CK.Core;
using NUnit.Framework;
using Shouldly;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.Configurator.Tests;

[TestFixture]
public class EditorPartiesTests
{
    const string _central = """
        {
          "Domain": "Sample",
          "AppContexts": {
            "Front": { "App": { "AppIdentity": { "FullName": "Sample/$Front/#Dev", "PartyName": "Front" } } },
            "Shops": {
              "Apps": {
                "Customers.$Acme": {},
                "$Trolley": { "InstanceCount": 2, "AppIdentity": { "FullName": "Sample/$Trolley-{Index}/#Dev" } }
              }
            }
          }
        }
        """;

    static ConfiguratorEditorService CreateEditor() => new( new ConfiguratorCatalogService( new ConfiguratorConfiguration() ) );

    static string CreateSolution( string name, string text )
    {
        var folder = Path.Combine( TestHelper.TestProjectFolder, "bin", "Parties", name );
        if( Directory.Exists( folder ) ) Directory.Delete( folder, recursive: true );
        Directory.CreateDirectory( folder );
        File.WriteAllText( Path.Combine( folder, "ckonf.json" ), text );
        return folder;
    }

    [Test]
    public async Task the_party_of_an_App_is_derived_from_its_name_the_Domain_and_the_environment_Async()
    {
        var editor = CreateEditor();
        var s = await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "derived", _central ) );

        s.Parties.ShouldBe( [new EditorPartyData( "AppContexts:Front:App", "$Front", "Sample/$Front/#Dev", true ),
                             new EditorPartyData( "AppContexts:Shops:Apps:Customers.$Acme", "$Acme", "Sample/Customers/$Acme/#Dev", true ),
                             // A fleet writes its FullName: the pattern of its party name.
                             new EditorPartyData( "AppContexts:Shops:Apps:$Trolley", "$Trolley", "Sample/$Trolley-{Index}/#Dev", false )] );

        // The derived keys are shown, never edited (the FullName of a fleet is its choice).
        s.DerivedValues.ShouldContain( new EditorDerivedValueData( "AppContexts:Front:App:AppIdentity:FullName", "\"Sample/$Front/#Dev\"" ) );
        s.DerivedValues.ShouldContain( new EditorDerivedValueData( "AppContexts:Shops:Apps:Customers.$Acme:AppIdentity:DomainName", "\"Sample/Customers\"" ) );
        s.DerivedValues.ShouldContain( new EditorDerivedValueData( "AppContexts:Shops:Apps:$Trolley:AppIdentity:PartyName", "\"$Trolley\"" ) );
        s.DerivedValues.ShouldNotContain( v => v.Path == "AppContexts:Shops:Apps:$Trolley:AppIdentity:FullName" );

        // Written, the same FullName is useless; a PartyName is refused by the run time once the FullName is known.
        var fullName = s.Problems.Single( p => p.Path == "AppContexts:Front:App:AppIdentity:FullName" );
        fullName.Severity.ShouldBe( "Warning" );
        fullName.Message.ShouldContain( "it is useless" );
        fullName.Fix.ShouldBe( EditorProblemData.RemoveFix );
        var partyName = s.Problems.Single( p => p.Path == "AppContexts:Front:App:AppIdentity:PartyName" );
        partyName.Severity.ShouldBe( "Error" );
        partyName.Message.ShouldContain( "can't be written: the full name of the App is \"Sample/$Front/#Dev\"" );
        s.Problems.ShouldNotContain( p => p.Path.StartsWith( "AppContexts:Shops:" ) );

        // A different FullName is an error; the fix removes the key.
        s = await editor.SetValueAsync( TestHelper.Monitor, null, "AppContexts:Front:App:AppIdentity:FullName", "\"Sample/$Back/#Dev\"" );
        var wrong = s.Problems.Single( p => p.Path == "AppContexts:Front:App:AppIdentity:FullName" );
        wrong.Severity.ShouldBe( "Error" );
        wrong.Message.ShouldContain( "must be \"Sample/$Front/#Dev\"" );
        s.Parties[0].FullName.ShouldBe( "Sample/$Front/#Dev" );
        s = await editor.RemovePropertyAsync( TestHelper.Monitor, null, "AppContexts:Front:App:AppIdentity:FullName" );
        s = await editor.RemovePropertyAsync( TestHelper.Monitor, null, "AppContexts:Front:App:AppIdentity:PartyName" );
        s.Problems.ShouldNotContain( p => p.Path.Contains( ":AppIdentity:" ) );

        // The "Environment" of the central configuration.
        s = await editor.AddPropertyAsync( TestHelper.Monitor, null, "", "Environment", "\"#Local\"" );
        s.Parties[0].FullName.ShouldBe( "Sample/$Front/#Local" );

        // In a deployment, its path gives the environment, and the domain when it has one.
        s = await editor.CreateDeploymentAsync( TestHelper.Monitor, "#Production", null );
        s.Parties[0].FullName.ShouldBe( "Sample/$Front/#Production" );
        s = await editor.CreateDeploymentAsync( TestHelper.Monitor, "Paris/Shop/#Staging", null );
        s.Parties.Select( p => p.FullName ).ShouldBe( ["Paris/Shop/$Front/#Staging", "Paris/Shop/Customers/$Acme/#Staging", "Sample/$Trolley-{Index}/#Dev"] );
    }

    [Test]
    public async Task without_a_domain_nothing_is_derived_Async()
    {
        var editor = CreateEditor();
        var s = await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "no-domain", """
            {
              "AppContexts": {
                "Front": { "App": { "AppIdentity": { "FullName": "Elsewhere/$Front/#Dev" } } },
                "Back": { "App": {} }
              }
            }
            """ ) );
        // The written FullName gives the domain.
        s.Parties.ShouldBe( [new EditorPartyData( "AppContexts:Front:App", "$Front", "Elsewhere/$Front/#Dev", false ),
                             new EditorPartyData( "AppContexts:Back:App", "$Back", null, false )] );
        s.DerivedValues.ShouldBeEmpty();
        s.Problems.ShouldNotContain( p => p.Path.Contains( ":AppIdentity:" ) );
    }
}
