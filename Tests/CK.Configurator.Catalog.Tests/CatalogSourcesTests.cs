using CK.Core;
using CK.Packaging.Abstractions;
using NUnit.Framework;
using Shouldly;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.Configurator.Catalog.Tests;

[TestFixture]
public class CatalogSourcesTests
{
    [TestCase( "https://github.com/signature-opensource/CK-Stack",
               "https://github.com/signature-opensource/CK-Stack",
               "https://raw.githubusercontent.com/signature-opensource/CK-Stack/main/Published/index.json" )]
    [TestCase( "https://github.com/signature-opensource/CK-Stack.git/",
               "https://github.com/signature-opensource/CK-Stack",
               "https://raw.githubusercontent.com/signature-opensource/CK-Stack/main/Published/index.json" )]
    [TestCase( "https://github.com/signature-opensource/CK-Stack/tree/main/@net8",
               "https://github.com/signature-opensource/CK-Stack/tree/main/@net8",
               "https://raw.githubusercontent.com/signature-opensource/CK-Stack/main/@net8/Published/index.json" )]
    [TestCase( "https://github.com/signature-opensource/CK-Stack/tree/main/net8", null, null )]
    [TestCase( "https://github.com/signature-opensource/CK-Stack/tree/develop/@net8", null, null )]
    [TestCase( "https://gitlab.com/signature-opensource/CK-Stack", null, null )]
    [TestCase( "https://github.com/signature-opensource", null, null )]
    public void a_World_on_GitHub( string world, string? canonical, string? indexUrl )
    {
        if( canonical == null )
        {
            CatalogWorld.TryParse( world, out _ ).ShouldBeFalse();
            return;
        }
        var w = CatalogWorld.Parse( world );
        w.ToString().ShouldBe( canonical );
        w.IsLocal.ShouldBeFalse();
        w.GetLocation( "index.json" ).ShouldBe( indexUrl );
        CatalogWorld.Parse( w.ToString() ).ShouldBe( w );
    }

    [Test]
    public async Task the_local_profile_is_the_one_of_the_Stack_of_the_World_that_holds_the_folder_Async()
    {
        var root = Path.GetFullPath( Path.Combine( TestHelper.TestProjectFolder, "bin", "LocalProfileStack" ) );
        if( Directory.Exists( root ) ) Directory.Delete( root, recursive: true );
        var stackRepository = Path.Combine( root, ".PublicStack" );
        Directory.CreateDirectory( Path.Combine( stackRepository, ".git" ) );
        File.WriteAllText( Path.Combine( stackRepository, ".git", "config" ), """
            [core]
            	bare = false
            [remote "origin"]
            	url = https://github.com/signature-opensource/CK-Stack.git
            	fetch = +refs/heads/*:refs/remotes/origin/*
            """ );
        var solution = Path.Combine( root, "Sample", "Shop" );
        Directory.CreateDirectory( solution );
        var local = Path.Combine( stackRepository, "$Local", "LocalProfile.json" );

        // A GitHub World: the "origin" of the Stack repository above the folder names it; an LTS World has its own file.
        CatalogSources.GetLocalProfilePath( CatalogWorld.Parse( "https://github.com/signature-opensource/CK-Stack" ), solution ).ShouldBe( local );
        CatalogSources.GetLocalProfilePath( CatalogWorld.Parse( "https://github.com/signature-opensource/CK-Stack/tree/main/@net8" ), solution )
            .ShouldBe( Path.Combine( stackRepository, "$Local", "@net8", "LocalProfile.json" ) );
        // A local World: its folder is the Stack repository.
        CatalogSources.GetLocalProfilePath( CatalogWorld.Parse( stackRepository ), solution ).ShouldBe( local );
        // Another Stack, or a folder out of any Stack: no local profile.
        CatalogSources.GetLocalProfilePath( CatalogWorld.Parse( "https://github.com/signature-opensource/Other-Stack" ), solution ).ShouldBeNull();
        CatalogSources.GetLocalProfilePath( CatalogWorld.Parse( "https://github.com/signature-opensource/CK-Stack" ), Path.GetTempPath() ).ShouldBeNull();

        // Not built yet: none. Built: it is read each time (never kept).
        var world = CatalogWorld.Parse( "https://github.com/signature-opensource/CK-Stack" );
        (await CatalogSources.ReadLocalProfileAsync( TestHelper.Monitor, world, solution )).ShouldBeNull();
        Directory.CreateDirectory( Path.GetDirectoryName( local )! );
        File.WriteAllText( local, LocalProfileText( "2026.12.11-0.local.0.ci.0" ) );
        (await CatalogSources.ReadLocalProfileAsync( TestHelper.Monitor, world, solution )).ShouldNotBeNull().Version.ToString().ShouldBe( "2026.12.11-0.local.0.ci.0" );
        File.WriteAllText( local, LocalProfileText( "2026.12.11-0.local.0.ci.1" ) );
        (await CatalogSources.ReadLocalProfileAsync( TestHelper.Monitor, world, solution )).ShouldNotBeNull().Version.ToString().ShouldBe( "2026.12.11-0.local.0.ci.1" );
        // An unreadable file: a warning, none.
        File.WriteAllText( local, "{" );
        (await CatalogSources.ReadLocalProfileAsync( TestHelper.Monitor, world, solution )).ShouldBeNull();

        static string LocalProfileText( string version ) => $$"""
            {
              "StackUrl": "https://github.com/signature-opensource/CK-Stack",
              "World": "CK",
              "Version": "{{version}}",
              "IsDeprecated": false,
              "Repositories": [ { "Url": "https://github.com/signature-opensource/CK-Sample", "Id": "19avtIQaSUE", "Packages": [ "CK.Sample.Model@2.0.0" ] } ],
              "Feeds": [ { "Name": "$Local", "Url": "C:/Stack/.PublicStack/$Local/NuGet" } ]
            }
            """;
    }

