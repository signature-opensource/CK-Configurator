using System.Collections.Generic;
using CK.Configurator.Tests;
using CK.Core;
using CK.Packaging.Abstractions;
using NUnit.Framework;
using Shouldly;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.Configurator.Catalog.Tests;

[TestFixture]
public class CatalogTests
{
    // The packages of FixturePackages (at the versions that this project references): they declare configurable types,
    // configuration declarations, client facts and commands.
    static string Profile => $$"""
        {
          "StackUrl": "https://github.com/signature-opensource/CK-Stack",
          "World": "CK",
          "Version": "2026.11.22-0.uc.0.ci.0",
          "IsDeprecated": false,
          "Repositories": [
            { "Url": "https://github.com/signature-opensource/CK-AppIdentity", "Id": "19avtIQaSUE",
              "Packages": [ "{{FixturePackages.Pin( "CK.AppIdentity.PartyClient" )}}" ] },
            { "Url": "https://github.com/signature-opensource/CK-AppIdentity-Transport", "Id": "rzheU9-ntBE",
              "Packages": [ "{{FixturePackages.Pin( "CK.AppIdentity.TransportLayer" )}}", "{{FixturePackages.Pin( "CK.AppIdentity.Cris" )}}" ] },
            { "Url": "https://github.com/signature-opensource/CK-AspNet", "Id": "R-8R-4qqyVc",
              "Packages": [ "{{FixturePackages.Pin( "CK.AppIdentity.HttpEndpoint" )}}" ] },
            { "Url": "https://github.com/signature-opensource/CK-Cris-Abstractions", "Id": "NuqgNBQFZL0",
              "Packages": [ "{{FixturePackages.Pin( "CK.IO.DynamicConfiguration" )}}" ] },
            { "Url": "https://github.com/signature-opensource/CK-Globalization-Engine", "Id": "2fEdV71a5BA",
              "Packages": [ "{{FixturePackages.Pin( "CK.Globalization.Abstractions" )}}" ] }
          ]
        }
        """;

    // The local feed of the Stack (when it exists) has the packages built by ckli and not published yet.
    static CatalogSource CreateSource()
    {
        var feeds = new List<PublishedFeed>();
        if( FixturePackages.LocalFeed is string local ) feeds.Add( new PublishedFeed( "Local", local ) );
        feeds.Add( new PublishedFeed( "NuGet", "https://api.nuget.org/v3/index.json" ) );
        feeds.Add( new PublishedFeed( "Signature-OpenSource", "https://pkgs.dev.azure.com/Signature-OpenSource/Feeds/_packaging/NetCore3/nuget/v3/index.json" ) );
        return new CatalogSource( PublishedProfile.Parse( Encoding.UTF8.GetBytes( Profile ) ), feeds );
    }

    [TestCase( "CK.Testing.Nunit", false )]
    [TestCase( "CK.Sample.Tests", false )]
    [TestCase( "CK.AppBuilder", false )]
    [TestCase( "CK.AppBuilder.Contracts", true )]
    [TestCase( "CK.Configurator.Catalog.Worker", false )]
    [TestCase( "CK.Configurator.Catalog", true )]
    [TestCase( "CK.AppIdentity", true )]
    public void the_catalog_packages( string packageId, bool expected )
    {
        CatalogSource.IsCatalogPackage( packageId ).ShouldBe( expected );
    }

    [Test]
    public void an_analysis_round_trips_and_skips_the_empty_lists()
    {
        var a = new PackageAnalysis
        {
            PackageId = "CK.Sample",
            Version = "1.0.0",
            Assembly = new AssemblyAnalysis
            {
                Name = "CK.Sample",
                Role = AssemblyRole.Model,
                RequiredEngines = [new RequiredEngine( "CK.Sample.Engine", null )],
                Types =
                [
                    new TypeAnalysis
                    {
                        FullName = "CK.Sample.SampleFeature",
                        CSharpName = "CK.Sample.SampleFeature",
                        ResourceGroup = ResourceGroupKind.Package,
                        Configurable = new ConfigurableType( "PartyFeature", "Sample", true ),
                        PerDeployment = ["Party:Address"],
                        Relations = [new TypeRelation( "Requires", "CK.Other.OtherFeature", true )]
                    }
                ]
            }
        };
        var json = Encoding.UTF8.GetString( CatalogJson.Write( a ) );
        json.ShouldNotContain( "\"Locks\"" );
        json.ShouldNotContain( "\"Singleton\"" );
        json.ShouldContain( "\"Role\": \"Model\"" );
        json.ShouldContain( "\"OptOut\": true" );

        var back = CatalogJson.Read( Encoding.UTF8.GetBytes( json ) );
        Encoding.UTF8.GetString( CatalogJson.Write( back ) ).ShouldBe( json );
        back.Types[0].Locks.ShouldBeEmpty();
        back.Types[0].Relations.Single().ShouldBe( new TypeRelation( "Requires", "CK.Other.OtherFeature", true ) );
    }

    [Test]
    public void a_package_without_its_assembly_is_ignored_but_a_tombstone()
    {
        // One package is one assembly of the same name: CK.Meta has none (a meta package), CK.Retired is a tombstone of
        // the profile (its description says what replaces it).
        var root = Path.Combine( TestHelper.TestProjectFolder, "bin", "OneAssemblyTest" );
        if( Directory.Exists( root ) ) Directory.Delete( root, recursive: true );
        var cache = new CatalogCache( root );
        cache.Save( new PackageAnalysis
        {
            PackageId = "CK.Model",
            Version = "1.0.0",
            Assembly = new AssemblyAnalysis { Name = "CK.Model", Role = AssemblyRole.Model }
        } );
        cache.Save( new PackageAnalysis { PackageId = "CK.Meta", Version = "1.0.0" } );
        cache.Save( new PackageAnalysis { PackageId = "CK.Retired", Version = "1.0.0", Description = "Deprecated: CK.Model replaces it." } );
        var profile = """
            {
              "StackUrl": "https://github.com/signature-opensource/CK-Stack",
              "World": "CK",
              "Version": "2026.12.12",
              "IsDeprecated": false,
              "Repositories": [
                { "Url": "https://github.com/signature-opensource/A", "Id": "K-pyHHOdeTo", "Packages": [ "CK.Model@1.0.0", "CK.Meta@1.0.0", "CK.Retired@1.0.0" ] }
              ],
              "Tombstones": [ "CK.Retired" ],
              "Retired": [ "CK.Retired@1.0.0" ]
            }
            """;
        var source = new CatalogSource( PublishedProfile.Parse( Encoding.UTF8.GetBytes( profile ) ),
                                        [new PublishedFeed( "NuGet", "https://api.nuget.org/v3/index.json" )] );
        var catalog = Catalog.Load( TestHelper.Monitor, source, cache ).ShouldNotBeNull();
        catalog.Packages.Select( p => p.PackageId ).ShouldBe( ["CK.Model", "CK.Retired"] );
        catalog.Packages.Single( p => p.PackageId == "CK.Retired" ).IsModel.ShouldBeFalse();
    }

    [Test]
    public void the_cache_keys_by_package_version_and_format()
    {
        var cache = new CatalogCache( Path.Combine( TestHelper.TestProjectFolder, "bin", "CacheTest" ) );
        var path = cache.GetAnalysisPath( "CK.Sample", "1.0.0-Beta" );
        path.ShouldEndWith( Path.Combine( "packages", "ck.sample", $"1.0.0-beta.v{PackageAnalysis.Format}.json" ) );

        if( File.Exists( path ) ) File.Delete( path );
        cache.TryLoad( TestHelper.Monitor, "CK.Sample", "1.0.0-Beta" ).ShouldBeNull();
        cache.Save( new PackageAnalysis { PackageId = "CK.Sample", Version = "1.0.0-Beta" } );
        cache.TryLoad( TestHelper.Monitor, "ck.sample", "1.0.0-beta" ).ShouldNotBeNull().PackageId.ShouldBe( "CK.Sample" );

        File.WriteAllText( path, "not json" );
        cache.TryLoad( TestHelper.Monitor, "CK.Sample", "1.0.0-Beta" ).ShouldBeNull();
        File.Exists( path ).ShouldBeFalse();
    }

