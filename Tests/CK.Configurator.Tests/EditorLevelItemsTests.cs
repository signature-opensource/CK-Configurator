using CK.Configurator.Catalog;
using NUnit.Framework;
using Shouldly;
using System.Linq;
using static CK.Testing.MonitorTestHelper;
using CatalogModel = CK.Configurator.Catalog.Catalog;

namespace CK.Configurator.Tests;

[TestFixture]
public class EditorLevelItemsTests
{
    const string _app = "AppContexts:A:App";
    const string _local = _app + ":AppIdentity:Local";

    static TypeAnalysis Type( string fullName, string kind, string name, bool optOut, params string[] optionOwners )
        => new()
        {
            FullName = fullName,
            CSharpName = fullName,
            Configurable = new ConfigurableType( kind, name, optOut, null ),
            OptionOwners = optionOwners
        };

    static readonly CatalogModel _catalog = CatalogModel.Create( TestHelper.Monitor, null!,
    [
        new PackageAnalysis
        {
            PackageId = "CK.Levels",
            Version = "1.0.0",
            Assembly = new AssemblyAnalysis
            {
                Name = "CK.Levels",
                Role = AssemblyRole.Model,
                Types = [Type( "Sample.Mail", "PartyFeature", "Mail", false ),
                         Type( "Sample.Transport", "PartyFeature", "Transport", true ),
                         Type( "Sample.Audit", "PartyFeature", "Audit", true ),
                         Type( "Sample.Zone", "PartyFeature", "Zone", true ),
                         Type( "Sample.Retry", "PartyFeatureOption", "Retry", true, "Sample.Transport" ),
                         Type( "Sample.Trace", "PartyFeatureOption", "Trace", false, "Sample.Transport" ),
                         Type( "Sample.Format", "PartyFeatureOption", "Format", false, "Sample.Mail" )]
            }
        },
        new PackageAnalysis
        {
            PackageId = "CK.Far",
            Version = "1.0.0",
            Assembly = new AssemblyAnalysis { Name = "CK.Far", Role = AssemblyRole.Model, Types = [Type( "Sample.Far", "PartyFeature", "Far", true )] }
        },
        new PackageAnalysis
        {
            PackageId = "CK.Sides",
            Version = "1.0.0",
            Assembly = new AssemblyAnalysis
            {
                Name = "CK.Sides",
                Role = AssemblyRole.Model,
                Types = [new TypeAnalysis { FullName = "Sample.Center", CSharpName = "Sample.Center", Configurable = new ConfigurableType( "PartyFeature", "Center", false, "Local" ) },
                         new TypeAnalysis { FullName = "Sample.CenterRemote", CSharpName = "Sample.CenterRemote", Configurable = new ConfigurableType( "PartyFeature", "CenterRemote", false, "Remote" ) },
                         new TypeAnalysis { FullName = "Sample.Keys", CSharpName = "Sample.Keys", Configurable = new ConfigurableType( "PartyFeature", "Keys", true, "Party" ) }]
            }
        }
    ] ).ShouldNotBeNull();

    static EditorNodeData Node( string path, string kind, string? value = null )
        => new( path, path.Split( ':' ).Last(), path.Count( c => c == ':' ), kind, value, null );

    static EditorAppSet ComputedSet()
    {
        var set = new EditorAppSet( _app, "$A", "A.App.csproj", ["A.App"], ["CK.Levels"], [], ["CK.Levels"],
                                    new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>>(),
                                    [], [], ["Sample.Zone, CK.Levels"] );
        set.Result = new AppSetResult
        {
            Models = ["CK.Levels"],
            Kept = ["CK.Levels"],
            ExcludedModelTypes = [new ExcludedModelType { Type = "Sample.Zone", ExcludedBy = "Sample.Zone, CK.Levels" }]
        };
        set.ComputeTypes( _catalog );
        return set;
    }