    [Test]
    public void a_local_World()
    {
        var stack = Path.GetFullPath( Path.Combine( TestHelper.TestProjectFolder, "bin", "WorldStack" ) );
        Directory.CreateDirectory( Path.Combine( stack, "@net8" ) );
        var w = CatalogWorld.Parse( stack );
        w.IsLocal.ShouldBeTrue();
        w.LTSName.ShouldBeNull();
        w.CachePath.ShouldBeNull();
        w.GetLocation( "explo/uc/v2026.11.23-0.uc.json" ).ShouldBe( Path.Combine( stack, "Published", "explo", "uc", "v2026.11.23-0.uc.json" ) );

        var lts = CatalogWorld.Parse( Path.Combine( stack, "@net8" ) + Path.DirectorySeparatorChar );
        lts.Stack.ShouldBe( stack );
        lts.LTSName.ShouldBe( "@net8" );
        lts.GetLocation( "index.json" ).ShouldBe( Path.Combine( stack, "@net8", "Published", "index.json" ) );

        CatalogWorld.TryParse( Path.Combine( stack, "Nope" ), out _ ).ShouldBeFalse();
    }

    const string _feeds = """
        ,
        "Feeds": [
          { "Name": "NuGet", "Url": "https://api.nuget.org/v3/index.json", "PushQualityFilter": "[papa,stable]" },
          { "Name": "GitHub", "Url": "https://nuget.pkg.github.com/signature-opensource/index.json",
            "PublicReadCredentials": { "UserName": "reader", "Password": "not-a-secret" } }
        ]
        """;

    static string Profile( string version, bool withFeeds ) => $$"""
        {
          "StackUrl": "https://github.com/signature-opensource/CK-Stack",
          "World": "CK",
          "Version": "{{version}}",
          "IsDeprecated": false,
          "Repositories": [
            { "Url": "https://github.com/signature-opensource/CK-AppIdentity", "Id": "19avtIQaSUE",
              "Packages": [ "CK.AppIdentity.PartyClient@3.0.0-0.uc.0.ci.151" ] }
          ]{{(withFeeds ? _feeds : "")}}
        }
        """;

    // The Published folder of a World, as path -> content.
    static readonly Dictionary<string, string> _published = new()
    {
        ["index.json"] = """
            {
              "Alive": {
                "(stable)": [ "2026.10.9" ],
                "explo/uc": [ "2026.11.17-0.uc" ],
                "explo/uc-ci": [ "2026.11.23-0.uc.0.ci.0", "2026.11.22.1-0.uc.0.ci.0" ]
              },
              "Deprecated": {
                "explo/uc-ci": [ "2026.11.22-0.uc.0.ci.0" ],
                "explo/old": [ "2026.9.1-0.old" ]
              },
              "LTSWorlds": [ "@net8" ]
            }
            """,
        ["v2026.10.9.json"] = Profile( "2026.10.9", withFeeds: false ),
        ["explo/uc/v2026.11.17-0.uc.json"] = Profile( "2026.11.17-0.uc", withFeeds: false ),
        ["explo/uc/v2026.11.23-0.uc.0.ci.0.json"] = Profile( "2026.11.23-0.uc.0.ci.0", withFeeds: true ),
        ["explo/uc/v2026.11.22.1-0.uc.0.ci.0.json"] = Profile( "2026.11.22.1-0.uc.0.ci.0", withFeeds: true ),
        ["explo/uc/v2026.11.22-0.uc.0.ci.0.json"] = Profile( "2026.11.22-0.uc.0.ci.0", withFeeds: true ),
        // A profile published before the TimeVersion: its file has its legacy name (2026.9.1 is the 244th day).
        ["explo/old/v2026.244.0-0.old.json"] = Profile( "2026.244.0-0.old", withFeeds: true ),
    };