    [Test]
    public void the_cache_detects_the_analyses_of_another_format_and_remembers_the_incompatible_workers()
    {
        var root = Path.Combine( TestHelper.TestProjectFolder, "bin", "CacheFormatTest" );
        if( Directory.Exists( root ) ) Directory.Delete( root, true );
        var cache = new CatalogCache( root );
        cache.HasOtherFormat( "CK.Sample", "1.0.0" ).ShouldBeFalse();
        cache.Save( new PackageAnalysis { PackageId = "CK.Sample", Version = "1.0.0" } );
        // Its own format is not another one.
        cache.HasOtherFormat( "CK.Sample", "1.0.0" ).ShouldBeFalse();
        // An analysis written by an analyzer of another format.
        var other = Path.Combine( Path.GetDirectoryName( cache.GetAnalysisPath( "CK.Sample", "2.0.0" ) )!, $"2.0.0.v{PackageAnalysis.Format + 1}.json" );
        File.WriteAllText( other, "{}" );
        cache.HasOtherFormat( "CK.Sample", "2.0.0" ).ShouldBeTrue();
        cache.HasOtherFormat( "CK.Sample", "1.0.0" ).ShouldBeFalse();

        cache.IsIncompatibleWorker( "1.2.3-ci.4" ).ShouldBeFalse();
        cache.SetIncompatibleWorker( "1.2.3-ci.4" );
        cache.IsIncompatibleWorker( "1.2.3-CI.4" ).ShouldBeTrue();
        new CatalogCache( root ).IsIncompatibleWorker( "1.2.3-ci.4" ).ShouldBeTrue();
    }

    [Test]
    public void a_built_worker_project_is_not_built_again_until_its_generated_files_change()
    {
        var folder = Path.Combine( TestHelper.TestProjectFolder, "bin", "StampedWorker" );
        if( Directory.Exists( folder ) ) Directory.Delete( folder, recursive: true );
        var source = CreateSource();
        var analyzer = AnalyzerReference.FromPackage( "1.0.0" );
        Directory.CreateDirectory( folder );
        CatalogWorker.WriteProject( folder, source, [("Some.Package", "1.0.0")], analyzer );
        // The outputs of a build.
        var bin = Path.Combine( folder, "bin", "Release", "net10.0" );
        Directory.CreateDirectory( bin );
        Directory.CreateDirectory( Path.Combine( folder, "obj" ) );
        foreach( var o in (string[])[System.OperatingSystem.IsWindows() ? "CatalogWorker.exe" : "CatalogWorker",
                                     "CatalogWorker.dll", "CatalogWorker.runtimeconfig.json", "CatalogWorker.deps.json"] )
        {
            File.WriteAllText( Path.Combine( bin, o ), "" );
        }
        File.WriteAllText( Path.Combine( folder, "obj", "project.assets.json" ), "{}" );
        CatalogWorker.IsUpToDate( folder, analyzer ).ShouldBeFalse( "Never built." );

        CatalogWorker.WriteBuildStamp( folder );
        CatalogWorker.IsUpToDate( folder, analyzer ).ShouldBeTrue();
        // The analyzer as a project can change without the generated files: it is always built.
        CatalogWorker.IsUpToDate( folder, AnalyzerReference.FromProject( "Some/Worker.csproj" ) ).ShouldBeFalse();

        // A clean removes outputs that the worker needs.
        var deps = Path.Combine( bin, "CatalogWorker.deps.json" );
        File.Delete( deps );
        CatalogWorker.IsUpToDate( folder, analyzer ).ShouldBeFalse();
        File.WriteAllText( deps, "" );
        CatalogWorker.IsUpToDate( folder, analyzer ).ShouldBeTrue();

        // Another version of a package (or of the analyzer) is another project.
        CatalogWorker.WriteProject( folder, source, [("Some.Package", "1.0.1")], analyzer );
        CatalogWorker.IsUpToDate( folder, analyzer ).ShouldBeFalse();
        CatalogWorker.WriteProject( folder, source, [("Some.Package", "1.0.0")], AnalyzerReference.FromPackage( "1.0.1" ) );
        CatalogWorker.IsUpToDate( folder, AnalyzerReference.FromPackage( "1.0.1" ) ).ShouldBeFalse();
    }

    [Test]
    public void the_worker_of_the_analyzer_project_runs_its_own_configuration_reader()
    {
        // A profile's packages depend on its CK.ConfigurationReader: an analyzer built from an exploratory branch
        // ("0.1.1-0.configurator.0.ci.7") sorts below the CI build of the stable line ("0.1.1--ci.1") and NuGet would
        // resolve the profile's reader, which misses the API that the analyzer calls. Its own version is pinned.
        var folder = Path.Combine( TestHelper.TestProjectFolder, "bin", "ReaderPinnedWorker" );
        if( Directory.Exists( folder ) ) Directory.Delete( folder, recursive: true );
        Directory.CreateDirectory( folder );
        var workerProject = Path.Combine( TestHelper.SolutionFolder, "CK.Configurator.Catalog.Worker", "CK.Configurator.Catalog.Worker.csproj" );
        var readerVersion = System.Text.RegularExpressions.Regex.Match( File.ReadAllText( workerProject ), "Include=\"CK.ConfigurationReader\" Version=\"([^\"]+)\"" ).Groups[1].Value;
        readerVersion.ShouldNotBeEmpty();
        CatalogWorker.WriteProject( folder, CreateSource(), [("CK.ConfigurationReader.Engine", "0.1.1--ci.1"), ("CK.ConfigurationReader", "0.1.1--ci.1")],
                                    AnalyzerReference.FromProject( workerProject ) );
        var project = File.ReadAllText( Path.Combine( folder, "CatalogWorker.csproj" ) );
        project.ShouldContain( $"<PackageReference Include=\"CK.ConfigurationReader\" Version=\"[{readerVersion}]\"" );
        project.ShouldNotContain( "Include=\"CK.ConfigurationReader\" Version=\"[0.1.1--ci.1]\"" );
        // The analyzer as a package brings its reader through its dependencies (a published analyzer sorts with the
        // profiles: the newer reader is resolved).
        CatalogWorker.WriteProject( folder, CreateSource(), [("CK.ConfigurationReader", "0.1.1--ci.1")], AnalyzerReference.FromPackage( "1.0.0" ) );
        File.ReadAllText( Path.Combine( folder, "CatalogWorker.csproj" ) ).ShouldNotContain( "Include=\"CK.ConfigurationReader\"" );
    }

