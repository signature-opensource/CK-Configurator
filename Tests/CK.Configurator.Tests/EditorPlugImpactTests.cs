using CK.Configurator.Catalog;
using NUnit.Framework;
using Shouldly;
using System.Collections.Generic;
using System.Linq;
using static CK.Testing.MonitorTestHelper;
using CatalogModel = CK.Configurator.Catalog.Catalog;

namespace CK.Configurator.Tests;

[TestFixture]
public class EditorPlugImpactTests
{
    const string _local = "AppContexts:A:App:AppIdentity:Local";
    const string _front = _local + ":PartyClient:Front";

    static TypeAnalysis Feature( string kind, string name, bool optOut, string[] requires, string[]? abstractions = null )
        => new()
        {
            FullName = $"Sample.{name}",
            CSharpName = $"Sample.{name}",
            Configurable = new ConfigurableType( kind, name, optOut, kind == "PartyFeature" ? "Party" : null ),
            Relations = requires.Select( r => new TypeRelation( "Requires", $"Sample.{r}", IsOptional: false ) ).ToList(),
            Abstractions = abstractions ?? []
        };

    // Party features: KeyManagement, Transport (requires KeyManagement), Channel (requires Transport), all opt-out; Cache
    // (requires KeyManagement) and HttpEndpoint, opt-in.
    // Client features (opt-in): TypeScript, Ng and Vite (implement IBuild, Ng requires TypeScript), Hosting (requires the
    // party feature HttpEndpoint and an IBuild).
    static readonly CatalogModel _catalog = CatalogModel.Create( TestHelper.Monitor, null!,
    [
        new PackageAnalysis
        {
            PackageId = "CK.Chain",
            Version = "1.0.0",
            Assembly = new AssemblyAnalysis
            {
                Name = "CK.Chain",
                Role = AssemblyRole.Model,
                Types = [Feature( "PartyFeature", "KeyManagement", true, [] ),
                         Feature( "PartyFeature", "Transport", true, ["KeyManagement"] ),
                         Feature( "PartyFeature", "Channel", true, ["Transport"] ),
                         Feature( "PartyFeature", "Cache", false, ["KeyManagement"] ),
                         Feature( "PartyFeature", "HttpEndpoint", false, [] ),
                         Feature( "PartyClientFeature", "TypeScript", false, [] ),
                         Feature( "PartyClientFeature", "Ng", false, ["TypeScript"], ["Sample.IBuild"] ),
                         Feature( "PartyClientFeature", "Vite", false, [], ["Sample.IBuild"] ),
                         Feature( "PartyClientFeature", "Hosting", false, ["HttpEndpoint", "IBuild"] )]
            }
        }
    ] ).ShouldNotBeNull();

    static EditorNodeData Node( string path, string kind, string? value = null, string? role = null )
        => new( path, path.Split( ':' ).Last(), path.Count( c => c == ':' ), kind, value, null, role );

    static EditorPlugImpactData Compute( IReadOnlyList<EditorNodeData> nodes, string path, string kind, string typeName, bool plug, params string[] chosen )
        => EditorPlugImpact.Compute( nodes, _catalog, null, path, kind, null, typeName, plug, chosen );

    static string Describe( EditorPlugImpactData impact )
        => string.Join( ", ", impact.Edits.Select( e => $"{e.Path.Substring( _local.Length + 1 )}={e.Json ?? "(removed)"}" ) );

    [Test]
    public void unplugging_an_item_unplugs_the_ones_that_require_it()
    {
        // Nothing is written: the opt-out ones are on, Cache (opt-in) is off and not in the impact.
        IReadOnlyList<EditorNodeData> nodes = [Node( _local, "Object" )];
        Describe( Compute( nodes, _local, "PartyFeature", "Sample.KeyManagement", false ) )
            .ShouldBe( "KeyManagement=false, Channel=false, Transport=false" );
        Describe( Compute( nodes, _local, "PartyFeature", "Sample.Transport", false ) ).ShouldBe( "Transport=false, Channel=false" );
        Describe( Compute( nodes, _local, "PartyFeature", "Sample.Channel", false ) ).ShouldBe( "Channel=false" );
        // An opt-in feature that is written true: unplugging it removes its declaration.
        nodes = [Node( _local, "Object" ), Node( _local + ":Cache", "Boolean", "true" )];
        Describe( Compute( nodes, _local, "PartyFeature", "Sample.KeyManagement", false ) )
            .ShouldBe( "KeyManagement=false, Cache=(removed), Channel=false, Transport=false" );
    }