    static string CreateLocalStack()
    {
        var stack = Path.Combine( TestHelper.TestProjectFolder, "bin", "LocalStack" );
        if( Directory.Exists( stack ) ) Directory.Delete( stack, recursive: true );
        foreach( var (path, content) in _published )
        {
            var file = Path.Combine( stack, "Published", path );
            Directory.CreateDirectory( Path.GetDirectoryName( file )! );
            File.WriteAllText( file, content );
        }
        return stack;
    }

    static async Task CheckListsAsync( CatalogSources sources, CatalogWorld world )
    {
        var branches = (await sources.GetBranchesAsync( TestHelper.Monitor, world )).ShouldNotBeNull();
        branches.Select( b => $"{b.Name}: {b.Latest.Version}" ).ShouldBe( ["stable: 2026.10.9", "explo/uc: 2026.11.23-0.uc.0.ci.0"] );
        branches[0].Latest.HasFeeds.ShouldBeFalse();
        branches[1].Latest.HasFeeds.ShouldBeTrue();

        branches = (await sources.GetBranchesAsync( TestHelper.Monitor, world, includeDeprecated: true )).ShouldNotBeNull();
        branches.Select( b => $"{b.Name}: {b.Latest.Version}{(b.Latest.IsDeprecated ? " (deprecated)" : "")}" )
                .ShouldBe( ["stable: 2026.10.9", "explo/old: 2026.9.1-0.old (deprecated)", "explo/uc: 2026.11.23-0.uc.0.ci.0"] );
        // The legacy profile is read (by its legacy file name).
        branches[1].Latest.HasFeeds.ShouldBeTrue();

        // The regular and CI builds together, the latest first, the deprecated ones hidden by default.
        var profiles = (await sources.GetProfilesAsync( TestHelper.Monitor, world, "explo/uc" )).ShouldNotBeNull();
        profiles.Select( p => $"{p.Version}{(p.Version.IsCI ? " CI" : "")}{(p.HasFeeds ? "" : " (no feeds)")}" )
                .ShouldBe( ["2026.11.23-0.uc.0.ci.0 CI", "2026.11.22.1-0.uc.0.ci.0 CI", "2026.11.17-0.uc (no feeds)"] );
        profiles = (await sources.GetProfilesAsync( TestHelper.Monitor, world, "explo/uc", includeDeprecated: true )).ShouldNotBeNull();
        profiles.Select( p => p.Version.ToString() )
                .ShouldBe( ["2026.11.23-0.uc.0.ci.0", "2026.11.22.1-0.uc.0.ci.0", "2026.11.22-0.uc.0.ci.0", "2026.11.17-0.uc"] );
        profiles.Single( p => p.IsDeprecated ).Version.ToString().ShouldBe( "2026.11.22-0.uc.0.ci.0" );

        (await sources.GetProfilesAsync( TestHelper.Monitor, world, "stable" )).ShouldNotBeNull().Single().Version.ToString().ShouldBe( "2026.10.9" );
        (await sources.GetProfilesAsync( TestHelper.Monitor, world, "" )).ShouldNotBeNull().Count.ShouldBe( 1 );
        (await sources.GetProfilesAsync( TestHelper.Monitor, world, "alpha" )).ShouldNotBeNull().ShouldBeEmpty();
    }