    /// <summary>
    /// Restores the packages from the public feeds, builds the worker (with the analyzer project) and runs it.
    /// </summary>
    [Test]
    public async Task analyzing_a_source_Async()
    {
        var bin = Path.Combine( TestHelper.TestProjectFolder, "bin" );
        var cacheRoot = Path.Combine( bin, "Cache" );
        if( Directory.Exists( cacheRoot ) ) Directory.Delete( cacheRoot, recursive: true );
        // A fresh worker folder (a source opened for the first time): it has no "obj" folder yet.
        var workerFolder = Path.Combine( bin, "Worker" );
        if( Directory.Exists( workerFolder ) ) Directory.Delete( workerFolder, recursive: true );
        var cache = new CatalogCache( cacheRoot );
        var source = CreateSource();
        var analyzer = AnalyzerReference.FromProject( Path.Combine( TestHelper.SolutionFolder,
                                                                    "CK.Configurator.Catalog.Worker",
                                                                    "CK.Configurator.Catalog.Worker.csproj" ) );

        (await CatalogWorker.AnalyzeAsync( TestHelper.Monitor, source, cache, Path.Combine( bin, "Worker" ), analyzer )).ShouldBeTrue();

        var catalog = Catalog.Load( TestHelper.Monitor, source, cache ).ShouldNotBeNull();
        catalog.Packages.Count.ShouldBe( 6 );

        // The transport and the HTTP endpoint are party features with per deployment values.
        var transport = catalog.FindConfigurable( "Transport" ).ShouldHaveSingleItem();
        transport.Package.PackageId.ShouldBe( "CK.AppIdentity.TransportLayer" );
        transport.Type.Configurable!.Kind.ShouldBe( "PartyFeature" );
        transport.Type.PerDeployment.ShouldContain( "Party:ListeningAddress" );

        var http = catalog.FindConfigurable( "HttpEndpoint" ).ShouldHaveSingleItem();
        http.Type.PerDeployment.ShouldContain( "Local:Urls" );
        // The documentation of the types (Markdown) and the readme of the packages.
        http.Type.Summary.ShouldNotBeNullOrWhiteSpace();
        http.Package.Readme.ShouldNotBeNullOrWhiteSpace();

        // An option knows its owner (an abstract option base too: it stands for its concrete owners).
        catalog.FindConfigurable( "ForwardedHeaders" ).ShouldHaveSingleItem()
               .Type.OptionOwners.ShouldBe( ["CK.AppIdentity.HttpEndpointFeatureDriver"] );

        // A configurable singleton is a configurable type without activation, and its own model: the model gives the
        // JSON Schema of its section.
        var globalization = catalog.FindSingleton( "Globalization" ).ShouldNotBeNull();
        globalization.Type.FullName.ShouldBe( "CK.Globalization.GlobalizationConfiguration" );
        globalization.Type.Singleton.ShouldBe( "Globalization" );
        var configurable = globalization.Type.Configurable.ShouldNotBeNull();
        configurable.Kind.ShouldBe( "ConfigurableSingleton" );
        configurable.OptOut.ShouldBeFalse();
        catalog.FindSingletonSpecializations( "Globalization" ).ShouldBeEmpty();
        globalization.Type.ConfigurationModel.ShouldBe( "CK.Globalization.GlobalizationConfiguration" );
        var schema = globalization.Type.ConfigurationSchema.ShouldNotBeNull();
        schema["$schema"]!.GetValue<string>().ShouldBe( "https://json-schema.org/draft/2020-12/schema" );
        schema["properties"]!["ActiveCultures"].ShouldNotBeNull();

        // The CKomposable Types: what the engine handles, kept even when they declare nothing else (a service
        // implementation, a Poco, a configuration model). A type may be several of them.
        CKomposableKinds KindsOf( string fullName ) => catalog.Packages.SelectMany( p => p.Types )
                                                              .Single( t => t.FullName == fullName ).Kinds;
        globalization.Type.Kinds.ShouldBe( CKomposableKinds.AutoService | CKomposableKinds.ConfigurationModel );
        KindsOf( "CK.AppIdentity.TransportLayer.TcpSocketTransportTypeService" ).ShouldBe( CKomposableKinds.AutoService );
        KindsOf( "CK.AppIdentity.TransportLayer.ITransportTypeService" ).ShouldBe( CKomposableKinds.AutoService );
        KindsOf( "CK.AppIdentity.TransportLayer.TransportFeatureDriver" ).ShouldBe( CKomposableKinds.AutoService | CKomposableKinds.ResourceGroup );
        KindsOf( "CK.AppIdentity.TransportLayer.TransportConfiguration" ).ShouldBe( CKomposableKinds.ConfigurationModel );
        KindsOf( "CK.AppIdentity.HttpEndpointHostRegistration" ).ShouldBe( CKomposableKinds.RealObject );
        KindsOf( "CK.IO.DynamicConfiguration.IRunPropertyInfo" ).ShouldBe( CKomposableKinds.Poco );

        // The DynamicConfiguration commands are declared (their families are the catalog's work).
        var dynamic = catalog.Packages.Single( p => p.PackageId == "CK.IO.DynamicConfiguration" );
        dynamic.Types.Where( t => t.Command != null ).ShouldNotBeEmpty();

        // A second run has nothing to do.
        (await CatalogWorker.AnalyzeAsync( TestHelper.Monitor, source, cache, Path.Combine( bin, "Worker" ), analyzer )).ShouldBeTrue();

        // The worker as a server: the closure of the transport (the HTTP endpoint is optional: not kept; the key management
        // is required: [Requires<KeyManagementFeatureDriver>]).
        await using var server = (await CatalogWorker.StartServerAsync( TestHelper.Monitor, source, Path.Combine( bin, "Worker" ), analyzer ))
                                    .ShouldNotBeNull();
        var kept = await server.GetClosureAsync( TestHelper.Monitor,
                                                 ["CK.AppIdentity.TransportLayer.TransportFeatureDriver"],
                                                 ["CK.AppIdentity.TransportLayer", "CK.AppIdentity.KeyManagement", "CK.AppIdentity.HttpEndpoint"] );
        kept.ShouldBe( ["CK.AppIdentity.KeyManagement.KeyManagementFeatureDriver", "CK.AppIdentity.TransportLayer.TransportFeatureDriver"] );

        // An error is a null result (the errors are logged); the server goes on.
        (await server.GetClosureAsync( TestHelper.Monitor, ["No.Such.Type"], ["CK.AppIdentity.TransportLayer"] )).ShouldBeNull();
        (await server.GetClosureAsync( TestHelper.Monitor, [], ["CK.AppIdentity.TransportLayer"] )).ShouldBeEmpty();
        server.IsRunning.ShouldBeTrue();

        // The set of an App: every Model of its references is in.
        string[] references = ["CK.AppIdentity.HttpEndpoint", "CK.AppIdentity.TransportLayer"];
        var all = (await server.GetAppSetAsync( TestHelper.Monitor, new AppSetRequest { References = references } )).ShouldNotBeNull();
        all.Kept.ShouldContain( "CK.AppIdentity.HttpEndpoint" );
        all.Kept.ShouldContain( "CK.AppIdentity.TransportLayer" );
        all.Kept.ShouldContain( "CK.AspNet" );
        all.Models.ShouldBe( all.Kept );
        // An excluded package is cut; the exclusions that match nothing are reported.
        var excluded = (await server.GetAppSetAsync( TestHelper.Monitor, new AppSetRequest
        {
            References = references,
            ExcludedPackages = ["CK.AspNet", "CK.Nope"],
            ExcludedTypes = ["CK.AppIdentity.HttpEndpointFeatureDriver, CK.AppIdentity.HttpEndpoint", "No.Such, Nowhere"]
        } )).ShouldNotBeNull();
        excluded.Cut.ShouldBe( ["CK.AspNet"] );
        excluded.UnmatchedExclusions.ShouldBe( ["CK.Nope"] );
        excluded.UnmatchedExcludedTypes.ShouldBe( ["No.Such, Nowhere"] );
        excluded.ExcludedModelTypes.ShouldContain( x => x.Type == "CK.AppIdentity.HttpEndpointFeatureDriver"
                                                        && x.ExcludedBy == "CK.AppIdentity.HttpEndpointFeatureDriver, CK.AppIdentity.HttpEndpoint" );
        // An excluded type excludes what is it (Liskov): a generic definition excludes the specializations of its constructed types.
        var byBase = (await server.GetAppSetAsync( TestHelper.Monitor, new AppSetRequest
        {
            References = references,
            ExcludedTypes = ["CK.AppIdentity.ApplicationIdentityStaticFeatureDriver`1, CK.AppIdentity"]
        } )).ShouldNotBeNull();
        byBase.UnmatchedExcludedTypes.ShouldBeEmpty();
        byBase.ExcludedModelTypes.ShouldContain( x => x.Type == "CK.AppIdentity.HttpEndpointFeatureDriver"
                                                      && x.ExcludedBy == "CK.AppIdentity.ApplicationIdentityStaticFeatureDriver`1, CK.AppIdentity" );
        // An exclusion that removes what a kept type requires: CrisChannelFeatureDriver has [AlsoRegisterType<ICrisCallResult, ...>].
        var broken = (await server.GetAppSetAsync( TestHelper.Monitor, new AppSetRequest
        {
            References = ["CK.AppIdentity.Cris"],
            ExcludedTypes = ["CK.Cris.ICrisCallResult, CK.Cris"]
        } )).ShouldNotBeNull();
        var b = broken.BrokenRequirements.ShouldHaveSingleItem();
        b.Type.ShouldBe( "CK.AppIdentity.Cris.CrisChannelFeatureDriver" );
        b.Relation.ShouldBe( "AlsoRegisterType" );
        b.Target.ShouldBe( "CK.Cris.ICrisCallResult" );
        b.ExcludedBy.ShouldBe( "CK.Cris.ICrisCallResult, CK.Cris" );
    }