    [Test]
    public void the_features_of_a_party_inherit_from_the_central_Defaults_App()
    {
        var nodes = new[]
        {
            // The central "Defaults:App" is merged under every App: Mail (opt-in) is declared there.
            Node( "Defaults:App:AppIdentity:Local:Mail", "Boolean", "true" ),
            // Audit (opt-out) is turned off by the party itself.
            Node( _local + ":Audit", "Boolean", "false" ),
        };
        var items = EditorLevelItems.Compute( nodes, _catalog, ComputedSet(), _local, "PartyFeature", null );
        // Zone is excluded, then the features that are not in the set (their package brings them; CenterRemote is a
        // feature of the remotes).
        items.Select( i => i.TypeName ).ShouldBe( ["Sample.Audit", "Sample.Mail", "Sample.Transport", "Sample.Zone", "Sample.Center", "Sample.Far", "Sample.Keys"] );
        items[5].ShouldBe( new EditorLevelItem( "Sample.Far", "Package", "Type", null, false, null ) );
        items[0].ShouldBe( new EditorLevelItem( "Sample.Audit", "Off", "Here", null, true, null ) );
        items[1].ShouldBe( new EditorLevelItem( "Sample.Mail", "On", "Defaults", "Defaults:App:AppIdentity:Local:Mail", true, null ) );
        items[2].ShouldBe( new EditorLevelItem( "Sample.Transport", "On", "Type", null, true, null ) );
        items[3].ShouldBe( new EditorLevelItem( "Sample.Zone", "Excluded", "Type", null, true, "Sample.Zone, CK.Levels" ) );
        // Without a computed set, every type of the kind is an item.
        EditorLevelItems.Compute( nodes, _catalog, null, _local, "PartyFeature", null ).Select( i => i.TypeName )
                        .ShouldBe( ["Sample.Audit", "Sample.Center", "Sample.Far", "Sample.Keys", "Sample.Mail", "Sample.Transport", "Sample.Zone"] );
    }

    [Test]
    public void a_party_lists_the_features_of_its_side()
    {
        // Without a computed set: every feature of the kind, but the ones of the other side.
        static string[] Names( string path ) => EditorLevelItems.Compute( [], _catalog, null, path, "PartyFeature", null )
                                                                .Select( i => i.TypeName )
                                                                .Where( n => n is "Sample.Center" or "Sample.CenterRemote" or "Sample.Keys" )
                                                                .ToArray();
        Names( _local ).ShouldBe( ["Sample.Center", "Sample.Keys"] );
        Names( _app + ":AppIdentity:Remotes:Box" ).ShouldBe( ["Sample.CenterRemote", "Sample.Keys"] );
        Names( _app + ":AppIdentity:Tenants:T1:Local" ).ShouldBe( ["Sample.Center", "Sample.Keys"] );
        // A "Defaults" gives to both sides.
        Names( _app + ":AppIdentity:Defaults" ).ShouldBe( ["Sample.Center", "Sample.CenterRemote", "Sample.Keys"] );
    }

    [Test]
    public void turning_off_an_item_turns_off_the_ones_that_require_it()
    {
        static TypeAnalysis Feature( string name, bool optOut, params string[] requires )
            => new()
            {
                FullName = $"Sample.{name}",
                CSharpName = $"Sample.{name}",
                Configurable = new ConfigurableType( "PartyFeature", name, optOut, "Party" ),
                Relations = requires.Select( r => new TypeRelation( "Requires", $"Sample.{r}", IsOptional: false ) ).ToList()
            };
        // Transport requires KeyManagement, Channel requires Transport: turning KeyManagement off turns both off. Cache is
        // off: it is not in the impact.
        var catalog = CatalogModel.Create( TestHelper.Monitor, null!,
        [
            new PackageAnalysis
            {
                PackageId = "CK.Chain",
                Version = "1.0.0",
                Assembly = new AssemblyAnalysis
                {
                    Name = "CK.Chain",
                    Role = AssemblyRole.Model,
                    Types = [Feature( "KeyManagement", true ), Feature( "Transport", true, "KeyManagement" ),
                             Feature( "Channel", true, "Transport" ), Feature( "Cache", false, "KeyManagement" )]
                }
            }
        ] ).ShouldNotBeNull();
        var items = EditorLevelItems.Compute( [], catalog, null, _local, "PartyFeature", null );
        items.Single( i => i.TypeName == "Sample.KeyManagement" ).TurnsOff.ShouldBe( ["Sample.Channel", "Sample.Transport"] );
        items.Single( i => i.TypeName == "Sample.Transport" ).TurnsOff.ShouldBe( ["Sample.Channel"] );
        items.Single( i => i.TypeName == "Sample.Channel" ).TurnsOff.ShouldBeEmpty();
        items.Single( i => i.TypeName == "Sample.Cache" ).TurnsOff.ShouldBeEmpty();
    }