    [Test]
    public async Task a_local_World_lists_its_branches_and_profiles_Async()
    {
        var stack = CreateLocalStack();
        var world = CatalogWorld.Parse( stack );
        using var sources = new CatalogSources();
        await CheckListsAsync( sources, world );

        // The Worlds of the Stack: its default World, then the LTS Worlds that its index names.
        var worlds = (await sources.GetWorldsAsync( TestHelper.Monitor, world )).ShouldNotBeNull();
        worlds.Select( w => w.LTSName ).ShouldBe( [null, "@net8"] );
        worlds[1].ToString().ShouldBe( Path.Combine( world.Stack, "@net8" ) );
        worlds[1].DefaultWorld.ShouldBe( world );

        var source = (await sources.ResolveAsync( TestHelper.Monitor, world, TimeVersion.Parse( "2026.11.23-0.uc.0.ci.0" ) )).ShouldNotBeNull();
        source.Profile.Version.ToString().ShouldBe( "2026.11.23-0.uc.0.ci.0" );
        source.Feeds.Select( f => f.Name ).ShouldBe( ["NuGet", "GitHub"] );
        source.CatalogPackages.Single().PackageId.ShouldBe( "CK.AppIdentity.PartyClient" );

        // The worker's nuget.config has the feeds and the public read credentials.
        var worker = Path.Combine( stack, "Worker" );
        Directory.CreateDirectory( worker );
        CatalogWorker.WriteProject( worker, source, [], AnalyzerReference.FromPackage( "1.0.0" ) );
        var config = File.ReadAllText( Path.Combine( worker, "nuget.config" ) );
        config.ShouldContain( """<add key="GitHub" value="https://nuget.pkg.github.com/signature-opensource/index.json" />""" );
        config.ShouldContain( """<add key="ClearTextPassword" value="not-a-secret" />""" );

        // The profile without feeds can't be a source (unless feeds are given), an unknown version neither.
        var noFeeds = TimeVersion.Parse( "2026.11.17-0.uc" );
        (await sources.ResolveAsync( TestHelper.Monitor, world, noFeeds )).ShouldBeNull();
        (await sources.ResolveAsync( TestHelper.Monitor, world, noFeeds, source.Feeds )).ShouldNotBeNull();
        (await sources.ResolveAsync( TestHelper.Monitor, world, TimeVersion.Parse( "2026.11.24-0.uc" ) )).ShouldBeNull();
    }

    static string Profile( string version, params string[] packages ) => $$"""
        {
          "StackUrl": "https://github.com/signature-opensource/CK-Stack",
          "World": "CK",
          "Version": "{{version}}",
          "IsDeprecated": false,
          "Repositories": [
            { "Url": "https://github.com/signature-opensource/CK-AppIdentity", "Id": "19avtIQaSUE",
              "Packages": [ {{string.Join( ", ", packages.Select( p => $"\"{p}\"" ) )}} ] }
          ]{{_feeds}}
        }
        """;

    // A World whose packages change across its profiles: A changes on explo/uc, B is the stable one, C is new in 12.8.
    static readonly Dictionary<string, string> _versioned = new()
    {
        ["index.json"] = """
            {
              "Alive": {
                "(stable)": [ "2026.10.9" ],
                "explo/uc": [ "2026.12.8-0.uc", "2026.12.4-0.uc" ],
                "explo/uc-ci": [ "2026.12.9-0.uc.0.ci.0" ]
              },
              "Deprecated": {
                "explo/uc": [ "2026.12.1-0.uc" ]
              }
            }
            """,
        ["v2026.10.9.json"] = Profile( "2026.10.9", "A@1.0.0", "B@1.0.0" ),
        ["explo/uc/v2026.12.1-0.uc.json"] = Profile( "2026.12.1-0.uc", "A@2.0.0-0.uc.1", "B@1.0.0" ),
        ["explo/uc/v2026.12.4-0.uc.json"] = Profile( "2026.12.4-0.uc", "A@2.0.0-0.uc.2", "B@1.0.0" ),
        ["explo/uc/v2026.12.8-0.uc.json"] = Profile( "2026.12.8-0.uc", "A@2.0.0-0.uc.2", "B@1.0.0", "C@1.0.0-0.uc.1" ),
        ["explo/uc/v2026.12.9-0.uc.0.ci.0.json"] = Profile( "2026.12.9-0.uc.0.ci.0", "A@2.0.0-0.uc.2.ci.5", "B@1.0.0", "C@1.0.0-0.uc.1" ),
    };