    // The plugins of the Cris clients (CK.TypeScript.Cris.CKonf brings CK.Cris.PartyClient.CKonf and CK.Cris.CKonf),
    // [Internal] commands (with their engine: a profile has the engines of its models) and the Angular engine (its
    // contributor builds a client).
    static string PluginsProfile => $$"""
        {
          "StackUrl": "https://github.com/signature-opensource/CK-Stack",
          "World": "CK",
          "Version": "2026.12.23-0.configurator.0.ci.0",
          "IsDeprecated": false,
          "Repositories": [
            { "Url": "https://github.com/signature-opensource/CK-Cris-TypeScript", "Id": "m8JRbf4OATo",
              "Packages": [ "{{FixturePackages.Pin( "CK.TypeScript.Cris.CKonf" )}}" ] },
            { "Url": "https://github.com/signature-opensource/CK-Database", "Id": "lT6oIf2eMlc",
              "Packages": [ "{{FixturePackages.Pin( "CK.SqlServer.Setup.CKonf" )}}", "{{FixturePackages.Pin( "CK.SqlServer.Setup.Engine" )}}" ] },
            { "Url": "https://github.com/signature-opensource/CK-AspNet", "Id": "R-8R-4qqyVc",
              "Packages": [ "{{FixturePackages.Pin( "CK.AppIdentity.HttpEndpoint.CKonf" )}}" ] },
            { "Url": "https://github.com/signature-opensource/CK-TS-Angular", "Id": "m_zHuMrbAd4",
              "Packages": [ "{{FixturePackages.Pin( "CK.TS.Angular.Engine" )}}" ] },
            { "Url": "https://github.com/signature-opensource/CK-AppIdentity-Transport", "Id": "rzheU9-ntBE",
              "Packages": [ "{{FixturePackages.Pin( "CK.AppIdentity.Cris" )}}", "{{FixturePackages.Pin( "CK.AppIdentity.Cris.Engine" )}}" ] }
          ]
        }
        """;

    /// <summary>
    /// The worker of a profile analyzes the sections of an App with the CKonf plugins of the profile, the App configured
    /// as its build does (the projection, the App builder contributors: the type set of its client).
    /// </summary>
    [Test]
    public async Task the_plugins_of_a_profile_analyze_the_frontier_of_a_client_Async()
    {
        var feeds = new List<PublishedFeed>();
        if( FixturePackages.LocalFeed is string local ) feeds.Add( new PublishedFeed( "Local", local ) );
        feeds.Add( new PublishedFeed( "NuGet", "https://api.nuget.org/v3/index.json" ) );
        var source = new CatalogSource( PublishedProfile.Parse( Encoding.UTF8.GetBytes( PluginsProfile ) ), feeds );
        var analyzer = AnalyzerReference.FromProject( Path.Combine( TestHelper.SolutionFolder,
                                                                    "CK.Configurator.Catalog.Worker",
                                                                    "CK.Configurator.Catalog.Worker.csproj" ) );
        var workerFolder = Path.Combine( TestHelper.TestProjectFolder, "bin", "PluginsWorker" );
        await using var server = (await CatalogWorker.StartServerAsync( TestHelper.Monitor, source, workerFolder, analyzer )).ShouldNotBeNull();

        var plugins = (await server.GetPluginsAsync( TestHelper.Monitor )).ShouldNotBeNull();
        plugins.Unavailable.ShouldBeNull();
        plugins.Models.ShouldContain( "CK.Cris.CrisFrontierConfiguration" );

        // The source of a handler of a package: the file and the line of its attribute, by the SourceLink of the package. The
        // parameter identifies the overload; an unknown handler is not found.
        var handler = new HandlerIdentity( "CK.AppIdentity.Cris", "CK.AppIdentity.Cris.KeyEventsHandler", "Handle", "CK.AppIdentity.Cris.IGetKeyEventsQCommand" );
        var sources = (await server.GetHandlerSourcesAsync( TestHelper.Monitor, new HandlerSourcesRequest
        {
            Handlers = [handler, handler with { Parameter = "CK.AppIdentity.Cris.INope" }, handler with { Assembly = "Nope" }]
        } )).ShouldNotBeNull();
        var handlerSource = sources.Sources.ShouldHaveSingleItem();
        handlerSource.Handler.ShouldBe( handler );
        handlerSource.Line.ShouldBeGreaterThan( 1 );
        handlerSource.Path.ShouldBeNull();
        SourceFileUrl.TryParse( handlerSource.Url, out var handlerFile ).ShouldBeTrue();
        handlerFile!.Path.ShouldBe( "CK.AppIdentity.Cris/AnchoredKeyDirectory.cs" );

        // The references of the App: the packages of the worker (the backend sends the closure of its App project).
        var assets = System.Text.Json.Nodes.JsonNode.Parse( File.ReadAllText( Path.Combine( workerFolder, "obj", "project.assets.json" ) ) )!;
        var references = assets["libraries"]!.AsObject().Select( kv => kv.Key[..kv.Key.IndexOf( '/' )] ).ToList();
        const string internalCommand = "CK.AppIdentity.Cris.IGetKeyEventsQCommand, CK.AppIdentity.Cris";
        const string appPath = "AppContexts:Front:App";
        const string clientPath = appPath + ":AppIdentity:Local:PartyClient:Web";
        var configuration = $$"""
            {
              "Domain": "Sample",
              "AppContexts": {
                "Front": {
                  "App": {
                    "AppIdentity": { "Local": { "PartyClient": { "Web": {
                      "TypeScript": true,
                      "NgApp": true,
                      "Cris": { "Frontier": { "Types": [ "{{internalCommand}}" ] } }
                    } } } }
                  }
                }
              }
            }
            """;
        var result = (await server.AnalyzeAsync( TestHelper.Monitor, new AnalyzeRequest
        {
            AppSet = new AppSetRequest { References = references },
            CentralFile = Path.Combine( TestHelper.TestProjectFolder, "bin", "PluginsSolution", "ckonf.jsonc" ),
            Configuration = configuration,
            App = "$Front",
            AppPath = appPath,
            Sections = [new AnalyzedSection { Path = clientPath + ":Cris:Frontier",
                                              Model = "CK.Cris.CrisFrontierConfiguration",
                                              OwnerPath = clientPath + ":Cris",
                                              OwnerModel = "CK.Cris.CrisClientConfiguration" }]
        } )).ShouldNotBeNull();
        result.Skipped.ShouldBeNull();
        var report = result.Reports.ShouldHaveSingleItem();
        report.Path.ShouldBe( clientPath + ":Cris:Frontier" );
        // The command is known (CK.Cris.CKonf) and refused by the client (CK.Cris.PartyClient.CKonf).
        var entry = report.Entries.ShouldHaveSingleItem();
        entry.Path.ShouldBe( clientPath + ":Cris:Frontier:Types:0" );
        entry.State.ShouldBe( "Refused" );
        var problem = report.Problems.ShouldHaveSingleItem();
        problem.Path.ShouldBe( entry.Path );
        problem.Severity.ShouldBe( "Error" );
        problem.Fix.ShouldBe( "RemoveEntry" );
        // The commands of the client: its public ones (the ones of the protocol, without the [Internal] one).
        var commands = report.Previews.Where( p => p.Group == "Commands" ).Select( p => p.Text ).ToList();
        commands.ShouldContain( "CK.Cris.AmbientValues.IAmbientValuesCollectCommand" );
        commands.ShouldNotContain( c => c.Contains( "IGetKeyEventsQCommand" ) );

        // The drawings: the real object of the AppContext and a feature of the party. A real object that the App doesn't have
        // is skipped.
        const string sql = "AppContexts:Front:SqlServer";
        const string endpoint = appPath + ":AppIdentity:Local:HttpEndpoint";
        AnalyzeRequest DrawingRequest( string[] excludedPackages ) => new()
        {
            AppSet = new AppSetRequest { References = references, ExcludedPackages = excludedPackages },
            CentralFile = Path.Combine( TestHelper.TestProjectFolder, "bin", "PluginsSolution", "ckonf.jsonc" ),
            Configuration = """
                {
                  "Domain": "Sample",
                  "AppContexts": {
                    "Front": {
                      "SqlServer": { "DefaultDatabaseConnectionString": { "$SECRET": "Db" }, "Databases": { "histoDB": { "ConnectionString": { "$SECRET": "Histo" } } } },
                      "App": { "AppIdentity": { "Local": { "HttpEndpoint": { "Urls": "http://localhost:5300" } } } }
                    }
                  }
                }
                """,
            App = "$Front",
            AppPath = appPath,
            Sections = [new AnalyzedSection { Path = sql, Model = "CK.Setup.SqlServerConfiguration" },
                        new AnalyzedSection { Path = endpoint, Model = "CK.AppIdentity.HttpEndpointConfiguration" }]
        };
        var drawn = (await server.AnalyzeAsync( TestHelper.Monitor, DrawingRequest( [] ) )).ShouldNotBeNull();
        drawn.Skipped.ShouldBeNull();
        drawn.Reports.Select( r => r.Path ).ShouldBe( [sql, endpoint] );
        var database = drawn.Reports[0].Drawing.ShouldNotBeNull();
        (database.Shape, database.Text, database.Size).ShouldBe( ("Database", "SQL Server", "Medium") );
        database.Items.Select( i => (i.Shape, i.Text, i.Path) ).ShouldBe( [("Database", "db", sql + ":DefaultDatabaseConnectionString"),
                                                                          ("Database", "histoDB", sql + ":Databases:histoDB")] );
        var web = drawn.Reports[1].Drawing.ShouldNotBeNull();
        (web.Shape, web.Text).ShouldBe( ("Web", "http://localhost:5300") );
        drawn = (await server.AnalyzeAsync( TestHelper.Monitor, DrawingRequest( ["CK.SqlServer.Setup.Model"] ) )).ShouldNotBeNull();
        drawn.Reports.Select( r => r.Path ).ShouldBe( [endpoint] );

        // The effective section (DF1): the plugin sees the values of the "Defaults", in a section that is written, true or
        // not written. The nearest level wins, the central "Defaults:App" is the farthest. Turned off: not analyzed.
        (await DrawEndpointAsync( """{ "HttpEndpoint": {} }""" )).ShouldBe( "http://near" );
        (await DrawEndpointAsync( """{ "HttpEndpoint": true }""" )).ShouldBe( "http://near" );
        (await DrawEndpointAsync( "{}" )).ShouldBe( "http://near" );
        (await DrawEndpointAsync( """{ "HttpEndpoint": { "Urls": "http://own" } }""" )).ShouldBe( "http://own" );
        (await DrawEndpointAsync( "{}", nearUrls: "" )).ShouldBe( "http://central" );
        (await DrawEndpointAsync( """{ "HttpEndpoint": false }""" )).ShouldBeNull();

        async Task<string?> DrawEndpointAsync( string local, string nearUrls = "\"Urls\": \"http://near\"" )
        {
            var request = new AnalyzeRequest
            {
                AppSet = new AppSetRequest { References = references },
                CentralFile = Path.Combine( TestHelper.TestProjectFolder, "bin", "PluginsSolution", "ckonf.jsonc" ),
                Configuration = $$"""
                    {
                      "Domain": "Sample",
                      "Defaults": { "App": { "AppIdentity": { "Defaults": { "HttpEndpoint": { "Urls": "http://central" } } } } },
                      "AppContexts": { "Front": { "App": { "AppIdentity": { "Defaults": { "HttpEndpoint": { {{nearUrls}} } }, "Local": {{local}} } } } }
                    }
                    """,
                App = "$Front",
                AppPath = appPath,
                Sections = [new AnalyzedSection { Path = endpoint, Model = "CK.AppIdentity.HttpEndpointConfiguration", IsInherited = true,
                                                  Levels = [appPath + ":AppIdentity:Defaults:HttpEndpoint"] }]
            };
            var r = (await server.AnalyzeAsync( TestHelper.Monitor, request )).ShouldNotBeNull();
            r.Skipped.ShouldBeNull();
            return r.Reports.SingleOrDefault()?.Drawing.ShouldNotBeNull().Text;
        }

        // A configuration that doesn't project skips the App (the checker reports why): the server goes on.
        var skipped = (await server.AnalyzeAsync( TestHelper.Monitor, new AnalyzeRequest
        {
            AppSet = new AppSetRequest { References = references },
            CentralFile = Path.Combine( TestHelper.TestProjectFolder, "bin", "PluginsSolution", "ckonf.jsonc" ),
            Configuration = """{ "AppContexts": { "Front": { "App": {} } }, "Nope": true }""",
            App = "$Front",
            AppPath = appPath
        } )).ShouldNotBeNull();
        skipped.Skipped.ShouldNotBeNull();
        skipped.Reports.ShouldBeEmpty();
    }

