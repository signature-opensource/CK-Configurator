using CK.Configurator.Catalog;
using NUnit.Framework;
using Shouldly;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.Configurator.Tests;

[TestFixture]
public class DownstreamCatalogTests
{
    /// <summary>
    /// A downstream World that produces nothing and is aligned on a real CK profile: its catalog has the packages of CK, is
    /// analyzed by the worker of the CK profile, and the engines of the CK models have the versions of the CK profile.
    /// </summary>
    [Test]
    [Explicit( "Reads the GitHub CK-Stack and analyzes the packages of its profile (several minutes the first time)." )]
    public async Task a_downstream_World_aligned_on_the_real_CK_profile_Async()
    {
        const string ckVersion = "2026.12.18-0.configurator";
        var stack = Path.Combine( TestHelper.TestProjectFolder, "bin", "DownstreamStack" );
        if( Directory.Exists( stack ) ) Directory.Delete( stack, recursive: true );
        Directory.CreateDirectory( Path.Combine( stack, "Published" ) );
        File.WriteAllText( Path.Combine( stack, "Published", "index.json" ), """{ "Alive": { "(stable)": [ "2026.12.20" ] } }""" );
        File.WriteAllText( Path.Combine( stack, "Published", "v2026.12.20.json" ), $$"""
            {
              "StackUrl": "https://github.com/acme/Shop-Stack",
              "World": "Shop",
              "Version": "2026.12.20",
              "IsDeprecated": false,
              "Repositories": [],
              "Feeds": [ { "Name": "NuGet", "Url": "https://api.nuget.org/v3/index.json" } ],
              "Upstreams": [ { "StackUrl": "https://github.com/signature-opensource/CK-Stack", "World": "CK", "Version": "{{ckVersion}}" } ]
            }
            """ );
        // The analyses of the packages are kept between the runs.
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration { CacheRoot = Path.Combine( TestHelper.TestProjectFolder, "bin", "DownstreamCache" ) } );
        var opened = (await catalogs.OpenAsync( TestHelper.Monitor, stack, "2026.12.20" )).ShouldNotBeNull();
        var source = opened.Catalog.Source;
        source.Profile.ProducedPackages.ShouldBeEmpty();
        source.Chain.Upstreams.Select( p => p.ToString() ).ShouldBe( [$"CK/v{ckVersion}"] );
        var ck = source.Chain.Upstreams[0];
        // The worker of the CK profile analyzed the packages.
        var worker = source.Worker.ShouldNotBeNull();
        worker.Version.ShouldBe( ck.ProducedPackages["CK.Configurator.Catalog.Worker"].Version );
        opened.Analyzer.PackageVersion.ShouldBe( worker.Version.ToString() );
        // The packages of CK are in the catalog, the engines of its models have the versions of the CK profile.
        opened.Catalog.Packages.ShouldContain( p => p.PackageId == "CK.AppIdentity" );
        SolutionFiles.RequiredEngines( opened.Catalog, ["CK.AppIdentity"] ).ShouldContain( "CK.AppIdentity.Engine" );
        source.Chain.ProducedPackages["CK.AppIdentity.Engine"].Version.ShouldBe( ck.ProducedPackages["CK.AppIdentity.Engine"].Version );
        source.Chain.IsUpstreamPackage( "CK.AppIdentity.Engine" ).ShouldBeTrue();
    }
}