    // A solution's references, as "Id@Version" (Newtonsoft.Json is a third-party package: it is ignored).
    [TestCase( "A@2.0.0-0.uc.2, B@1.0.0, Newtonsoft.Json@13.0.3", "2026.12.8-0.uc" )]
    [TestCase( "A@2.0.0-0.uc.1, B@1.0.0", "2026.12.1-0.uc" )]
    [TestCase( "A@2.0.0-0.uc.2.ci.5, C@1.0.0-0.uc.1", "2026.12.9-0.uc.0.ci.0" )]
    [TestCase( "A@1.0.0", "2026.10.9" )]
    [TestCase( "B@1.0.0", "2026.10.9" )]
    [TestCase( "a@2.0.0-0.uc.2, C@1.0.0-0.uc.1", "2026.12.8-0.uc" )]
    [TestCase( "A@2.0.0-0.uc.3, B@1.0.0", null )]
    [TestCase( "A@2.0.0-0.uc.2, C@1.0.0", null )]
    [TestCase( "Newtonsoft.Json@13.0.3", null )]
    [TestCase( "", null )]
    public async Task the_profile_that_carries_the_versions_of_a_solution_Async( string references, string? expected )
    {
        var stack = Path.Combine( TestHelper.TestProjectFolder, "bin", "VersionedStack" );
        if( Directory.Exists( stack ) ) Directory.Delete( stack, recursive: true );
        foreach( var (path, content) in _versioned )
        {
            var file = Path.Combine( stack, "Published", path );
            Directory.CreateDirectory( Path.GetDirectoryName( file )! );
            File.WriteAllText( file, content );
        }
        var world = CatalogWorld.Parse( stack );
        var refs = references.Split( ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries )
                             .Select( r => r.Split( '@' ) )
                             .Select( r => new PackageInstance( r[0], SVersion.Parse( r[1] ) ) )
                             .ToList();
        using var sources = new CatalogSources();
        var profile = await sources.FindProfileAsync( TestHelper.Monitor, world, refs );
        if( expected == null ) profile.ShouldBeNull();
        else profile.ShouldNotBeNull().Version.ToString().ShouldBe( expected );
    }

    // A profile of a chain: its Stack, World, version, produced packages ("Id@Version"), feeds, upstreams and retired packages.
    static string ChainProfile( string stackUrl, string world, string version, string[] packages, string feeds, string upstreams = "", string retired = "" ) => $$"""
        {
          "StackUrl": "{{stackUrl}}",
          "World": "{{world}}",
          "Version": "{{version}}",
          "IsDeprecated": false,
          "Repositories": [
            { "Url": "{{stackUrl}}-Repository", "Id": "19avtIQaSUE",
              "Packages": [ {{string.Join( ", ", packages.Select( p => $"\"{p}\"" ) )}} ] }
          ],
          "Feeds": [ {{feeds}} ]{{(upstreams.Length > 0 ? $",\n  \"Upstreams\": [ {upstreams} ]" : "")}}{{(retired.Length > 0 ? $",\n  \"Retired\": [ \"{retired}\" ]" : "")}}
        }
        """;

    const string _ckFeeds = """
        { "Name": "NuGet", "Url": "https://api.nuget.org/v3/index.json" },
        { "Name": "GitHub", "Url": "https://nuget.pkg.github.com/signature-opensource/index.json" }
        """;