    [Test]
    public void the_package_sources_of_a_solution_are_read_up_to_a_clear()
    {
        var root = Path.Combine( TestHelper.TestProjectFolder, "bin", "SourcesTest" );
        if( Directory.Exists( root ) ) Directory.Delete( root, true );
        var solution = Path.Combine( root, "Parent", "Solution" );
        Directory.CreateDirectory( solution );
        File.WriteAllText( Path.Combine( root, "nuget.config" ), """
            <configuration><packageSources><add key="Above" value="https://above/index.json" /></packageSources></configuration>
            """ );
        File.WriteAllText( Path.Combine( root, "Parent", "NuGet.Config" ), """
            <configuration><packageSources><clear /><add key="Feed" value="https://parent/index.json" /><add key="Local" value="../Feed" /></packageSources></configuration>
            """ );
        File.WriteAllText( Path.Combine( solution, "nuget.config" ), """
            <configuration><packageSources><add key="Feed" value="https://solution/index.json" /></packageSources></configuration>
            """ );
        CatalogWorker.ReadSolutionSources( solution ).ShouldBe( [("Feed", "https://solution/index.json"),
                                                                 ("Local", Path.GetFullPath( Path.Combine( root, "Feed" ) ))] );
    }

    [Test]
    public void the_closure_of_a_project_follows_references_written_with_backslashes()
    {
        // Visual Studio writes ..\B\B.csproj: on Linux the referenced project was missed, so the local code worker built it in
        // Debug over the outputs of the repository's build (NU5026 at the pack of CK-Configurator).
        var root = Path.GetFullPath( Path.Combine( TestHelper.TestProjectFolder, "bin", "ProjectClosure" ) );
        if( Directory.Exists( root ) ) Directory.Delete( root, recursive: true );
        Directory.CreateDirectory( Path.Combine( root, "A" ) );
        Directory.CreateDirectory( Path.Combine( root, "B" ) );
        var a = Path.Combine( root, "A", "A.csproj" );
        var b = Path.Combine( root, "B", "B.csproj" );
        File.WriteAllText( a, """<Project><ItemGroup><ProjectReference Include="..\B\B.csproj" /></ItemGroup></Project>""" );
        File.WriteAllText( b, "<Project />" );
        // The closure holds full paths (compared with MSBuild's %(FullPath)): on Windows, '\' only.
        CatalogWorker.GetProjectClosure( a ).ShouldBe( [Path.GetFullPath( a ), Path.GetFullPath( b )] );
    }