    [Test]
    public void plugging_an_item_plugs_its_requirements_and_asks_to_choose_the_others()
    {
        // Every party feature is off: Channel plugs Transport then KeyManagement.
        IReadOnlyList<EditorNodeData> nodes =
        [
            Node( _local, "Object" ),
            Node( _local + ":KeyManagement", "Boolean", "false" ),
            Node( _local + ":Transport", "Boolean", "false" ),
            Node( _local + ":Channel", "Boolean", "false" )
        ];
        var channel = Compute( nodes, _local, "PartyFeature", "Sample.Channel", true );
        Describe( channel ).ShouldBe( "Channel=(removed), Transport=(removed), KeyManagement=(removed)" );
        channel.Choices.ShouldBeEmpty();

        // In a client, Hosting requires an IBuild: Ng or Vite is chosen.
        nodes = [Node( _local, "Object" ), Node( _local + ":HttpEndpoint", "Boolean", "true" ), Node( _front, "Object", role: "Client" )];
        var hosting = Compute( nodes, _front, "PartyClientFeature", "Sample.Hosting", true );
        hosting.Edits.Select( e => e.Name ).ShouldBe( ["Hosting"] );
        hosting.Choices.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.LevelPath.ShouldBe( _front ),
            c => c.Requirement.ShouldBe( "IBuild (Ng, Vite)" ),
            c => c.Candidates.Select( x => x.TypeName ).ShouldBe( ["Sample.Ng", "Sample.Vite"] ) );
        // Choosing Ng plugs it: the TypeScript that it requires comes with it, nothing is written.
        hosting = Compute( nodes, _front, "PartyClientFeature", "Sample.Hosting", true, "Sample.Ng" );
        hosting.Choices.ShouldBeEmpty();
        hosting.Edits.Select( e => e.Path ).ShouldBe( [_front + ":Hosting", _front + ":Ng"] );
        hosting.Edits.ShouldAllBe( e => e.Json == "true" );
        // A TypeScript that is turned off is plugged.
        nodes = [Node( _local, "Object" ), Node( _front, "Object", role: "Client" ), Node( _front + ":TypeScript", "Boolean", "false" )];
        Compute( nodes, _front, "PartyClientFeature", "Sample.Ng", true ).Edits.Select( e => (e.Path, e.Json) )
            .ShouldBe( [(_front + ":Ng", "true"), (_front + ":TypeScript", "true")] );
    }

    [Test]
    public void a_required_client_feature_is_on_without_being_written()
    {
        IReadOnlyList<EditorNodeData> nodes = [Node( _local, "Object" ), Node( _front, "Object", role: "Client" ), Node( _front + ":Ng", "Boolean", "true" )];
        var item = EditorLevelItems.Compute( nodes, _catalog, null, _front, "PartyClientFeature", null ).Single( i => i.TypeName == "Sample.TypeScript" );
        (item.State, item.Source, item.RequiredBy).ShouldBe( ("On", "RequiredBy", "Ng") );
        // It leaves with the feature that requires it.
        Compute( nodes, _front, "PartyClientFeature", "Sample.Ng", false ).Edits.Select( e => (e.Path, e.Json) ).ShouldBe( [(_front + ":Ng", null)] );
        // Written, it is its own.
        nodes = [.. nodes, Node( _front + ":TypeScript", "Boolean", "true" )];
        EditorLevelItems.Compute( nodes, _catalog, null, _front, "PartyClientFeature", null ).Single( i => i.TypeName == "Sample.TypeScript" ).Source.ShouldBe( "Here" );
    }

    [Test]
    public void a_party_and_its_clients_are_one_scope()
    {
        // Front hosts its build: unplugging HttpEndpoint in the party unplugs Hosting in Front (not in Back, that doesn't
        // have it).
        IReadOnlyList<EditorNodeData> nodes =
        [
            Node( _local, "Object" ),
            Node( _local + ":HttpEndpoint", "Boolean", "true" ),
            Node( _local + ":PartyClient", "Object" ),
            Node( _front, "Object", role: "Client" ),
            Node( _front + ":Vite", "Boolean", "true" ),
            Node( _front + ":Hosting", "Boolean", "true" ),
            Node( _local + ":PartyClient:Back", "Object", role: "Client" )
        ];
        var unplug = Compute( nodes, _local, "PartyFeature", "Sample.HttpEndpoint", false );
        unplug.Edits.Select( e => (e.LevelPath, e.Path, e.Json) )
                    .ShouldBe( [(_local, _local + ":HttpEndpoint", null), (_front, _front + ":Hosting", null)] );
        // Plugging Hosting in a client of a party without HttpEndpoint plugs it in the party.
        nodes = [.. nodes.Where( n => n.Name != "HttpEndpoint" && n.Name != "Hosting" )];
        var plug = Compute( nodes, _front, "PartyClientFeature", "Sample.Hosting", true );
        plug.Choices.ShouldBeEmpty();
        plug.Edits.Select( e => (e.LevelPath, e.Path, e.Json) )
                  .ShouldBe( [(_front, _front + ":Hosting", "true"), (_local, _local + ":HttpEndpoint", "true")] );
    }
}