    // The local Stacks of three Worlds:
    // - CK: 2026.12.17 has been deprecated by a fix (CK.Engine 1.1.0 -> 1.1.1) that published 2026.12.17.2; 2026.12.17.1 is
    //   another publication of the same day (A moved to 1.1.0): it doesn't supersede 2026.12.17.
    // - Auth, aligned on CK: 2026.12.1 on CK 2026.12.10, 2026.12.2 on CK 2026.12.18.
    // - Logistics, aligned on CK (2026.12.20 on 2026.12.18, 2026.12.21 on the deprecated 2026.12.17), on CK and Auth
    //   (2026.12.22: the same CK profile, 2026.12.23: Auth is on another one), and 2026.12.24 produces B, a package of CK.
    static (CatalogWorld CK, CatalogWorld Logistics) CreateChainStacks()
    {
        var root = Path.Combine( TestHelper.TestProjectFolder, "bin", "ChainStacks" );
        if( Directory.Exists( root ) ) Directory.Delete( root, recursive: true );
        var ck = Path.Combine( root, "CK" );
        var auth = Path.Combine( root, "Auth" );
        var logistics = Path.Combine( root, "Logistics" );
        const string ckUrl = "https://github.com/signature-opensource/CK-Stack";
        const string authUrl = "https://github.com/acme/Auth-Stack";
        const string logisticsUrl = "https://github.com/acme/Logistics-Stack";
        Write( ck, "index.json", """{ "Alive": { "(stable)": [ "2026.12.18", "2026.12.17.2", "2026.12.17.1", "2026.12.10" ] }, "Deprecated": { "(stable)": [ "2026.12.17" ] } }""" );
        WriteCK( "2026.12.10", "A@1.0.0", "CK.Engine@1.0.0", "CK.Configurator.Catalog.Worker@1.0.0" );
        WriteCK( "2026.12.17", "A@1.0.0", "CK.Engine@1.1.0", "CK.Configurator.Catalog.Worker@1.0.0" );
        WriteCK( "2026.12.17.1", "A@1.1.0", "CK.Engine@1.1.0", "CK.Configurator.Catalog.Worker@1.0.0" );
        WriteCK( "2026.12.17.2", "A@1.0.0", "CK.Engine@1.1.1", "CK.Configurator.Catalog.Worker@1.0.0" );
        Write( ck, "v2026.12.18.json", ChainProfile( ckUrl, "CK", "2026.12.18", ["A@1.2.0", "B@1.0.0", "CK.Engine@1.2.0", "CK.Configurator.Catalog.Worker@1.1.0"], _ckFeeds, retired: "CK.Old@1.0.0" ) );

        const string authFeeds = """{ "Name": "NuGet", "Url": "https://api.nuget.org/v3/index.json" }""";
        Write( auth, "index.json", """{ "Alive": { "(stable)": [ "2026.12.2", "2026.12.1" ] } }""" );
        Write( auth, "v2026.12.1.json", ChainProfile( authUrl, "Auth", "2026.12.1", ["Z@1.0.0"], authFeeds, Upstream( ck, "CK", "2026.12.10" ) ) );
        Write( auth, "v2026.12.2.json", ChainProfile( authUrl, "Auth", "2026.12.2", ["Z@1.1.0"], authFeeds, Upstream( ck, "CK", "2026.12.18" ) ) );

        // Its GitHub feed has the name of the one of CK.
        const string logisticsFeeds = """
            { "Name": "NuGet", "Url": "https://api.nuget.org/v3/index.json" },
            { "Name": "GitHub", "Url": "https://nuget.pkg.github.com/acme/index.json" }
            """;
        Write( logistics, "index.json", """{ "Alive": { "(stable)": [ "2026.12.24", "2026.12.23", "2026.12.22", "2026.12.21", "2026.12.20" ] } }""" );
        Write( logistics, "v2026.12.20.json", ChainProfile( logisticsUrl, "Logistics", "2026.12.20", ["L@1.0.0"], logisticsFeeds, Upstream( ck, "CK", "2026.12.18" ) ) );
        Write( logistics, "v2026.12.21.json", ChainProfile( logisticsUrl, "Logistics", "2026.12.21", ["L@1.0.1"], logisticsFeeds, Upstream( ck, "CK", "2026.12.17" ) ) );
        Write( logistics, "v2026.12.22.json", ChainProfile( logisticsUrl, "Logistics", "2026.12.22", ["L@1.0.2"], logisticsFeeds,
                                                            Upstream( ck, "CK", "2026.12.18" ) + ", " + Upstream( auth, "Auth", "2026.12.2" ) ) );
        Write( logistics, "v2026.12.23.json", ChainProfile( logisticsUrl, "Logistics", "2026.12.23", ["L@1.0.3"], logisticsFeeds,
                                                            Upstream( ck, "CK", "2026.12.18" ) + ", " + Upstream( auth, "Auth", "2026.12.1" ) ) );
        Write( logistics, "v2026.12.24.json", ChainProfile( logisticsUrl, "Logistics", "2026.12.24", ["L@1.0.4", "B@2.0.0"], logisticsFeeds, Upstream( ck, "CK", "2026.12.18" ) ) );
        return (CatalogWorld.Parse( ck ), CatalogWorld.Parse( logistics ));

        void WriteCK( string version, params string[] packages ) => Write( ck, $"v{version}.json", ChainProfile( ckUrl, "CK", version, packages, _ckFeeds ) );

        // A local Stack is a "file:" URL.
        static string Upstream( string stack, string world, string version ) => $$"""{ "StackUrl": "{{new Uri( stack ).AbsoluteUri}}", "World": "{{world}}", "Version": "{{version}}" }""";

        static void Write( string stack, string path, string content )
        {
            var file = Path.Combine( stack, "Published", path );
            Directory.CreateDirectory( Path.GetDirectoryName( file )! );
            File.WriteAllText( file, content );
        }
    }