    /// <summary>
    /// The local code of an AppContext: a solution with an App project that references a local project, analyzed by the
    /// worker of its local code (built with the analyzer project).
    /// </summary>
    [Test]
    public async Task analyzing_the_local_code_of_an_AppContext_Async()
    {
        var bin = Path.Combine( TestHelper.TestProjectFolder, "bin" );
        var solution = Path.Combine( bin, "LocalSolution" );
        if( Directory.Exists( solution ) ) Directory.Delete( solution, recursive: true );
        var source = CreateSource();
        Directory.CreateDirectory( Path.Combine( solution, "LocalApp" ) );
        Directory.CreateDirectory( Path.Combine( solution, "LocalLib" ) );
        File.WriteAllText( Path.Combine( solution, "Directory.Build.props" ), "<Project />" );
        File.WriteAllText( Path.Combine( solution, "Directory.Build.targets" ), "<Project />" );
        File.WriteAllText( Path.Combine( solution, "nuget.config" ), $$"""
            <configuration>
              <packageSources>
                <clear />
            {{source.Feeds.Select( f => $"""    <add key="{f.Name}" value="{f.Url}" />""" ).Concatenate( System.Environment.NewLine )}}
              </packageSources>
            </configuration>
            """ );
        File.WriteAllText( Path.Combine( solution, "LocalLib", "LocalLib.csproj" ), $$"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><GenerateDocumentationFile>true</GenerateDocumentationFile></PropertyGroup>
              <ItemGroup><PackageReference Include="CK.Globalization.Abstractions" Version="{{FixturePackages.GetVersion( "CK.Globalization.Abstractions" )}}" /></ItemGroup>
            </Project>
            """ );
        File.WriteAllText( Path.Combine( solution, "LocalLib", "LibConfiguration.cs" ), """
            using CK.Core;
            namespace LocalLib;
            /// <summary>
            /// The settings of the library.
            /// </summary>
            [ConfigurableSingleton( "LibSettings" )]
            public sealed class LibConfiguration : IConfigurableSingletonAutoService
            {
                /// <summary>
                /// Gets the level.
                /// </summary>
                public int Level { get; init; }
            }
            """ );
        File.WriteAllText( Path.Combine( solution, "LocalApp", "LocalApp.csproj" ), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies></PropertyGroup>
              <ItemGroup><ProjectReference Include="..\LocalLib\LocalLib.csproj" /></ItemGroup>
            </Project>
            """ );
        File.WriteAllText( Path.Combine( solution, "LocalApp", "DemoConfiguration.cs" ), """
            using CK.Core;
            namespace LocalApp;
            [ConfigurableSingleton( "Demo" )]
            public sealed class DemoConfiguration : IConfigurableSingletonAutoService
            {
                public string? Name { get; init; }
            }
            """ );
        // A service that declares nothing for the configurator: a CKomposable Type all the same.
        File.WriteAllText( Path.Combine( solution, "LocalApp", "DemoService.cs" ), """
            using CK.Core;
            namespace LocalApp;
            public sealed class DemoService : ISingletonAutoService
            {
            }
            """ );
        var analyzer = AnalyzerReference.FromProject( Path.Combine( TestHelper.SolutionFolder,
                                                                    "CK.Configurator.Catalog.Worker",
                                                                    "CK.Configurator.Catalog.Worker.csproj" ) );
        var worker = Path.Combine( bin, "LocalWorker" );
        string[] apps = [Path.Combine( solution, "LocalApp", "LocalApp.csproj" )];
        string[] local = ["LocalApp", "LocalLib"];
        var analysis = (await CatalogWorker.AnalyzeLocalAsync( TestHelper.Monitor, source, solution, apps, local, worker, analyzer )).ShouldNotBeNull();
        analysis.Assemblies.Select( a => a.Analysis.Name ).ShouldBe( local );
        analysis.Assemblies.ShouldAllBe( a => a.Analysis.Role == AssemblyRole.Model );
        analysis.Assemblies[0].Analysis.Types.Where( t => t.Kinds != CKomposableKinds.None ).Select( t => t.FullName )
                .ShouldBe( ["LocalApp.DemoConfiguration", "LocalApp.DemoService"] );
        analysis.Assemblies[0].Analysis.Types.Single( t => t.FullName == "LocalApp.DemoService" ).Kinds.ShouldBe( CKomposableKinds.AutoService );

        // The analysis round trips.
        var back = CatalogJson.ReadLocal( CatalogJson.WriteLocal( analysis ) );
        back.Assemblies.Select( a => a.Mvid ).ShouldBe( analysis.Assemblies.Select( a => a.Mvid ) );
        back.Date.ShouldBe( analysis.Date );

        // In a catalog, the local assemblies are pseudo packages.
        var catalog = Catalog.Create( TestHelper.Monitor, source, [] ).WithLocalCode( TestHelper.Monitor, [back] );
        var demo = catalog.FindSingleton( "Demo" ).ShouldNotBeNull();
        demo.Package.IsLocal.ShouldBeTrue();
        demo.Package.PackageId.ShouldBe( "LocalApp" );
        var lib = catalog.FindSingleton( "LibSettings" ).ShouldNotBeNull();
        lib.Package.PackageId.ShouldBe( "LocalLib" );
        lib.Type.Summary.ShouldNotBeNull().ShouldContain( "The settings of the library." );
        lib.Type.ConfigurationSchema.ShouldNotBeNull()["properties"]!["Level"].ShouldNotBeNull();
        // A local type has its local source file (the PDB of a Debug build names it), its configuration model too (itself).
        lib.Type.SourcePath.ShouldBe( Path.GetFullPath( Path.Combine( solution, "LocalLib", "LibConfiguration.cs" ) ) );
        lib.Type.ConfigurationModelSourcePath.ShouldBe( lib.Type.SourcePath );
        demo.Type.SourcePath.ShouldBe( Path.GetFullPath( Path.Combine( solution, "LocalApp", "DemoConfiguration.cs" ) ) );

        // Nothing changed: the analysis is the previous one.
        (await CatalogWorker.AnalyzeLocalAsync( TestHelper.Monitor, source, solution, apps, local, worker, analyzer, previous: back ))
            .ShouldBeSameAs( back );
    }