    [Test]
    public void plugging_an_item_plugs_its_requirements_or_asks_to_choose()
    {
        static TypeAnalysis Feature( string name, string[] requires, string[]? abstractions = null )
            => new()
            {
                FullName = $"Sample.{name}",
                CSharpName = $"Sample.{name}",
                Configurable = new ConfigurableType( "PartyFeature", name, false, "Party" ),
                Relations = requires.Select( r => new TypeRelation( "Requires", $"Sample.{r}", IsOptional: false ) ).ToList(),
                Abstractions = abstractions ?? []
            };
        // All opt-in (off). Channel requires Transport that requires KeyManagement: they are plugged with it. Hosting
        // requires an IBuild that Ng and Vite implement: a choice.
        var catalog = CatalogModel.Create( TestHelper.Monitor, null!,
        [
            new PackageAnalysis
            {
                PackageId = "CK.Chain",
                Version = "1.0.0",
                Assembly = new AssemblyAnalysis
                {
                    Name = "CK.Chain",
                    Role = AssemblyRole.Model,
                    Types = [Feature( "KeyManagement", [] ), Feature( "Transport", ["KeyManagement"] ), Feature( "Channel", ["Transport"] ),
                             Feature( "Ng", [], ["Sample.IBuild"] ), Feature( "Vite", [], ["Sample.IBuild"] ), Feature( "Hosting", ["IBuild"] )]
                }
            }
        ] ).ShouldNotBeNull();
        var items = EditorLevelItems.Compute( [], catalog, null, _local, "PartyFeature", null );
        var channel = items.Single( i => i.TypeName == "Sample.Channel" );
        channel.TurnsOn.ShouldBe( ["Sample.KeyManagement", "Sample.Transport"] );
        channel.Choices.ShouldBeEmpty();
        var hosting = items.Single( i => i.TypeName == "Sample.Hosting" );
        hosting.TurnsOn.ShouldBeEmpty();
        hosting.Choices.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.Requirement.ShouldBe( "IBuild (Ng, Vite)" ),
            c => c.Candidates.ShouldBe( ["Sample.Ng", "Sample.Vite"] ) );
        items.Single( i => i.TypeName == "Sample.KeyManagement" ).ShouldSatisfyAllConditions(
            i => i.TurnsOn.ShouldBeEmpty(), i => i.Choices.ShouldBeEmpty() );
    }

    [Test]
    public void an_implicit_feature_is_not_written_on_its_level()
    {
        // The view has the features active in a party without being written there (EditorAppSets.AddImplicitParties):
        // they come from a "Defaults" or from their type, never "Here".
        var nodes = new[]
        {
            Node( "Defaults:App:AppIdentity:Local:Mail", "Boolean", "true" ),
            Node( _local, EditorAppSets.ImplicitKind ),
            Node( _local + ":Mail", EditorAppSets.ImplicitKind ),
            Node( _local + ":Transport", EditorAppSets.ImplicitKind ),
        };
        var items = EditorLevelItems.Compute( nodes, _catalog, ComputedSet(), _local, "PartyFeature", null );
        items.Single( i => i.TypeName == "Sample.Mail" ).ShouldBe( new EditorLevelItem( "Sample.Mail", "On", "Defaults", "Defaults:App:AppIdentity:Local:Mail", true, null ) );
        items.Single( i => i.TypeName == "Sample.Transport" ).ShouldBe( new EditorLevelItem( "Sample.Transport", "On", "Type", null, true, null ) );
    }

    [Test]
    public void the_options_of_a_feature_inherit_from_the_Defaults_above_the_party()
    {
        var nodes = new[]
        {
            Node( _local + ":Transport", "Object" ),
            // The "Defaults" of the AppIdentity: the options of Transport, key by key.
            Node( _app + ":AppIdentity:Defaults:Transport:Retry", "Boolean", "false" ),
            Node( _app + ":AppIdentity:Defaults:Transport:Trace", "Boolean", "true" ),
        };
        var items = EditorLevelItems.Compute( nodes, _catalog, ComputedSet(), _local + ":Transport", "PartyFeatureOption", "Sample.Transport" );
        // Format is an option of Mail.
        items.ShouldBe( [new EditorLevelItem( "Sample.Retry", "Off", "Defaults", _app + ":AppIdentity:Defaults:Transport:Retry", false, null ),
                         new EditorLevelItem( "Sample.Trace", "On", "Defaults", _app + ":AppIdentity:Defaults:Transport:Trace", true, null )] );
        // What the level writes wins; a removed property (a null of a deployment) is not written.
        var written = nodes.Append( Node( _local + ":Transport:Retry", "Object" ) )
                           .Append( Node( _local + ":Transport:Trace", "Null", "null" ) with { Origin = EditorTree.RemovedOrigin } )
                           .ToArray();
        EditorLevelItems.Compute( written, _catalog, ComputedSet(), _local + ":Transport", "PartyFeatureOption", "Sample.Transport" )
                        .ShouldBe( [new EditorLevelItem( "Sample.Retry", "On", "Here", null, false, null ),
                                    new EditorLevelItem( "Sample.Trace", "On", "Defaults", _app + ":AppIdentity:Defaults:Transport:Trace", true, null )] );
    }
}