    [Test]
    public async Task the_source_of_a_downstream_World_has_the_packages_of_its_upstream_profiles_Async()
    {
        var (ck, logistics) = CreateChainStacks();
        using var sources = new CatalogSources();

        var s = (await sources.ResolveAsync( TestHelper.Monitor, logistics, TimeVersion.Parse( "2026.12.20" ) )).ShouldNotBeNull();
        s.Chain.Upstreams.Select( p => p.ToString() ).ShouldBe( ["CK/v2026.12.18"] );
        s.Chain.ToString().ShouldBe( "Logistics/v2026.12.20 on CK/v2026.12.18" );
        // Every package of the upstream profile is in the catalog (not only the ones Logistics consumes), the worker is the
        // one of CK.
        s.CatalogPackages.Select( p => $"{p.PackageId}@{p.Version}" ).ShouldBe( ["A@1.2.0", "B@1.0.0", "CK.Engine@1.2.0", "L@1.0.0"] );
        s.Worker.ShouldNotBeNull().Version.ToString().ShouldBe( "1.1.0" );
        s.Chain.IsUpstreamPackage( "a" ).ShouldBeTrue();
        s.Chain.IsUpstreamPackage( "L" ).ShouldBeFalse();
        s.Chain.GetProducer( "CK.Engine" ).ShouldNotBeNull().World.FullName.ShouldBe( "CK" );
        s.Chain.TryGetRetired( "CK.Old", out var tombstone ).ShouldBeTrue();
        tombstone.Version.ToString().ShouldBe( "1.0.0" );
        // The feeds of Logistics, then the ones of CK that are not there: its GitHub feed is renamed.
        s.Feeds.Select( f => $"{f.Name} {f.Url}" ).ShouldBe( ["NuGet https://api.nuget.org/v3/index.json",
                                                             "GitHub https://nuget.pkg.github.com/acme/index.json",
                                                             "CK-GitHub https://nuget.pkg.github.com/signature-opensource/index.json"] );
        // The versions of a solution are checked against the upstream packages too.
        s.Chain.Carries( [new PackageInstance( "L", SVersion.Parse( "1.0.0" ) ), new PackageInstance( "A", SVersion.Parse( "1.2.0" ) ), new PackageInstance( "Newtonsoft.Json", SVersion.Parse( "13.0.3" ) )] ).ShouldBeTrue();
        s.Chain.Carries( [new PackageInstance( "L", SVersion.Parse( "1.0.0" ) ), new PackageInstance( "A", SVersion.Parse( "1.0.0" ) )] ).ShouldBeFalse();

        // A deprecated upstream profile is followed to the one that superseded it (not to the other publication of its day).
        var chain = (await sources.ResolveAsync( TestHelper.Monitor, logistics, TimeVersion.Parse( "2026.12.21" ) )).ShouldNotBeNull().Chain;
        chain.Upstreams.Select( p => p.ToString() ).ShouldBe( ["CK/v2026.12.17.2"] );
        chain.ProducedPackages["CK.Engine"].Version.ToString().ShouldBe( "1.1.1" );

        // Two upstream Worlds aligned on the same CK profile: CK is there once, the closest first.
        chain = (await sources.ResolveAsync( TestHelper.Monitor, logistics, TimeVersion.Parse( "2026.12.22" ) )).ShouldNotBeNull().Chain;
        chain.Upstreams.Select( p => p.ToString() ).ShouldBe( ["CK/v2026.12.18", "Auth/v2026.12.2"] );

        // A diamond (Auth is on another CK profile) and a package produced twice are errors: no winner is picked.
        using( TestHelper.Monitor.CollectEntries( out var errors, LogLevelFilter.Error ) )
        {
            (await sources.ResolveAsync( TestHelper.Monitor, logistics, TimeVersion.Parse( "2026.12.23" ) )).ShouldBeNull();
            errors.ShouldContain( e => e.Text.Contains( "already have 'CK/v2026.12.18'" ) );
            (await sources.ResolveAsync( TestHelper.Monitor, logistics, TimeVersion.Parse( "2026.12.24" ) )).ShouldBeNull();
            errors.ShouldContain( e => e.Text.Contains( "The package 'B' is produced by 'Logistics/v2026.12.24' (2.0.0) and by 'CK/v2026.12.18' (1.0.0)" ) );
        }

        // The profile that carries the versions of a solution: its upstream profiles must carry the upstream references.
        var found = await sources.FindProfileAsync( TestHelper.Monitor, logistics, [new PackageInstance( "L", SVersion.Parse( "1.0.0" ) ), new PackageInstance( "A", SVersion.Parse( "1.2.0" ) )] );
        found.ShouldNotBeNull().Version.ToString().ShouldBe( "2026.12.20" );
        (await sources.FindProfileAsync( TestHelper.Monitor, logistics, [new PackageInstance( "L", SVersion.Parse( "1.0.0" ) ), new PackageInstance( "A", SVersion.Parse( "1.0.0" ) )] )).ShouldBeNull();
        found = await sources.FindProfileAsync( TestHelper.Monitor, logistics, [new PackageInstance( "L", SVersion.Parse( "1.0.1" ) ), new PackageInstance( "CK.Engine", SVersion.Parse( "1.1.1" ) )] );
        found.ShouldNotBeNull().Version.ToString().ShouldBe( "2026.12.21" );

        // Offline (the index of CK can't be read): the recorded upstream profile is used, with a warning.
        File.Delete( ck.GetLocation( "index.json" ) );
        using( TestHelper.Monitor.CollectEntries( out var warnings, LogLevelFilter.Warn ) )
        using( TestHelper.Monitor.CollectEntries( out var errors, LogLevelFilter.Error ) )
        {
            chain = (await sources.ResolveAsync( TestHelper.Monitor, logistics, TimeVersion.Parse( "2026.12.21" ) )).ShouldNotBeNull().Chain;
            chain.Upstreams.Select( p => p.ToString() ).ShouldBe( ["CK/v2026.12.17"] );
            warnings.ShouldContain( e => e.Text.Contains( "is used as recorded" ) );
            errors.ShouldBeEmpty();
        }
    }