    /// <summary>
    /// The worker of the local code of an AppContext hosts the CKonf plugins of the profile (LW): it references the
    /// Builder (the App project and the engines) and the packages of the plugins of the worker of the catalog. A local
    /// command in the frontier of a client is known, an [Internal] one is refused. The running worker is kept while the
    /// local code doesn't change, started again when it changes.
    /// </summary>
    [Test]
    public async Task the_worker_of_the_local_code_hosts_the_plugins_Async()
    {
        var feeds = new List<PublishedFeed>();
        if( FixturePackages.LocalFeed is string localFeed ) feeds.Add( new PublishedFeed( "Local", localFeed ) );
        feeds.Add( new PublishedFeed( "NuGet", "https://api.nuget.org/v3/index.json" ) );
        var source = new CatalogSource( PublishedProfile.Parse( Encoding.UTF8.GetBytes( PluginsProfile ) ), feeds );
        var analyzer = AnalyzerReference.FromProject( Path.Combine( TestHelper.SolutionFolder,
                                                                    "CK.Configurator.Catalog.Worker",
                                                                    "CK.Configurator.Catalog.Worker.csproj" ) );
        // The packages of the plugins: the worker of the catalog knows them, with their versions.
        IReadOnlyList<string> pluginPackages;
        await using( var catalogServer = (await CatalogWorker.StartServerAsync( TestHelper.Monitor, source, Path.Combine( TestHelper.TestProjectFolder, "bin", "PluginsWorker" ), analyzer )).ShouldNotBeNull() )
        {
            pluginPackages = (await catalogServer.GetPluginsAsync( TestHelper.Monitor )).ShouldNotBeNull().Packages;
        }
        pluginPackages.ShouldContain( p => p.StartsWith( "CK.Cris.CKonf/", System.StringComparison.OrdinalIgnoreCase ) );
        pluginPackages.ShouldContain( p => p.StartsWith( "CK.Cris.PartyClient.CKonf/", System.StringComparison.OrdinalIgnoreCase ) );

        var bin = Path.Combine( TestHelper.TestProjectFolder, "bin" );
        var solution = Path.Combine( bin, "PluginsLocalSolution" );
        if( Directory.Exists( solution ) ) Directory.Delete( solution, recursive: true );
        Directory.CreateDirectory( Path.Combine( solution, "LocalApp" ) );
        Directory.CreateDirectory( Path.Combine( solution, "Local.Builder" ) );
        File.WriteAllText( Path.Combine( solution, "Directory.Build.props" ), "<Project />" );
        File.WriteAllText( Path.Combine( solution, "Directory.Build.targets" ), "<Project />" );
        File.WriteAllText( Path.Combine( solution, "nuget.config" ), $$"""
            <configuration>
              <packageSources>
                <clear />
            {{feeds.Select( f => $"""    <add key="{f.Name}" value="{f.Url}" />""" ).Concatenate( System.Environment.NewLine )}}
              </packageSources>
            </configuration>
            """ );
        File.WriteAllText( Path.Combine( solution, "LocalApp", "LocalApp.csproj" ), $$"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <ItemGroup><PackageReference Include="CK.AppIdentity.Cris" Version="{{FixturePackages.GetVersion( "CK.AppIdentity.Cris" )}}" /></ItemGroup>
            </Project>
            """ );
        File.WriteAllText( Path.Combine( solution, "LocalApp", "Commands.cs" ), """
            using CK.Cris;
            namespace LocalApp;
            public partial interface ILocalCommand : ICommand { }
            [Internal]
            public partial interface ILocalInternalCommand : ICommand { }
            public class LocalHandler : CK.Core.IAutoService
            {
                [CommandHandler]
                public void Handle( ILocalCommand command ) { }
            }
            """ );
        // The Builder of the AppContext: the App project and the engines (the contributor of the Angular engine builds the client).
        var builder = Path.Combine( solution, "Local.Builder", "Local.Builder.csproj" );
        File.WriteAllText( builder, $$"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <ItemGroup>
                <PackageReference Include="CK.TS.Angular.Engine" Version="{{FixturePackages.GetVersion( "CK.TS.Angular.Engine" )}}" />
                <PackageReference Include="CK.AppIdentity.Cris.Engine" Version="{{FixturePackages.GetVersion( "CK.AppIdentity.Cris.Engine" )}}" />
                <ProjectReference Include="..\LocalApp\LocalApp.csproj" />
              </ItemGroup>
            </Project>
            """ );
        var workerFolder = Path.Combine( bin, "PluginsLocalWorker" );
        string[] local = ["LocalApp"];
        var server = (await CatalogWorker.StartLocalServerAsync( TestHelper.Monitor, source, solution, [builder], pluginPackages, local, workerFolder, analyzer ))
                        .ShouldNotBeNull();
        try
        {
            server.HasPluginPackages.ShouldBeTrue();
            var plugins = (await server.GetPluginsAsync( TestHelper.Monitor )).ShouldNotBeNull();
            plugins.Unavailable.ShouldBeNull();
            plugins.Models.ShouldContain( "CK.Cris.CrisFrontierConfiguration" );

            // The local code is analyzed by the same worker.
            var analysis = (await server.AnalyzeAsync( TestHelper.Monitor )).ShouldNotBeNull();
            analysis.Assemblies.Select( a => a.Analysis.Name ).ShouldBe( local );

            var result = (await server.Server.AnalyzeAsync( TestHelper.Monitor, LocalFrontierRequest( Path.GetDirectoryName( builder )!, local, "LocalApp.ILocalCommand, LocalApp", "LocalApp.ILocalInternalCommand, LocalApp" ) ))
                            .ShouldNotBeNull();
            result.Skipped.ShouldBeNull();
            var report = result.Reports.ShouldHaveSingleItem();
            report.Entries.Select( e => (e.Path[(e.Path.LastIndexOf( ':' ) + 1)..], e.State) ).ShouldBe( [("0", "Known"), ("1", "Refused")] );
            report.Problems.ShouldHaveSingleItem().Fix.ShouldBe( "RemoveEntry" );
            report.Previews.Where( p => p.Group == "Commands" ).Select( p => p.Text ).ShouldContain( t => t.Contains( "ILocalCommand" ) );
            report.Previews.Where( p => p.Group == "Commands" ).Select( p => p.Text ).ShouldNotContain( t => t.Contains( "ILocalInternalCommand" ) );

            // The source of a local handler is its local file, at the line of its attribute.
            var localHandler = new HandlerIdentity( "LocalApp", "LocalApp.LocalHandler", "Handle", "LocalApp.ILocalCommand" );
            var localSource = (await server.Server.GetHandlerSourcesAsync( TestHelper.Monitor, new HandlerSourcesRequest { Handlers = [localHandler], LocalAssemblies = local } ))
                            .ShouldNotBeNull().Sources.ShouldHaveSingleItem();
            localSource.Path.ShouldBe( Path.GetFullPath( Path.Combine( solution, "LocalApp", "Commands.cs" ) ) );
            localSource.Line.ShouldBe( 8 );

            // Nothing changed: the running worker is kept.
            (await CatalogWorker.StartLocalServerAsync( TestHelper.Monitor, source, solution, [builder], pluginPackages, local, workerFolder, analyzer, server ))
                .ShouldBeSameAs( server );

            // The local code changes (the check builds the Builder): the worker is started again, with the new code.
            File.WriteAllText( Path.Combine( solution, "LocalApp", "Other.cs" ), """
                using CK.Cris;
                namespace LocalApp;
                public partial interface IOtherCommand : ICommand { }
                """ );
            await RunDotnetBuildAsync( builder );
            var previous = server;
            server = (await CatalogWorker.StartLocalServerAsync( TestHelper.Monitor, source, solution, [builder], pluginPackages, local, workerFolder, analyzer, previous ))
                        .ShouldNotBeNull();
            server.ShouldNotBeSameAs( previous );
            previous.IsRunning.ShouldBeFalse();
            server.Identity.ShouldNotBe( previous.Identity );
            (await server.AnalyzeAsync( TestHelper.Monitor, analysis )).ShouldNotBeSameAs( analysis );
            result = (await server.Server.AnalyzeAsync( TestHelper.Monitor, LocalFrontierRequest( Path.GetDirectoryName( builder )!, local, "LocalApp.IOtherCommand, LocalApp" ) )).ShouldNotBeNull();
            result.Reports.ShouldHaveSingleItem().Entries.ShouldHaveSingleItem().State.ShouldBe( "Known" );
        }
        finally
        {
            await server.DisposeAsync();
        }

        // Without the packages of the plugins, the worker has no plugins (the editor asks the worker of the catalog).
        await using var noPlugins = (await CatalogWorker.StartLocalServerAsync( TestHelper.Monitor, source, solution, [builder], [], local, workerFolder, analyzer ))
                                        .ShouldNotBeNull();
        noPlugins.HasPluginPackages.ShouldBeFalse();
        (await noPlugins.GetPluginsAsync( TestHelper.Monitor )).ShouldNotBeNull().Models.ShouldBeEmpty();
    }

    // The analysis of the frontier of a client of an App whose local code is in the worker. Its references are the ones of
    // the Builder: the packages that only the plugins of the worker bring are not in the App.
    static AnalyzeRequest LocalFrontierRequest( string builderFolder, string[] local, params string[] types )
    {
        var assets = System.Text.Json.Nodes.JsonNode.Parse( File.ReadAllText( Path.Combine( builderFolder, "obj", "project.assets.json" ) ) )!;
        var references = assets["libraries"]!.AsObject()
                                             .Where( kv => (string?)kv.Value!["type"] == "package" )
                                             .Select( kv => kv.Key[..kv.Key.IndexOf( '/' )] )
                                             .ToList();
        const string appPath = "AppContexts:Front:App";
        const string clientPath = appPath + ":AppIdentity:Local:PartyClient:Web";
        var configuration = $$"""
            {
              "Domain": "Sample",
              "AppContexts": {
                "Front": {
                  "App": {
                    "AppIdentity": { "Local": { "PartyClient": { "Web": {
                      "TypeScript": true,
                      "NgApp": true,
                      "Cris": { "Frontier": { "Types": [ {{types.Select( t => $"\"{t}\"" ).Concatenate( ", " )}} ] } }
                    } } } }
                  }
                }
              }
            }
            """;
        return new AnalyzeRequest
        {
            AppSet = new AppSetRequest { References = references },
            LocalAssemblies = local,
            CentralFile = Path.Combine( TestHelper.TestProjectFolder, "bin", "PluginsLocalSolution", "ckonf.jsonc" ),
            Configuration = configuration,
            App = "$Front",
            AppPath = appPath,
            Sections = [new AnalyzedSection { Path = clientPath + ":Cris:Frontier",
                                              Model = "CK.Cris.CrisFrontierConfiguration",
                                              OwnerPath = clientPath + ":Cris",
                                              OwnerModel = "CK.Cris.CrisClientConfiguration" }]
        };
    }

    // Builds a project in Debug (as the check builds a Builder).
    static async Task RunDotnetBuildAsync( string project )
    {
        var info = new System.Diagnostics.ProcessStartInfo( "dotnet", ["build", project, "-c", "Debug", "-nologo", "-v:q", "-p:CKAppBuilderRunAfterBuild=false"] )
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var process = System.Diagnostics.Process.Start( info ).ShouldNotBeNull();
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        TestHelper.Monitor.Info( await output + await error );
        process.ExitCode.ShouldBe( 0 );
    }

    /// <summary>
    /// Analyzes the local code of a real App: its project file is in the CK_LOCAL_APP environment variable, its local
    /// assemblies in CK_LOCAL_ASSEMBLIES (separated by ';'). The solution is the parent folder of the App's folder with a
    /// nuget.config (or its parents).
    /// </summary>
    [Test]
    [Explicit]
    public async Task analyzing_the_local_code_of_a_real_App_Async()
    {
        var app = System.Environment.GetEnvironmentVariable( "CK_LOCAL_APP" );
        var assemblies = System.Environment.GetEnvironmentVariable( "CK_LOCAL_ASSEMBLIES" );
        Assume.That( app != null && assemblies != null, "The CK_LOCAL_APP and CK_LOCAL_ASSEMBLIES environment variables are not set." );
        var local = assemblies!.Split( ';', System.StringSplitOptions.RemoveEmptyEntries | System.StringSplitOptions.TrimEntries );
        var analyzer = AnalyzerReference.FromProject( Path.Combine( TestHelper.SolutionFolder,
                                                                    "CK.Configurator.Catalog.Worker",
                                                                    "CK.Configurator.Catalog.Worker.csproj" ) );
        var worker = Path.Combine( TestHelper.TestProjectFolder, "bin", "RealLocalWorker" );
        var analysis = (await CatalogWorker.AnalyzeLocalAsync( TestHelper.Monitor, CreateSource(), Path.GetDirectoryName( Path.GetDirectoryName( app! ) )!, [app!], local, worker, analyzer ))
                        .ShouldNotBeNull();
        analysis.Assemblies.Select( a => a.Analysis.Name ).ShouldBe( local );
        foreach( var a in analysis.Assemblies )
        {
            TestHelper.Monitor.Info( $"{a.Analysis.Name} ({a.Analysis.Role}): '{a.Analysis.Types.Where( t => t.Configurable != null ).Select( t => t.Configurable!.Name ).Concatenate( "', '" )}', {a.Analysis.Types.Count( t => t.Command != null )} command(s)." );
        }
    }

    /// <summary>
    /// Analyzes a whole published profile: its path is in the CK_CATALOG_PROFILE environment variable (a profile of
    /// the Published folder of a Stack). The analyses go to the default cache.
    /// </summary>
    [Test]
    [Explicit]
    public async Task analyzing_a_whole_profile_Async()
    {
        var profilePath = System.Environment.GetEnvironmentVariable( "CK_CATALOG_PROFILE" );
        Assume.That( profilePath, Is.Not.Null, "The CK_CATALOG_PROFILE environment variable is not set." );
        var profile = PublishedProfile.Parse( File.ReadAllBytes( profilePath! ) );
        // The feeds of the profile when it has some.
        var source = new CatalogSource( profile, profile.Feeds.Length > 0 ? null : CreateSource().Feeds );
        var cache = new CatalogCache( CatalogCache.DefaultRoot );
        var analyzer = AnalyzerReference.FromProject( Path.Combine( TestHelper.SolutionFolder,
                                                                    "CK.Configurator.Catalog.Worker",
                                                                    "CK.Configurator.Catalog.Worker.csproj" ) );
        var worker = Path.Combine( CatalogCache.DefaultRoot, "sources", profile.World.FullName, profile.Version.ToString() );
        (await CatalogWorker.AnalyzeAsync( TestHelper.Monitor, source, cache, worker, analyzer )).ShouldBeTrue();
        var catalog = Catalog.Load( TestHelper.Monitor, source, cache ).ShouldNotBeNull();
        TestHelper.Monitor.Info( $"{catalog.Packages.Count} packages, configurable types: '{catalog.ConfigurableNames.Order().Concatenate( "', '" )}'." );
        var byExposure = catalog.Commands.Values.GroupBy( c => c.Exposure ).Select( g => $"{g.Key}: {g.Count()}" );
        TestHelper.Monitor.Info( $"{catalog.Commands.Count} commands ({byExposure.Concatenate()}), "
                                 + $"{catalog.Commands.Values.Count( c => c.Interfaces.Select( i => i.Package ).Distinct().Count() > 1 )} extended by another package." );
        // An [Internal] command of CK.AppIdentity.Cris (when the profile has it).
        if( catalog.FindCommandByInterface( "CK.AppIdentity.Cris.IGetKeyEventsQCommand" ) is { } keyEvents )
        {
            keyEvents.Exposure.ShouldBe( "Internal" );
        }
        // The abstractions of a party component (when the profile has CK.TS.Angular): NgApp is the web build and the
        // TypeScript framework of its client.
        if( catalog.FindType( "CK.TS.Angular.NgAppClientFeature" )?.Type is { } ngApp )
        {
            ngApp.Abstractions.ShouldBe( ["CK.AppIdentity.IWebAppBuild", "CK.TypeScript.ITypeScriptFramework"] );
            ngApp.Relations.ShouldContain( r => r.Kind == "Requires" && r.Target == "CK.TypeScript.TypeScriptClientFeature" );
            // The spaces (when the profile has them): NgApp covers the Angular space and the TypeScript space that it
            // extends; an Angular package is in both, a TypeScript package in the TypeScript one.
            if( ngApp.Configurable!.Space != null )
            {
                ngApp.Configurable.Space.ShouldBe( ["CK.TS.Angular.INgAppSpaceKindAttribute", "CK.TypeScript.ITypeScriptSpaceKindAttribute"] );
                catalog.FindType( "CK.TypeScript.TypeScriptClientFeature" ).ShouldNotBeNull().Type.Configurable!.Space
                       .ShouldBe( ["CK.TypeScript.ITypeScriptSpaceKindAttribute"] );
                catalog.FindType( "CK.Ng.Cris.AspNet.CrisAspNetPackage" )?.Type.Spaces
                       .ShouldBe( ["CK.TS.Angular.INgAppSpaceKindAttribute", "CK.TypeScript.ITypeScriptSpaceKindAttribute"] );
                catalog.FindType( "CK.Cris.AspNet.Authentication.CrisAspNetAuthenticationPackage" )?.Type.Spaces
                       .ShouldBe( ["CK.TypeScript.ITypeScriptSpaceKindAttribute"] );
            }
        }
        // The declarations of the engines (when the profile has the AppIdentity engine).
        var centralKeys = catalog.Packages.SelectMany( p => (p.Assembly?.CentralKeys ?? []).Select( k => $"{p.PackageId}:{k.Key}" ) );
        TestHelper.Monitor.Info( $"Central keys: '{centralKeys.Concatenate( "', '" )}'." );
        var partyKeys = catalog.Packages.SelectMany( p => (p.Assembly?.PerDeployment ?? []).Select( k => $"{p.PackageId}:{k}" ) );
        TestHelper.Monitor.Info( $"Party values per deployment: '{partyKeys.Concatenate( "', '" )}'." );
        if( catalog.Packages.FirstOrDefault( p => p.PackageId == "CK.AppIdentity.HttpEndpoint" ) == null ) return;

        // The Hosting client feature requires the HTTP endpoint and a IWebAppBuild (a single abstraction).
        await using var server = (await CatalogWorker.StartServerAsync( TestHelper.Monitor, source, worker, analyzer )).ShouldNotBeNull();
        var kept = (await server.GetClosureAsync( TestHelper.Monitor,
                                                  ["CK.TypeScript.HostingClientFeature"],
                                                  ["CK.TS.AspNet.Clients", "CK.AppIdentity.HttpEndpoint", "CK.AppIdentity.PartyClient", "CK.TS.Angular", "CK.TypeScript"] ))
                    .ShouldNotBeNull();
        TestHelper.Monitor.Info( $"Closure of the Hosting client feature: '{kept.Concatenate( "', '" )}'." );
        kept.ShouldContain( "CK.TypeScript.HostingClientFeature" );
        kept.ShouldContain( "CK.AppIdentity.HttpEndpointFeatureDriver" );
        kept.ShouldNotContain( "CK.AppIdentity.ForwardedHeadersOption" );
    }
}