    sealed class FakeGitHub : HttpMessageHandler
    {
        public readonly List<string> Requests = new();

        protected override Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
        {
            var url = request.RequestUri!.ToString();
            Requests.Add( url );
            const string prefix = "https://raw.githubusercontent.com/signature-opensource/CK-Stack/main/Published/";
            var r = url.StartsWith( prefix ) && _published.TryGetValue( url[prefix.Length..], out var content )
                        ? new HttpResponseMessage( HttpStatusCode.OK ) { Content = new StringContent( content, Encoding.UTF8 ) }
                        : new HttpResponseMessage( HttpStatusCode.NotFound );
            return Task.FromResult( r );
        }
    }

    [Test]
    public async Task the_profiles_of_a_remote_World_are_read_once_Async()
    {
        var cache = Path.Combine( TestHelper.TestProjectFolder, "bin", "ProfileCache" );
        if( Directory.Exists( cache ) ) Directory.Delete( cache, recursive: true );
        var world = CatalogWorld.Parse( "https://github.com/signature-opensource/CK-Stack" );
        world.CachePath.ShouldBe( "github.com/signature-opensource/ck-stack" );

        var github = new FakeGitHub();
        using( var sources = new CatalogSources( new HttpClient( github ), cache ) )
        {
            await CheckListsAsync( sources, world );
        }
        // The index is read each time, a profile once (the legacy one is first tried by its TimeVersion name).
        github.Requests.Where( r => !r.EndsWith( "index.json" ) ).Count().ShouldBe( _published.Count );
        File.Exists( Path.Combine( cache, "github.com", "signature-opensource", "ck-stack", "explo", "uc", "v2026.11.23-0.uc.0.ci.0.json" ) ).ShouldBeTrue();

        // Another reader on the same cache folder reads the profiles from it.
        github.Requests.Clear();
        using( var sources = new CatalogSources( new HttpClient( github ), cache ) )
        {
            await CheckListsAsync( sources, world );
        }
        github.Requests.ShouldAllBe( r => r.EndsWith( "index.json" ) );
    }

    [Test]
    [Explicit( "Reads the GitHub CK-Stack." )]
    public async Task the_GitHub_CK_Stack_Async()
    {
        using var sources = new CatalogSources();
        var world = CatalogWorld.Parse( "https://github.com/signature-opensource/CK-Stack" );
        var branches = (await sources.GetBranchesAsync( TestHelper.Monitor, world, includeDeprecated: true )).ShouldNotBeNull();
        foreach( var b in branches )
        {
            var profiles = (await sources.GetProfilesAsync( TestHelper.Monitor, world, b.Name, includeDeprecated: true )).ShouldNotBeNull();
            TestHelper.Monitor.Info( $"{b.Name} - {b.Latest.Version}: "
                                     + profiles.Select( p => $"{p.Version}{(p.IsDeprecated ? " (deprecated)" : "")}{(p.HasFeeds ? "" : " (no feeds)")}" ).Concatenate() );
        }
        branches.ShouldContain( b => b.Name == "explo/uc" && b.Latest.HasFeeds );
        // The September profiles of CK@net8 predate the TimeVersion: their files have their legacy name, they have no feeds.
        var net8 = (await sources.GetBranchesAsync( TestHelper.Monitor, CatalogWorld.Parse( "https://github.com/signature-opensource/CK-Stack/tree/main/@net8" ) ))
                    .ShouldNotBeNull().ShouldHaveSingleItem();
        net8.Name.ShouldBe( "stable" );
        net8.Latest.Version.ToString().ShouldBe( "2026.9.23" );
        net8.Latest.HasFeeds.ShouldBeFalse();
    }
}
