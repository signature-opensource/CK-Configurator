using CK.Configurator.Catalog;
using CK.Core;
using CK.Packaging.Abstractions;
using CK.Setup;
using NUnit.Framework;
using Shouldly;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;
using CatalogModel = CK.Configurator.Catalog.Catalog;

namespace CK.Configurator.Tests;

[TestFixture]
public class EditorAppSetsTests
{
    static PackageAnalysis Package( string id, string fullName, string name, params PackageDependency[] dependencies )
        => new()
        {
            PackageId = id,
            Version = "1.0.0",
            Dependencies = dependencies,
            Assembly = new AssemblyAnalysis
            {
                Name = id,
                Role = AssemblyRole.Model,
                Types = [new TypeAnalysis { FullName = fullName, CSharpName = fullName, Configurable = new CK.Configurator.Catalog.ConfigurableType( "PartyFeature", name, false, "Party" ) }]
            }
        };

    // A source without tombstones: what a package command of these tests checks of its profile.
    static readonly CatalogSource _source = new CatalogSource( PublishedProfile.Parse( """
        {
          "StackUrl": "https://github.com/signature-opensource/CK-Stack",
          "World": "CK",
          "Version": "2026.11.22-0.uc.0.ci.0",
          "IsDeprecated": false,
          "Repositories": [],
          "Feeds": [ { "Name": "Local", "Url": "C:/Feed" } ]
        }
        """u8 ) );

    static readonly CatalogModel _catalog = CatalogModel.Create( TestHelper.Monitor, _source,
    [
        Package( "CK.Mail", "Sample.Mail", "Mail" ),
        Package( "CK.Audit", "Sample.Audit", "Audit" ),
        Package( "CK.Zone", "Sample.Zone", "Zone" ),
        Package( "CK.Far", "Sample.Far", "Far" ),
        Package( "CK.Twice", "Sample.Twice", "Twice" )
    ] ).ShouldNotBeNull();

    const string _app = "AppContexts:A:App";

    static EditorNodeData Feature( string name, string? value = null ) => new( $"{_app}:AppIdentity:Local:{name}", name, 4, value == null ? "Object" : "Boolean", value, null, "PartyFeature", name );

    static EditorAppSet Set( IReadOnlyList<string> localProjects,
                             IReadOnlyList<string> heads,
                             IReadOnlyList<string> references,
                             IReadOnlyDictionary<string, IReadOnlyList<string>>? broughtBy = null,
                             IReadOnlyList<string>? writtenPackages = null,
                             IReadOnlyList<string>? excludedPackages = null,
                             IReadOnlyList<string>? excludedTypes = null,
                             IReadOnlyList<string>? localHeads = null )
        => new( _app, "$A", "A.App.csproj", localProjects, heads, localHeads ?? [], references,
                broughtBy ?? new Dictionary<string, IReadOnlyList<string>>(), writtenPackages ?? [], excludedPackages ?? [], excludedTypes ?? [] );

    [Test]
    public void the_packages_of_an_App_and_the_sections_of_its_types_are_checked()
    {
        // The App project references Mail, Twice and Zone (that Mail brings: redundant); "Types" writes packages (an
        // error); it excludes Zone (that Mail requires) and Twice; Audit and Far are not referenced.
        var set = Set( ["A.App"],
                       heads: ["CK.Mail", "CK.Twice", "CK.Zone"],
                       references: ["CK.Mail", "CK.Twice", "CK.Zone"],
                       broughtBy: new Dictionary<string, IReadOnlyList<string>> { ["CK.Zone"] = ["CK.Mail"] },
                       writtenPackages: ["CK.Mail", "CK.Ghost", "A.App"],
                       excludedPackages: ["CK.Zone", "CK.Nope", "CK.Twice"],
                       excludedTypes: ["No.Such, Nowhere"] );
        set.Result = new AppSetResult
        {
            Models = ["CK.Mail", "CK.Twice", "CK.Zone"],
            Kept = ["CK.Mail"],
            Cut = ["CK.Twice", "CK.Zone"],
            UnmatchedExclusions = ["CK.Nope"],
            UnmatchedExcludedTypes = ["No.Such, Nowhere"],
            BrokenRequirements = [new BrokenRequirement { Type = "Sample.Mail", Relation = "Requires", Target = "Sample.Zone", ExcludedBy = "*, CK.Zone" }]
        };
        set.RedundantHeads.ShouldBe( ["CK.Zone"] );
        EditorNodeData[] nodes =
        [
            new( $"{_app}:Types", "Types", 3, "Array", """[ "*, CK.Mail", { "Name": "Some.Type, Some.Assembly", "Kind": "IsScoped" } ]""", null ),
            new( $"{_app}:ExcludedTypes", "ExcludedTypes", 3, "Array", "[]", null ),
            Feature( "Mail" ),
            Feature( "Audit", "true" ),
            Feature( "Zone" ),
            Feature( "Far" ),
            // Turned off: it needs nothing.
            new( $"{_app}:AppIdentity:Remotes:R:Far", "Far", 5, "Boolean", "false", null, "PartyFeature", "Far" )
        ];
        var problems = new List<EditorProblemData>();
        EditorAppSets.Check( [set], nodes, _catalog, isCentral: true, problems );
        foreach( var p in problems ) TestHelper.Monitor.Info( $"{p.Severity} {p.Path}: {p.Message} [{p.Fix} {p.FixArgument}]" );

        var types = $"{_app}:Types";
        var excluded = $"{_app}:ExcludedTypes";
        // A package in the "Types": a reference of the App project, a local project, or unknown.
        problems.ShouldContain( p => p.Path == types && p.Severity == "Error" && p.Message.Contains( "'*, CK.Mail' is a package" )
                                     && p.Fix == EditorProblemData.MakeReferenceFix && p.FixArgument == "CK.Mail" );
        problems.ShouldContain( p => p.Path == types && p.Severity == "Error" && p.Message.Contains( "'*, A.App' is a package" )
                                     && p.Fix == EditorProblemData.RemoveTypesEntryFix && p.FixArgument == "*, A.App" );
        problems.ShouldContain( p => p.Path == types && p.Severity == "Error" && p.Message.Contains( "'*, CK.Ghost' is a package" ) && p.Fix == null );
        // A kind is never configured: an object in the "Types" is an error.
        problems.ShouldContain( p => p.Path == types && p.Severity == "Error" && p.Message.Contains( "A type is its assembly qualified name. The kind of an external type is declared by an adapter package" ) );
        // A redundant reference: never silent.
        problems.ShouldContain( p => p.Path == _app && p.Severity == "Info" && p.Message.Contains( "'CK.Zone' of the App project is brought by 'CK.Mail'" )
                                     && p.Fix == EditorProblemData.OptimizeOutFix && p.FixArgument == "CK.Zone" );
        problems.ShouldContain( p => p.Path == excluded && p.Severity == "Warning" && p.Fix == EditorProblemData.RemoveExclusionFix && p.FixArgument == "*, CK.Nope" );
        // Excluding a head that nothing else brings: remove its reference. Zone is brought by Mail: excluding it is fine.
        problems.ShouldContain( p => p.Path == excluded && p.Severity == "Warning" && p.Message.Contains( "excludes the PackageReference 'CK.Twice'" )
                                     && p.Fix == EditorProblemData.RemoveReferenceFix && p.FixArgument == "CK.Twice" );
        problems.ShouldNotContain( p => p.Fix == EditorProblemData.RemoveReferenceFix && p.FixArgument == "CK.Zone" );
        problems.ShouldContain( p => p.Path == excluded && p.Severity == "Warning" && p.Fix == EditorProblemData.RemoveExclusionFix && p.FixArgument == "No.Such, Nowhere" );
        problems.ShouldContain( p => p.Path == excluded && p.Severity == "Error" && p.Message.Contains( "'Sample.Mail' of the set requires 'Sample.Zone'" )
                                     && p.Fix == EditorProblemData.ExcludeFix && p.FixArgument == "Sample.Mail, CK.Mail" );
        // The sections: Mail is in the set; Zone is cut; Audit and Far are not referenced.
        problems.ShouldNotContain( p => p.Path.EndsWith( ":Mail" ) );
        problems.ShouldContain( p => p.Path.EndsWith( "Local:Audit" ) && p.Severity == "Warning" && p.Fix == EditorProblemData.AddPackageFix && p.FixArgument == "CK.Audit" );
        problems.ShouldContain( p => p.Path.EndsWith( "Local:Zone" ) && p.Severity == "Warning" && p.Message.Contains( "cut by an exclusion" ) && p.Fix == null );
        problems.ShouldContain( p => p.Path.EndsWith( "Local:Far" ) && p.Severity == "Warning" && p.Message.Contains( "doesn't reference its package 'CK.Far'" )
                                     && p.Fix == EditorProblemData.AddPackageFix && p.FixArgument == "CK.Far" );
        problems.ShouldNotContain( p => p.Path.EndsWith( "R:Far" ) );
        problems.Count.ShouldBe( 12 );

        // A deployment doesn't write "Types": only the sections are checked.
        problems.Clear();
        EditorAppSets.Check( [set], nodes, _catalog, isCentral: false, problems );
        problems.Select( p => p.Path[(_app.Length + 1)..] ).ShouldBe( ["AppIdentity:Local:Audit", "AppIdentity:Local:Zone", "AppIdentity:Local:Far"] );
    }

    [Test]
    public void a_package_that_an_exclusion_cuts_is_cut_by_it()
    {
        // The head brings Y, that brings X: excluding Y cuts X, and adding X can't bring it back.
        static PackageDependency On( string id ) => new( id, "[1.0.0, )" );
        var catalog = CatalogModel.Create( TestHelper.Monitor, _source,
        [
            Package( "CK.Head", "Sample.Head", "Head", On( "CK.Y" ) ),
            Package( "CK.Y", "Sample.Y", "Y", On( "CK.X" ) ),
            Package( "CK.X", "Sample.X", "X" )
        ] ).ShouldNotBeNull();
        var set = Set( ["A.App"],
                       heads: ["CK.Head"],
                       references: ["CK.Head", "CK.Y", "CK.X"],
                       broughtBy: new Dictionary<string, IReadOnlyList<string>> { ["CK.Y"] = ["CK.Head"], ["CK.X"] = ["CK.Head"] },
                       excludedPackages: ["CK.Y"] );
        EditorAppSets.CutBy( set, catalog, catalog.Packages.Single( p => p.PackageId == "CK.X" ) ).ShouldBeEmpty( "No computed set: nothing is known." );
        set.Result = new AppSetResult { Models = ["CK.Head", "CK.Y", "CK.X"], Kept = ["CK.Head"], Cut = ["CK.Y", "CK.X"] };
        EditorAppSets.CutBy( set, catalog, catalog.Packages.Single( p => p.PackageId == "CK.X" ) ).ShouldBe( ["*, CK.Y"] );
        EditorAppSets.CutBy( set, catalog, catalog.Packages.Single( p => p.PackageId == "CK.Y" ) ).ShouldBeEmpty( "Excluded itself: Add includes it again." );
        EditorAppSets.CutBy( set, catalog, catalog.Packages.Single( p => p.PackageId == "CK.Head" ) ).ShouldBeEmpty( "In the set." );
    }

    [Test]
    public void without_a_computed_set_the_Models_of_the_references_but_the_excluded_ones_are_in_it()
    {
        // S17: an excluded package is a candidate (Add includes it again), whether the set is computed or not.
        var set = Set( ["A.App"], heads: ["CK.Mail", "CK.Zone"], references: ["CK.Mail", "CK.Zone"], excludedPackages: ["ck.zone"] );
        EditorAppSets.InSet( set, _catalog ).ShouldBe( ["CK.Mail"], ignoreOrder: true );
        set.Result = new AppSetResult { Models = ["CK.Mail", "CK.Zone"], Kept = ["CK.Mail"], Cut = ["CK.Zone"] };
        EditorAppSets.InSet( set, _catalog ).ShouldBe( ["CK.Mail"], ignoreOrder: true );
    }

    [Test]
    public void a_package_command_takes_a_package_identifier_only()
    {
        // One package is one assembly of the same name: a package is found by its identifier, case ignored.
        var catalog = CatalogModel.Create( TestHelper.Monitor, _source,
        [
            new PackageAnalysis
            {
                PackageId = "CK.Bundle",
                Version = "1.0.0",
                Assembly = new AssemblyAnalysis { Name = "CK.Bundle", Role = AssemblyRole.Model }
            }
        ] ).ShouldNotBeNull();
        ConfiguratorEditorService.FindPackage( catalog, "ck.bundle" ).ShouldNotBeNull().PackageId.ShouldBe( "CK.Bundle" );
        ConfiguratorEditorService.FindPackage( catalog, "CK.Inner" ).ShouldBeNull();
        ConfiguratorEditorService.ResolvePackages( catalog, [" CK.Bundle "] ).ShouldBe( [("CK.Bundle", "1.0.0")] );
        Should.Throw<CKException>( () => ConfiguratorEditorService.ResolvePackages( catalog, ["CK.Inner"] ) )
              .Message.ShouldBe( "The package 'CK.Inner' is not in the catalog." );
    }

    [Test]
    public void CK_AppHost_is_never_a_package_of_an_App()
    {
        // CK.AppHost is the package of a Host (a Model: its IAppHostRunner is a real object). CK.AppHost.Desktop brings
        // it: a runner is an App package.
        var catalog = CatalogModel.Create( TestHelper.Monitor, _source,
        [
            Package( "CK.Mail", "Sample.Mail", "Mail" ),
            new PackageAnalysis { PackageId = "CK.AppHost", Version = "1.0.0", Assembly = new AssemblyAnalysis { Name = "CK.AppHost", Role = AssemblyRole.Model } },
            new PackageAnalysis
            {
                PackageId = "CK.AppHost.Desktop",
                Version = "1.0.0",
                Dependencies = [new PackageDependency( "CK.AppHost", "[1.0.0, )" )],
                Assembly = new AssemblyAnalysis { Name = "CK.AppHost.Desktop", Role = AssemblyRole.Model }
            }
        ] ).ShouldNotBeNull();
        // Never added.
        Should.Throw<CKException>( () => ConfiguratorEditorService.GetAddablePackage( catalog, "ck.apphost" ) )
              .Message.ShouldBe( "'CK.AppHost' is the package of a Host: it is never added to an App." );
        ConfiguratorEditorService.GetAddablePackage( catalog, "CK.AppHost.Desktop" ).PackageId.ShouldBe( "CK.AppHost.Desktop" );
        // A reference to it is removed (even when a runner brings it: the reference is removed, not optimized out).
        var set = Set( ["A.App"],
                       heads: ["CK.Mail", "CK.AppHost", "CK.AppHost.Desktop"],
                       references: ["CK.Mail", "CK.AppHost", "CK.AppHost.Desktop"],
                       broughtBy: new Dictionary<string, IReadOnlyList<string>> { ["CK.AppHost"] = ["CK.AppHost.Desktop"] } );
        var problems = new List<EditorProblemData>();
        EditorAppSets.Check( [set], [], catalog, isCentral: true, problems );
        var p = problems.Where( p => p.FixArgument == "CK.AppHost" ).ShouldHaveSingleItem();
        p.Severity.ShouldBe( "Warning" );
        p.Fix.ShouldBe( EditorProblemData.RemoveReferenceFix );
        p.Message.ShouldBe( "The App project references 'CK.AppHost', the package of a Host: an App never references it, remove the reference." );
    }

    [Test]
    public void the_requirements_of_a_candidate_are_the_first_Model_packages_of_its_dependencies()
    {
        // CK.Candidate depends on CK.Direct (a Model), on CK.Abstractions (no Model) that depends on CK.Deep (a Model) and on
        // CK.Core (no Model, no Model below it), and on a package outside the catalog.
        static PackageDependency On( string id ) => new( id, "[1.0.0, )" );
        static PackageAnalysis Basic( string id, params PackageDependency[] dependencies )
            => new() { PackageId = id, Version = "1.0.0", Dependencies = dependencies, Assembly = new AssemblyAnalysis { Name = id, Role = AssemblyRole.Basic } };
        var catalog = CatalogModel.Create( TestHelper.Monitor, _source,
        [
            Package( "CK.Candidate", "Sample.Candidate", "Candidate", On( "CK.Direct" ), On( "CK.Abstractions" ), On( "Not.In.Catalog" ) ),
            Package( "CK.Direct", "Sample.Direct", "Direct", On( "CK.Abstractions" ) ),
            Basic( "CK.Abstractions", On( "CK.Deep" ), On( "CK.Core" ) ),
            Basic( "CK.Core" ),
            Package( "CK.Deep", "Sample.Deep", "Deep", On( "CK.Core" ) )
        ] ).ShouldNotBeNull();
        var byId = catalog.Packages.ToDictionary( p => p.PackageId );
        // CK.Deep is reached through CK.Abstractions (that has no Model): a requirement too. A Model package stops the walk.
        EditorAppSets.ModelRequirements( byId["CK.Candidate"], byId ).ShouldBe( ["CK.Direct", "CK.Deep"] );
        EditorAppSets.ModelRequirements( byId["CK.Direct"], byId ).ShouldBe( ["CK.Deep"] );
        EditorAppSets.ModelRequirements( byId["CK.Deep"], byId ).ShouldBeEmpty();
    }

    [Test]
    public void a_package_with_features_opens_the_packages_that_require_it_once_one_of_them_is_declared()
    {
        static PackageAnalysis With( string id, params CK.Configurator.Catalog.ConfigurableType[] types )
            => new()
            {
                PackageId = id,
                Version = "1.0.0",
                Dependencies = [],
                Assembly = new AssemblyAnalysis { Name = id, Role = AssemblyRole.Model,
                                                 Types = types.Select( t => new TypeAnalysis { FullName = $"Sample.{t.Name}", CSharpName = $"Sample.{t.Name}", Configurable = t } ).ToArray() }
            };
        var catalog = CatalogModel.Create( TestHelper.Monitor, _source,
        [
            With( "CK.TS.Angular", new CK.Configurator.Catalog.ConfigurableType( "PartyClientFeature", "NgApp", false, "Client" ) ),
            With( "CK.Mail", new CK.Configurator.Catalog.ConfigurableType( "PartyFeature", "Mail", false, "Party" ) ),
            With( "CK.Audit", new CK.Configurator.Catalog.ConfigurableType( "PartyFeature", "Audit", true, "Party" ) ),
            With( "CK.Plain" ),
            With( "CK.Out", new CK.Configurator.Catalog.ConfigurableType( "PartyFeature", "Out", false, "Party" ) )
        ] ).ShouldNotBeNull();
        var kept = new HashSet<string>( ["CK.TS.Angular", "CK.Mail", "CK.Audit", "CK.Plain"] );
        static EditorNodeData Declared( string path, string role, string name, string? value = null )
            => new( path, name, 0, value == null ? "Object" : "Boolean", value, null, role, name );
        IReadOnlyDictionary<string, IReadOnlyList<string>> Closed( params EditorNodeData[] nodes )
            => EditorAppSets.ClosedPackages( _app, catalog, kept, nodes, StringComparison.OrdinalIgnoreCase );

        // Nothing declared: the opt-in features close their packages; an opt-out one is on, a package without features
        // opens by its presence, a package out of the set is not concerned.
        Closed().Select( c => $"{c.Key}: {string.Join( ", ", c.Value )}" ).ShouldBe( ["CK.TS.Angular: NgApp", "CK.Mail: Mail"], ignoreOrder: true );
        // NgApp declared by a client of the App: CK.TS.Angular opens. False doesn't.
        Closed( Declared( $"{_app}:AppIdentity:Local:PartyClient:Admin:NgApp", "ClientFeature", "NgApp" ) ).Keys.ShouldBe( ["CK.Mail"] );
        Closed( Declared( $"{_app}:AppIdentity:Local:PartyClient:Admin:NgApp", "ClientFeature", "NgApp", "false" ) ).Keys.ShouldContain( "CK.TS.Angular" );
        // Another App's declaration doesn't count; the central "Defaults" does.
        Closed( Declared( "AppContexts:B:App:AppIdentity:Local:Mail", "PartyFeature", "Mail", "true" ) ).Keys.ShouldContain( "CK.Mail" );
        Closed( Declared( "Defaults:App:AppIdentity:Defaults:Mail", "PartyFeature", "Mail", "true" ) ).Keys.ShouldNotContain( "CK.Mail" );
        // An opt-out feature turned off closes its package.
        Closed( Declared( $"{_app}:AppIdentity:Local:Audit", "PartyFeature", "Audit", "false" ) ).Keys.ShouldContain( "CK.Audit" );
    }

    [Test]
    public void a_level_item_says_what_its_type_requires()
    {
        var catalog = CatalogModel.Create( TestHelper.Monitor, _source,
        [
            new PackageAnalysis
            {
                PackageId = "Sample",
                Version = "1.0.0",
                Assembly = new AssemblyAnalysis
                {
                    Name = "Sample",
                    Role = AssemblyRole.Model,
                    Types =
                    [
                        new TypeAnalysis { FullName = "Sample.TypeScript", CSharpName = "Sample.TypeScript",
                                           Configurable = new CK.Configurator.Catalog.ConfigurableType( "PartyClientFeature", "TypeScript", false, "Client" ) },
                        new TypeAnalysis { FullName = "Sample.NgApp", CSharpName = "Sample.NgApp",
                                           Configurable = new CK.Configurator.Catalog.ConfigurableType( "PartyClientFeature", "NgApp", false, "Client" ),
                                           Relations = [new TypeRelation( "Requires", "Sample.TypeScript", IsOptional: false )],
                                           Abstractions = ["Sample.IWebAppBuild"] },
                        new TypeAnalysis { FullName = "Sample.Hosting", CSharpName = "Sample.Hosting",
                                           Configurable = new CK.Configurator.Catalog.ConfigurableType( "PartyClientFeature", "Hosting", false, "Client" ),
                                           Relations = [new TypeRelation( "Requires", "Sample.IWebAppBuild", IsOptional: false ),
                                                        new TypeRelation( "Requires", "Not.In.Catalog", IsOptional: false ),
                                                        new TypeRelation( "Requires", "Sample.TypeScript", IsOptional: true )] }
                    ]
                }
            }
        ] ).ShouldNotBeNull();
        var items = EditorLevelItems.Compute( [], catalog, null, "AppContexts:A:App:AppIdentity:Local:PartyClient:Admin", "PartyClientFeature", null );
        items.Select( i => (i.TypeName, string.Join( ", ", i.Requires )) ).ShouldBe(
        [
            ("Sample.Hosting", "IWebAppBuild (NgApp)"),
            ("Sample.NgApp", "TypeScript"),
            ("Sample.TypeScript", "")
        ] );
    }

    [Test]
    public void of_several_packages_the_ones_that_no_other_brings_become_heads()
    {
        static PackageDependency On( string id ) => new( id, "[1.0.0, )" );
        var catalog = CatalogModel.Create( TestHelper.Monitor, _source,
        [
            Package( "CK.Ng.Zorro", "Sample.Zorro", "Zorro" ),
            Package( "CK.Ng.Auth", "Sample.Auth", "Auth", On( "CK.Ng.Zorro" ) ),
            Package( "CK.Ng.Admin", "Sample.Admin", "Admin", On( "CK.Ng.Auth" ) ),
            Package( "CK.Ng.Other", "Sample.Other", "Other" )
        ] ).ShouldNotBeNull();
        var byId = catalog.Packages.ToDictionary( p => p.PackageId );
        var dependencies = EditorAppSets.CatalogDependencies( catalog );
        var set = Set( [], ["CK.Ng.Other"], ["CK.Ng.Other"] );
        // CK.Ng.Admin brings CK.Ng.Zorro (through CK.Ng.Auth): it is the only new head; a referenced package is none.
        ConfiguratorEditorService.NewHeads( set, [byId["CK.Ng.Zorro"], byId["CK.Ng.Admin"], byId["CK.Ng.Other"]], dependencies )
                                 .Select( p => p.PackageId ).ShouldBe( ["CK.Ng.Admin"] );
        ConfiguratorEditorService.NewHeads( set, [byId["CK.Ng.Zorro"], byId["CK.Ng.Other"]], dependencies )
                                 .Select( p => p.PackageId ).ShouldBe( ["CK.Ng.Zorro"] );
    }

    [Test]
    public void the_configurable_types_of_a_set_and_the_excluded_ones()
    {
        var set = Set( ["A.App"],
                       heads: ["CK.Audit", "CK.Mail", "CK.Twice", "CK.Zone"],
                       references: ["CK.Audit", "CK.Mail", "CK.Twice", "CK.Zone"],
                       excludedPackages: ["CK.Zone"],
                       excludedTypes: ["Sample.Audit, CK.Audit", "Sample.Audit, CK.Audit"] );
        set.Result = new AppSetResult
        {
            Models = ["CK.Audit", "CK.Mail", "CK.Twice", "CK.Zone"],
            Kept = ["CK.Audit", "CK.Mail"],
            Cut = ["CK.Twice", "CK.Zone"],
            ExcludedModelTypes = [new ExcludedModelType { Type = "Sample.Audit", ExcludedBy = "Sample.Audit, CK.Audit" }]
        };
        set.ComputeTypes( _catalog );
        set.ConfigurableTypes.ShouldBe( ["Sample.Mail"] );
        // A single type, an excluded package, a package cut by another exclusion (no entry); Far is not referenced.
        set.ExcludedConfigurableTypes.ShouldBe( [new EditorExcludedType( "Sample.Audit", "Sample.Audit, CK.Audit" ),
                                                 new EditorExcludedType( "Sample.Zone", "*, CK.Zone" ),
                                                 new EditorExcludedType( "Sample.Twice", null )], ignoreOrder: true );
    }

    [Test]
    public void the_real_objects_and_the_singletons_of_the_sets_are_there_without_a_section()
    {
        static PackageAnalysis Typed( string id, string fullName, string kind, string name )
            => new()
            {
                PackageId = id,
                Version = "1.0.0",
                Assembly = new AssemblyAnalysis
                {
                    Name = id,
                    Role = AssemblyRole.Model,
                    Types = [new TypeAnalysis { FullName = fullName, CSharpName = fullName, Configurable = new CK.Configurator.Catalog.ConfigurableType( kind, name, false ) }]
                }
            };
        var catalog = CatalogModel.Create( TestHelper.Monitor, _source,
        [
            Typed( "CK.Demo", "Sample.Demo", "ConfigurableSingleton", "Demo" ),
            Typed( "CK.Written", "Sample.Written", "ConfigurableSingleton", "Written" ),
            Typed( "CK.Sql", "Sample.Sql", "ConfigurableRealObject", "SqlServer" ),
            Package( "CK.Mail", "Sample.Mail", "Mail" )
        ] ).ShouldNotBeNull();
        // Two Apps in the AppContext A: $A1 excludes the real object, $A2 holds it.
        var a1 = new EditorAppSet( "AppContexts:A:Apps:$A1", "$A1", "A1.App.csproj", ["A1.App"], ["CK.Demo", "CK.Written", "CK.Sql", "CK.Mail"], [],
                                   ["CK.Demo", "CK.Written", "CK.Sql", "CK.Mail"], new Dictionary<string, IReadOnlyList<string>>(), [], [], ["Sample.Sql, CK.Sql"] );
        a1.Result = new AppSetResult
        {
            Models = ["CK.Demo", "CK.Written", "CK.Sql", "CK.Mail"],
            Kept = ["CK.Demo", "CK.Written", "CK.Sql", "CK.Mail"],
            ExcludedModelTypes = [new ExcludedModelType { Type = "Sample.Sql", ExcludedBy = "Sample.Sql, CK.Sql" }]
        };
        a1.ComputeTypes( catalog );
        var a2 = new EditorAppSet( "AppContexts:A:Apps:$A2", "$A2", "A2.App.csproj", ["A2.App"], ["CK.Sql"], [],
                                   ["CK.Sql"], new Dictionary<string, IReadOnlyList<string>>(), [], [], [] );
        a2.Result = new AppSetResult { Models = ["CK.Sql"], Kept = ["CK.Sql"] };
        a2.ComputeTypes( catalog );
        // A set that is not computed adds nothing.
        var notComputed = new EditorAppSet( "AppContexts:B:App", "$B", "B.App.csproj", ["B.App"], ["CK.Demo"], [],
                                            ["CK.Demo"], new Dictionary<string, IReadOnlyList<string>>(), [], [], [] );
        IReadOnlyList<EditorNodeData> nodes =
        [
            new( "AppContexts", "AppContexts", 0, "Object", null, null ),
            new( "AppContexts:A", "A", 1, "Object", null, null ),
            new( "AppContexts:A:RootPath", "RootPath", 2, "String", "\"A\"", null ),
            new( "AppContexts:A:Apps", "Apps", 2, "Object", null, null ),
            new( "AppContexts:A:Apps:$A1", "$A1", 3, "Object", null, null ),
            new( "AppContexts:A:Apps:$A1:written", "written", 4, "Object", null, null ),
            new( "AppContexts:A:Apps:$A2", "$A2", 3, "Object", null, null ),
            new( "AppContexts:B", "B", 1, "Object", null, null ),
            new( "AppContexts:B:App", "App", 2, "Object", null, null )
        ];
        var result = EditorAppSets.AddImplicit( nodes, [a1, a2, notComputed], catalog );
        // The real object before the Apps of its AppContext (one App holds it), the singletons at the end of their App; a
        // written one (whatever its case) is not added.
        result.Select( n => $"{n.Path}/{n.Depth}/{n.Kind}" ).ShouldBe(
        [
            "AppContexts/0/Object",
            "AppContexts:A/1/Object",
            "AppContexts:A:RootPath/2/String",
            "AppContexts:A:SqlServer/2/Implicit",
            "AppContexts:A:Apps/2/Object",
            "AppContexts:A:Apps:$A1/3/Object",
            "AppContexts:A:Apps:$A1:written/4/Object",
            "AppContexts:A:Apps:$A1:Demo/4/Implicit",
            "AppContexts:A:Apps:$A2/3/Object",
            "AppContexts:B/1/Object",
            "AppContexts:B:App/2/Object"
        ] );
        // The App that excludes the real object of its AppContext: an Info.
        var problems = new List<EditorProblemData>();
        EditorAppSets.Check( [a1, a2], result, catalog, isCentral: false, problems );
        problems.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            p => p.Path.ShouldBe( "AppContexts:A:Apps:$A1" ),
            p => p.Severity.ShouldBe( "Info" ),
            p => p.Message.ShouldBe( "The real object 'SqlServer' of the AppContext is excluded from the App '$A1' ('Sample.Sql, CK.Sql'): it is there in '$A2' only." ) );
    }

    [Test]
    public void the_structure_of_the_AppIdentity_and_the_party_features_active_in_a_local_party_have_their_page_without_a_section()
    {
        static TypeAnalysis Feature( string name, bool optOut, string parentKind )
            => new() { FullName = $"Sample.{name}", CSharpName = $"Sample.{name}", Configurable = new CK.Configurator.Catalog.ConfigurableType( "PartyFeature", name, optOut, parentKind ) };
        var catalog = CatalogModel.Create( TestHelper.Monitor, _source,
        [
            new PackageAnalysis
            {
                PackageId = "CK.Features",
                Version = "1.0.0",
                Assembly = new AssemblyAnalysis
                {
                    Name = "CK.Features",
                    Role = AssemblyRole.Model,
                    Types = [Feature( "PartyClient", true, "Local" ),       // Opt-out: active without declaration.
                             Feature( "KeyManagement", false, "Party" ),    // Opt-in: active when a "Defaults" above declares it.
                             Feature( "Metrics", true, "Party" ),           // Opt-out, turned off by the "Defaults".
                             Feature( "Mailer", false, "Local" ),           // Opt-in, never declared: off.
                             Feature( "Relay", true, "Remote" )]            // A feature of the remotes.
                }
            }
        ] ).ShouldNotBeNull();
        var set = new EditorAppSet( "AppContexts:A:App", "$A", "A.App.csproj", ["A.App"], ["CK.Features"], [],
                                    ["CK.Features"], new Dictionary<string, IReadOnlyList<string>>(), [], [], [] );
        set.Result = new AppSetResult { Models = ["CK.Features"], Kept = ["CK.Features"] };
        set.ComputeTypes( catalog );
        IReadOnlyList<EditorNodeData> nodes =
        [
            new( "AppContexts", "AppContexts", 0, "Object", null, null ),
            new( "AppContexts:A", "A", 1, "Object", null, null ),
            new( "AppContexts:A:App", "App", 2, "Object", null, null ),
            new( "AppContexts:A:App:AppIdentity", "AppIdentity", 3, "Object", null, null ),
            new( "AppContexts:A:App:AppIdentity:Defaults", "Defaults", 4, "Object", null, null ),
            new( "AppContexts:A:App:AppIdentity:Defaults:KeyManagement", "KeyManagement", 5, "Boolean", "true", null ),
            new( "AppContexts:A:App:AppIdentity:Defaults:Metrics", "Metrics", 5, "Boolean", "false", null ),
            new( "AppContexts:A:App:AppIdentity:Local", "Local", 4, "Object", null, null ),
            new( "AppContexts:A:App:AppIdentity:Local:keymanagement", "keymanagement", 5, "Object", null, null ),
            new( "AppContexts:A:App:AppIdentity:Tenants", "Tenants", 4, "Object", null, null ),
            new( "AppContexts:A:App:AppIdentity:Tenants:Defaults", "Defaults", 5, "Object", null, null ),
            new( "AppContexts:A:App:AppIdentity:Tenants:T1", "T1", 5, "Object", null, null ),
            new( "AppContexts:A:App:AppIdentity:Tenants:T1:Defaults", "Defaults", 6, "Object", null, null ),
            new( "AppContexts:A:App:AppIdentity:Tenants:T1:Defaults:PartyClient", "PartyClient", 7, "Boolean", "false", null )
        ];
        var result = EditorAppSets.AddImplicitParties( nodes, [set], catalog );
        // The structure: the "Remotes" of the App and the "Local" and the "Remotes" of the tenant are added. The App's
        // "Local" writes KeyManagement (whatever its case): PartyClient is added. The tenant's "Local" has KeyManagement
        // (the root's "Defaults" declares it) but not PartyClient (its own "Defaults" turns it off). Metrics is off
        // everywhere, Mailer is never declared, Relay is a feature of the remotes.
        result.Select( n => $"{n.Path}/{n.Depth}/{n.Kind}/{n.Role}/{n.TypeName}" ).ShouldBe(
        [
            "AppContexts/0/Object//",
            "AppContexts:A/1/Object//",
            "AppContexts:A:App/2/Object//",
            "AppContexts:A:App:AppIdentity/3/Object//",
            "AppContexts:A:App:AppIdentity:Defaults/4/Object//",
            "AppContexts:A:App:AppIdentity:Defaults:KeyManagement/5/Boolean//",
            "AppContexts:A:App:AppIdentity:Defaults:Metrics/5/Boolean//",
            "AppContexts:A:App:AppIdentity:Local/4/Object//",
            "AppContexts:A:App:AppIdentity:Local:keymanagement/5/Object//",
            "AppContexts:A:App:AppIdentity:Local:PartyClient/5/Implicit/PartyFeature/PartyClient",
            "AppContexts:A:App:AppIdentity:Tenants/4/Object//",
            "AppContexts:A:App:AppIdentity:Tenants:Defaults/5/Object//",
            "AppContexts:A:App:AppIdentity:Tenants:T1/5/Object//",
            "AppContexts:A:App:AppIdentity:Tenants:T1:Defaults/6/Object//",
            "AppContexts:A:App:AppIdentity:Tenants:T1:Defaults:PartyClient/7/Boolean//",
            "AppContexts:A:App:AppIdentity:Tenants:T1:Local/6/Implicit/Party/",
            "AppContexts:A:App:AppIdentity:Tenants:T1:Local:KeyManagement/7/Implicit/PartyFeature/KeyManagement",
            "AppContexts:A:App:AppIdentity:Tenants:T1:Remotes/6/Implicit//",
            "AppContexts:A:App:AppIdentity:Remotes/4/Implicit//"
        ] );
    }

    [Test]
    public void a_type_that_an_excluded_base_type_excludes_is_excluded_by_its_entry()
    {
        // The worker applies the engine's rule (Liskov): Sample.Audit implements Sample.IAuditing that the App excludes.
        var set = Set( ["A.App"],
                       heads: ["CK.Audit", "CK.Mail"],
                       references: ["CK.Audit", "CK.Mail"],
                       excludedTypes: ["Sample.IAuditing, CK.Audit"] );
        set.Result = new AppSetResult
        {
            Models = ["CK.Audit", "CK.Mail"],
            Kept = ["CK.Audit", "CK.Mail"],
            ExcludedModelTypes = [new ExcludedModelType { Type = "Sample.Audit", ExcludedBy = "Sample.IAuditing, CK.Audit" }]
        };
        set.ComputeTypes( _catalog );
        set.ConfigurableTypes.ShouldBe( ["Sample.Mail"] );
        set.ExcludedConfigurableTypes.ShouldBe( [new EditorExcludedType( "Sample.Audit", "Sample.IAuditing, CK.Audit" )] );
        // The impact of an exclusion: the types of the result that remain.
        EditorAppSets.ConfigurableTypesOf( _catalog, set.Result ).ShouldBe( ["Sample.Mail"] );
    }

    [Test]
    public void the_impact_of_an_addition_tells_what_it_makes_available_and_the_other_Apps_that_have_it()
    {
        EditorAppSets.OptInTypes( _catalog, ["CK.Mail", "CK.Zone", "Not.In.Catalog"] ).ShouldBe( ["Mail (PartyFeature)", "Zone (PartyFeature)"] );
        // What comes on: every opt-out configurable type, whatever its kind (not only the party components).
        static TypeAnalysis Type( string fullName, string kind, string name, bool optOut )
            => new() { FullName = fullName, CSharpName = fullName, Configurable = new CK.Configurator.Catalog.ConfigurableType( kind, name, optOut, null ) };
        var withOptOut = CatalogModel.Create( TestHelper.Monitor, _source,
        [
            new PackageAnalysis
            {
                PackageId = "CK.Mixed",
                Version = "1.0.0",
                Assembly = new AssemblyAnalysis
                {
                    Name = "CK.Mixed",
                    Role = AssemblyRole.Model,
                    Types = [Type( "Sample.Feature", "PartyFeature", "Feature", true ),
                             Type( "Sample.Resources", "OptionalResourceGroup", "Resources", true ),
                             Type( "Sample.OptIn", "PartyFeatureOption", "OptIn", false ),
                             Type( "Sample.Singleton", "ConfigurableSingleton", "Singleton", false )]
                }
            }
        ] ).ShouldNotBeNull();
        EditorAppSets.OptOutTypes( withOptOut, ["CK.Mixed"] ).ShouldBe( ["Feature (PartyFeature)", "Resources (OptionalResourceGroup)"] );
        EditorAppSets.OptOutTypes( _catalog, ["CK.Mail"] ).ShouldBeEmpty();
        var a = Set( ["A.App"], heads: ["CK.Mail"], references: ["CK.Mail"] );
        a.Result = new AppSetResult { Models = ["CK.Mail"], Kept = ["CK.Mail"] };
        // B is not computed: its references say it.
        var b = new EditorAppSet( "AppContexts:B:App", "$B", "B.App.csproj", ["B.App"], ["CK.Mail"], [], ["CK.Mail"],
                                  new Dictionary<string, IReadOnlyList<string>>(), [], [], [] );
        var c = new EditorAppSet( "AppContexts:C:App", "$C", "C.App.csproj", ["C.App"], ["CK.Audit"], [], ["CK.Audit"],
                                  new Dictionary<string, IReadOnlyList<string>>(), [], [], [] );
        var mail = _catalog.Packages.Single( p => p.PackageId == "CK.Mail" );
        EditorAppSets.OtherAppsWith( [a, b, c], c, mail ).ShouldBe( ["$A", "$B"] );
        EditorAppSets.OtherAppsWith( [a, b, c], a, mail ).ShouldBe( ["$B"] );
    }

    [Test]
    public void a_kept_package_says_why_it_is_in_the_set()
    {
        // Audit is a head; Mail is a head that Audit brings too; Far is brought by Mail; A.App is the local code.
        var set = Set( ["A.App"],
                       heads: ["CK.Audit", "CK.Mail"],
                       references: ["CK.Audit", "CK.Mail", "CK.Far"],
                       broughtBy: new Dictionary<string, IReadOnlyList<string>> { ["CK.Mail"] = ["CK.Audit"], ["CK.Far"] = ["CK.Mail", "CK.Audit"] } );
        set.Result = new AppSetResult { Models = ["CK.Audit", "CK.Mail", "CK.Far", "A.App"], Kept = ["CK.Audit", "CK.Mail", "CK.Far", "A.App"] };
        set.ComputeTypes( _catalog );
        set.KeptPackages.Select( k => (k.PackageId, k.IsLocal, k.IsHead, string.Join( ",", k.BroughtBy )) ).ShouldBe(
        [
            ("CK.Audit", false, true, ""),
            ("CK.Mail", false, true, "CK.Audit"),
            ("CK.Far", false, false, "CK.Mail,CK.Audit"),
            ("A.App", true, false, "")
        ] );
    }

    [Test]
    public void the_local_code_of_an_App_is_opaque()
    {
        // The section of a type of the local code is fine.
        var set = Set( ["A.App", "CK.Far"], heads: ["CK.Mail"], references: ["CK.Mail"], localHeads: ["CK.Far"] );
        set.Result = new AppSetResult { Models = ["CK.Mail"], Kept = ["CK.Mail"] };
        var problems = new List<EditorProblemData>();
        EditorAppSets.Check( [set], [Feature( "Mail" ), Feature( "Far" )], _catalog, isCentral: true, problems );
        problems.ShouldBeEmpty();
    }

    [Test]
    public void an_App_reads_its_heads_in_its_project_and_what_they_bring()
    {
        var root = Path.Combine( TestHelper.TestProjectFolder, "bin", "AppSets", "Read" );
        if( Directory.Exists( root ) ) Directory.Delete( root, recursive: true );
        Directory.CreateDirectory( root );
        var file = Path.Combine( root, "ckonf.jsonc" );
        var central = CentralConfiguration.Parse( TestHelper.Monitor, file, """
            {
              "AppContexts": {
                "Front": {
                  "App": {
                    "Types": [ "*, CK.Mail", "*, Sample.Shared", "CK.Core.IActivityMonitor, CK.ActivityMonitor" ],
                    "ExcludedTypes": [ "*, CK.Zone", "Some.Type, Some.Assembly" ]
                  }
                }
              }
            }
            """ ).ShouldNotBeNull();
        var app = central.AllApps.ShouldHaveSingleItem();
        var folder = app.AppProjectFolder.ToString();
        Directory.CreateDirectory( folder );
        File.WriteAllText( Path.Combine( folder, Path.GetFileName( folder ) + ".csproj" ), """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="CK.Mail" Version="1.0.0" />
                <PackageReference Include="Microsoft.Extensions.Hosting" Version="10.0.0" />
                <PackageReference Include="CK.Far" Version="1.0.0" />
              </ItemGroup>
              <ItemGroup>
                <ProjectReference Include="..\Shared\Sample.Shared.csproj" />
              </ItemGroup>
            </Project>
            """ );
        Directory.CreateDirectory( Path.Combine( root, "Shared" ) );
        File.WriteAllText( Path.Combine( root, "Shared", "Sample.Shared.csproj" ), """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="CK.Audit" Version="1.0.0" />
              </ItemGroup>
            </Project>
            """ );
        // CK.Mail depends on CK.Far (a catalog package) and on a package outside the catalog; CK.Audit on CK.Mail.
        var catalog = CatalogModel.Create( TestHelper.Monitor, _source,
        [
            Package( "CK.Mail", "Sample.Mail", "Mail", new PackageDependency( "CK.Far", "1.0.0" ), new PackageDependency( "Not.In.Catalog", "1.0.0" ) ),
            Package( "CK.Audit", "Sample.Audit", "Audit", new PackageDependency( "CK.Mail", "1.0.0" ) ),
            Package( "CK.Zone", "Sample.Zone", "Zone" ),
            Package( "CK.Far", "Sample.Far", "Far" )
        ] ).ShouldNotBeNull();
        var set = EditorAppSets.Read( app, EditorAppSets.CatalogDependencies( catalog ), p => File.Exists( p ) ? File.ReadAllText( p ) : null );
        set.AppPath.ShouldBe( "AppContexts:Front:App" );
        set.ProjectFile.ShouldNotBeNull().ShouldEndWith( ".csproj" );
        set.LocalProjects.ShouldBe( [Path.GetFileName( folder ), "Sample.Shared"] );
        // The heads: the references of the App project, as written (a package outside the catalog included).
        set.Heads.ShouldBe( ["CK.Mail", "Microsoft.Extensions.Hosting", "CK.Far"] );
        set.LocalHeads.ShouldBe( ["Sample.Shared"] );
        // The catalog packages only, the ones of the local projects and the dependencies (as NuGet restores them) included.
        set.References.ShouldBe( ["CK.Audit", "CK.Far", "CK.Mail"] );
        // What the heads bring: CK.Mail and CK.Far are redundant.
        set.BroughtBy.Keys.ShouldBe( ["CK.Far", "CK.Audit", "CK.Mail"], ignoreOrder: true );
        set.BroughtBy["CK.Far"].ShouldBe( ["CK.Mail", "Sample.Shared"] );
        set.BroughtBy["CK.Mail"].ShouldBe( ["Sample.Shared"] );
        set.BroughtBy["CK.Audit"].ShouldBe( ["Sample.Shared"] );
        set.RedundantHeads.ShouldBe( ["CK.Mail", "CK.Far"] );
        // The packages written in the "Types" are an error (the checker says so).
        set.WrittenPackages.ShouldBe( ["CK.Mail", "Sample.Shared"] );
        set.ExcludedPackages.ShouldBe( ["CK.Zone"] );
        set.ExcludedTypes.ShouldBe( ["Some.Type, Some.Assembly"] );
        // Only a head can be removed: the error of a brought package says what brings it.
        ConfiguratorEditorService.FindHead( set, "CK.Mail" ).ShouldBe( "CK.Mail" );
        Should.Throw<CKException>( () => ConfiguratorEditorService.FindHead( set, "CK.Audit" ) )
              .Message.ShouldContain( "Sample.Shared" );
        Should.Throw<CKException>( () => ConfiguratorEditorService.FindHead( set, "CK.Zone" ) );
    }

    [Test]
    public void a_deployment_adds_its_packages_to_the_set_of_an_App()
    {
        var root = Path.Combine( TestHelper.TestProjectFolder, "bin", "AppSets", "DeploymentRead" );
        if( Directory.Exists( root ) ) Directory.Delete( root, recursive: true );
        Directory.CreateDirectory( root );
        var file = Path.Combine( root, "ckonf.jsonc" );
        var centralText = """
            {
              "AppContexts": { "Front": { "App": { "ExcludedTypes": [ "*, CK.Zone" ] } } }
            }
            """;
        var central = CentralConfiguration.Parse( TestHelper.Monitor, file, centralText ).ShouldNotBeNull();
        var folder = central.AllApps.ShouldHaveSingleItem().AppProjectFolder.ToString();
        Directory.CreateDirectory( folder );
        File.WriteAllText( Path.Combine( folder, Path.GetFileName( folder ) + ".csproj" ), """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="CK.Far" Version="1.0.0" />
              </ItemGroup>
            </Project>
            """ );
        var catalog = CatalogModel.Create( TestHelper.Monitor, _source,
        [
            Package( "CK.Mail", "Sample.Mail", "Mail", new PackageDependency( "CK.Far", "1.0.0" ) ),
            Package( "CK.Audit", "Sample.Audit", "Audit", new PackageDependency( "CK.Mail", "1.0.0" ) ),
            Package( "CK.Zone", "Sample.Zone", "Zone" ),
            Package( "CK.Far", "Sample.Far", "Far" )
        ] ).ShouldNotBeNull();
        var dependencies = EditorAppSets.CatalogDependencies( catalog );
        Func<string, string?> readText = p => File.Exists( p ) ? File.ReadAllText( p ) : null;

        // A base adds CK.Audit; the deployment over it inherits it (a comment, a "$BASE" and other keys are ignored).
        var staging = """
            {
              // The packages of the Apps.
              "Deployment": { "Apps": { "$Front": { "Packages": [ "CK.Audit" ] } } }
            }
            """;
        var production = """{ "$BASE": "#Staging", "AppContexts": { "Front": { "App": { "ExcludedTypes": [] } } } }""";
        var (configuration, settings) = EditorAppSets.ReadDeployment( TestHelper.Monitor, file, centralText, [staging, production] ).ShouldNotBeNull();
        var app = configuration.AllApps.ShouldHaveSingleItem();
        settings.GetPackages( app.Name ).ShouldBe( ["CK.Audit"] );
        var set = EditorAppSets.Read( app, dependencies, readText, settings.GetPackages( app.Name ) );
        // The paths are the solution's: the same App path and App project as the central set.
        var centralSet = EditorAppSets.Read( central.AllApps.First(), dependencies, readText );
        set.AppPath.ShouldBe( centralSet.AppPath );
        set.ProjectFile.ShouldBe( centralSet.ProjectFile );
        centralSet.DeploymentPackages.ShouldBeEmpty();
        centralSet.References.ShouldBe( ["CK.Far"] );
        centralSet.ExcludedPackages.ShouldBe( ["CK.Zone"] );
        // The added package and its closure are references; the merged "ExcludedTypes" is the deployment's.
        set.DeploymentPackages.ShouldBe( ["CK.Audit"] );
        set.Heads.ShouldBe( ["CK.Far"] );
        set.References.ShouldBe( ["CK.Audit", "CK.Far", "CK.Mail"] );
        set.BroughtBy["CK.Mail"].ShouldBe( ["CK.Audit"] );
        set.ExcludedPackages.ShouldBeEmpty();
        set.Key.ShouldNotBe( centralSet.Key );

        // An array replaces the inherited one (a JSON Merge Patch).
        var replaced = """{ "$BASE": "#Staging", "Deployment": { "Apps": { "$Front": { "Packages": [ "CK.Zone" ] } } } }""";
        EditorAppSets.ReadDeployment( TestHelper.Monitor, file, centralText, [staging, replaced] ).ShouldNotBeNull()
                     .Settings.GetPackages( "$Front" ).ShouldBe( ["CK.Zone"] );
        // An invalid layer (while it is edited) gives no sets.
        EditorAppSets.ReadDeployment( TestHelper.Monitor, file, centralText, ["{ \"Deployment\": "] ).ShouldBeNull();
        EditorAppSets.ReadDeployment( TestHelper.Monitor, file, centralText, ["""{ "Deployment": 3 }"""] ).ShouldBeNull();
    }

    [TestCase( " Sample.Mail ,  CK.Mail ", "Sample.Mail, CK.Mail" )]
    [TestCase( "Sample.Outer+Inner, CK.Mail", "Sample.Outer+Inner, CK.Mail" )]
    [TestCase( "*, CK.Mail", null )]
    [TestCase( "Sample.Mail", null )]
    [TestCase( "Sample.Mail, ", null )]
    [TestCase( ", CK.Mail", null )]
    public void a_type_of_the_Types_is_its_assembly_qualified_name( string typeName, string? expected )
    {
        if( expected != null ) ConfiguratorEditorService.CheckTypeEntry( typeName ).ShouldBe( expected );
        else Should.Throw<CKException>( () => ConfiguratorEditorService.CheckTypeEntry( typeName ) );
    }

    // The local code of an App: an assembly that declares configurable types.
    static LocalCodeAnalysis LocalCode( string assembly, params (string FullName, string Kind, string Name)[] types ) => LocalCode( assembly, null, types );

    // With the source files of its types (each one is its own configuration model).
    static LocalCodeAnalysis LocalCode( string assembly, Func<string, string?>? sourcePath, params (string FullName, string Kind, string Name)[] types )
        => new()
        {
            Date = new DateTime( 2026, 12, 8, 10, 0, 0, DateTimeKind.Utc ),
            Assemblies =
            [
                new LocalAssembly( Guid.NewGuid(), new AssemblyAnalysis
                {
                    Name = assembly,
                    Role = AssemblyRole.Model,
                    Types = types.Select( t => new TypeAnalysis
                    {
                        FullName = t.FullName,
                        CSharpName = t.FullName,
                        Configurable = new CK.Configurator.Catalog.ConfigurableType( t.Kind, t.Name, false ),
                        Singleton = t.Kind == "ConfigurableSingleton" ? t.Name : null,
                        SourcePath = sourcePath?.Invoke( t.FullName ),
                        ConfigurationModelSourcePath = sourcePath?.Invoke( t.FullName )
                    } ).ToList()
                } )
            ]
        };

    [Test]
    public void the_local_code_replaces_the_package_of_the_same_name()
    {
        // The solution builds the package itself (the configurator's own solution: its App references CK.Configurator as
        // a project, its profile has the package): the local code is what the App uses.
        var catalog = _catalog.WithLocalCode( TestHelper.Monitor, [LocalCode( "CK.Mail", ("Sample.Mail", "PartyFeature", "Mail") )] );
        catalog.Packages.Count.ShouldBe( _catalog.Packages.Count );
        catalog.FindConfigurable( "Mail" ).ShouldHaveSingleItem().Package.IsLocal.ShouldBeTrue();
        catalog.FindType( "Sample.Mail" ).ShouldNotBeNull().Package.IsLocal.ShouldBeTrue();
        // Without the local code, the package is back.
        var back = catalog.WithLocalCode( TestHelper.Monitor, [] );
        back.Packages.Count.ShouldBe( _catalog.Packages.Count );
        back.FindConfigurable( "Mail" ).ShouldHaveSingleItem().Package.IsLocal.ShouldBeFalse();
    }

    [Test]
    public void the_local_code_of_an_App_is_in_its_set_only()
    {
        // A.App declares the "Demo" singleton and the "Local" feature (excluded by the App); B.App is the local code of $B.
        var catalog = _catalog.WithLocalCode( TestHelper.Monitor,
                                              [LocalCode( "A.App", ("Sample.Demo", "ConfigurableSingleton", "Demo"), ("Sample.Local", "PartyFeature", "Local") )] );
        var demo = catalog.FindSingleton( "Demo" ).ShouldNotBeNull();
        demo.Package.IsLocal.ShouldBeTrue();
        demo.Package.PackageId.ShouldBe( "A.App" );
        catalog.Packages.Count.ShouldBe( _catalog.Packages.Count + 1 );
        // Again: the local pseudo packages are replaced.
        catalog.WithLocalCode( TestHelper.Monitor, [] ).Packages.Count.ShouldBe( _catalog.Packages.Count );

        var a = Set( ["A.App"], heads: ["CK.Mail"], references: ["CK.Mail"], excludedTypes: ["Sample.Local, A.App"] );
        // The worker doesn't know the local code: the exclusion matches nothing for it.
        a.Result = new AppSetResult { Models = ["CK.Mail"], Kept = ["CK.Mail"], UnmatchedExcludedTypes = ["Sample.Local, A.App"] };
        a.ComputeTypes( catalog );
        a.ConfigurableTypes.ShouldBe( ["Sample.Mail", "Sample.Demo"] );
        a.ExcludedConfigurableTypes.ShouldBe( [new EditorExcludedType( "Sample.Local", "Sample.Local, A.App" )] );
        var b = new EditorAppSet( "AppContexts:B:App", "$B", "B.App.csproj", ["B.App"], ["CK.Mail"], [], ["CK.Mail"],
                                  new Dictionary<string, IReadOnlyList<string>>(), [], [], [] );
        b.Result = new AppSetResult { Models = ["CK.Mail"], Kept = ["CK.Mail"] };
        b.ComputeTypes( catalog );
        b.ConfigurableTypes.ShouldBe( ["Sample.Mail"] );

        EditorNodeData[] nodes =
        [
            new( $"{_app}:ExcludedTypes", "ExcludedTypes", 3, "Array", """[ "Sample.Local, A.App" ]""", null ),
            new( $"{_app}:Demo", "Demo", 3, "Object", null, null, "Singleton", "Demo" ),
            new( "AppContexts:B:App:Demo", "Demo", 3, "Object", null, null, "Singleton", "Demo" )
        ];
        var problems = new List<EditorProblemData>();
        EditorAppSets.Check( [a, b], nodes, catalog, isCentral: true, problems );
        foreach( var x in problems ) TestHelper.Monitor.Info( $"{x.Severity} {x.Path}: {x.Message} [{x.Fix} {x.FixArgument}]" );
        // In its App, the local code is fine (its exclusion too); in another App, it is not in the set (no package to add).
        var p = problems.ShouldHaveSingleItem();
        p.Path.ShouldBe( "AppContexts:B:App:Demo" );
        p.Severity.ShouldBe( "Warning" );
        p.Message.ShouldBe( "'Demo' is not in the set of the App '$B': it is the local code 'A.App' of another App (a type of the local code exists only in its App)." );
        p.Fix.ShouldBeNull();
    }

    [Test]
    public void the_local_code_not_analyzed_yet_is_an_Info()
    {
        var a = Set( ["A.App", "A.Shared"], heads: ["CK.Mail"], references: ["CK.Mail"] );
        var local = new EditorLocalCode();
        var problems = new List<EditorProblemData>();
        local.Check( [a], problems );
        var p = problems.ShouldHaveSingleItem();
        p.Path.ShouldBe( _app );
        p.Severity.ShouldBe( "Info" );
        p.Message.ShouldContain( "('A.App', 'A.Shared') is not analyzed yet" );
        // A local project that the analysis doesn't have (added since).
        local.Set( "A", LocalCode( "A.App" ) );
        problems.Clear();
        local.Check( [a], problems );
        problems.ShouldHaveSingleItem().Message.ShouldContain( "('A.Shared') is not analyzed yet" );
        local.Set( "A", new LocalCodeAnalysis { Date = DateTime.UtcNow, Assemblies = [.. LocalCode( "A.App" ).Assemblies, .. LocalCode( "A.Shared" ).Assemblies] } );
        problems.Clear();
        local.Check( [a], problems );
        problems.ShouldBeEmpty();
        EditorLocalCode.AppContextOf( a ).ShouldBe( "A" );
    }

    [Test]
    public async Task the_editor_computes_the_sets_with_the_worker_of_the_catalog_Async()
    {
        var stack = ConfiguratorCommandsTests.CreateStack();
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration
        {
            CacheRoot = Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ),
            AnalyzerProject = "CK.Configurator.Catalog.Worker/CK.Configurator.Catalog.Worker.csproj"
        } );
        (await catalogs.OpenAsync( TestHelper.Monitor, stack, "2026.11.22-0.uc.0.ci.0" )).ShouldNotBeNull();

        var root = Path.Combine( TestHelper.TestProjectFolder, "bin", "AppSets", "Worker" );
        if( Directory.Exists( root ) ) Directory.Delete( root, recursive: true );
        Directory.CreateDirectory( root );
        File.WriteAllText( Path.Combine( root, "ckonf.jsonc" ), $$"""
            {
              "$configurator": { "World": {{System.Text.Json.JsonSerializer.Serialize( stack )}}, "Version": "2026.11.22-0.uc.0.ci.0" },
              "AppContexts": {
                "Front": {
                  "App": {
                    "ExcludedTypes": [ "*, CK.AspNet", "*, CK.Nope" ]
                  }
                }
              }
            }
            """ );
        var folder = Path.Combine( root, "Front.App" );
        Directory.CreateDirectory( folder );
        File.WriteAllText( Path.Combine( folder, "Front.App.csproj" ), """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="CK.AppIdentity.TransportLayer" Version="1.0.0" />
                <PackageReference Include="CK.AppIdentity.HttpEndpoint" Version="1.0.0" />
              </ItemGroup>
            </Project>
            """ );
        var editor = new ConfiguratorEditorService( catalogs );
        var s = await editor.OpenAsync( TestHelper.Monitor, root );
        foreach( var p in s.Problems ) TestHelper.Monitor.Info( $"{p.Severity} {p.Path}: {p.Message} [{p.Fix} {p.FixArgument}]" );
        // Every Model of the references is in the set; CK.AspNet (that HttpEndpoint brings) is cut.
        var r = s.Apps.ShouldHaveSingleItem().Result.ShouldNotBeNull();
        r.Kept.ShouldContain( "CK.AppIdentity.HttpEndpoint" );
        r.Kept.ShouldContain( "CK.AppIdentity.TransportLayer" );
        r.Cut.ShouldBe( ["CK.AspNet"] );
        s.Problems.ShouldContain( p => p.Path == "AppContexts:Front:App:ExcludedTypes" && p.Severity == "Warning" && p.FixArgument == "*, CK.Nope" );
        s.Problems.ShouldNotContain( p => p.FixArgument == "*, CK.AspNet" );

        // The set is cached by what it depends on: the same configuration doesn't ask the worker again.
        (await editor.GetStateAsync( TestHelper.Monitor )).Problems.Count.ShouldBe( s.Problems.Count );
        await editor.CloseAsync( TestHelper.Monitor );
    }

    [Test]
    public async Task the_local_code_of_an_App_types_its_sections_Async()
    {
        var stack = ConfiguratorCommandsTests.CreateStack();
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration
        {
            CacheRoot = Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ),
            AnalyzerProject = "CK.Configurator.Catalog.Worker/CK.Configurator.Catalog.Worker.csproj"
        } );
        (await catalogs.OpenAsync( TestHelper.Monitor, stack, "2026.11.22-0.uc.0.ci.0" )).ShouldNotBeNull();

        var root = Path.Combine( TestHelper.TestProjectFolder, "bin", "AppSets", "Local" );
        if( Directory.Exists( root ) ) Directory.Delete( root, recursive: true );
        Directory.CreateDirectory( root );
        File.WriteAllText( Path.Combine( root, "ckonf.jsonc" ), $$"""
            {
              "$configurator": { "World": {{System.Text.Json.JsonSerializer.Serialize( stack )}}, "Version": "2026.11.22-0.uc.0.ci.0" },
              "AppContexts": {
                "Front": {
                  "App": {
                    "Demo": { "Name": "x" }
                  }
                }
              }
            }
            """ );
        var folder = Path.Combine( root, "Front.App" );
        Directory.CreateDirectory( folder );
        File.WriteAllText( Path.Combine( folder, "Front.App.csproj" ), """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="CK.AppIdentity.TransportLayer" Version="1.0.0" />
              </ItemGroup>
            </Project>
            """ );
        var editor = new ConfiguratorEditorService( catalogs );
        var s = await editor.OpenAsync( TestHelper.Monitor, root );
        // Not analyzed: "Demo" is unknown.
        s.Problems.ShouldContain( p => p.Path == "AppContexts:Front:App" && p.Severity == "Info" && p.Message.Contains( "('Front.App') is not analyzed yet" ) );
        s.Problems.ShouldContain( p => p.Path == "AppContexts:Front:App:Demo" && p.Message.Contains( "Unknown key 'Demo'" ) );

        // Analyzed (by the check of the builders): "Demo" is the singleton of the local code, in the set of the App.
        var analysis = LocalCode( "Front.App", ("Front.DemoConfiguration", "ConfigurableSingleton", "Demo") );
        editor.LocalCode.Set( "Front", analysis );
        s = await editor.GetStateAsync( TestHelper.Monitor );
        foreach( var p in s.Problems ) TestHelper.Monitor.Info( $"{p.Severity} {p.Path}: {p.Message} [{p.Fix} {p.FixArgument}]" );
        s.Problems.ShouldNotContain( p => p.Path.StartsWith( "AppContexts:Front:App" ) );
        var demo = s.Nodes.Single( n => n.Path == "AppContexts:Front:App:Demo" );
        demo.Role.ShouldBe( "Singleton" );
        demo.TypeName.ShouldBe( "Demo" );
        s.Apps.ShouldHaveSingleItem().ConfigurableTypes.ShouldContain( "Front.DemoConfiguration" );
        s.Catalog.ShouldNotBeNull().Packages.Where( p => p.IsLocal ).Select( p => p.PackageId ).ShouldBe( ["Front.App"] );

        // A type of the local code opens its source file (and the one of its configuration model): only an existing file
        // of the folder of the solution. Nothing is opened by the tests.
        var opened = new List<string>();
        editor.SystemOpen = opened.Add;
        var source = Path.Combine( folder, "DemoConfiguration.cs" );
        File.WriteAllText( source, "// The source." );
        var outside = Path.Combine( TestHelper.TestProjectFolder, "bin", "AppSets", "Outside.cs" );
        File.WriteAllText( outside, "// Outside." );
        editor.LocalCode.Set( "Front", LocalCode( "Front.App",
                                                  n => n switch { "Front.DemoConfiguration" => source, "Front.Outside" => outside, _ => null },
                                                  ("Front.DemoConfiguration", "ConfigurableSingleton", "Demo"),
                                                  ("Front.Outside", "ConfigurableSingleton", "Outside"),
                                                  ("Front.NoSource", "ConfigurableSingleton", "NoSource") ) );
        await editor.OpenItemAsync( TestHelper.Monitor, null, "TypeSource", "Front.DemoConfiguration" );
        await editor.OpenItemAsync( TestHelper.Monitor, null, "ModelSource", "Front.DemoConfiguration" );
        opened.ShouldBe( [source, source] );
        (await Should.ThrowAsync<CKException>( () => editor.OpenItemAsync( TestHelper.Monitor, null, "TypeSource", "Front.Outside" ) ))
            .Message.ShouldContain( "is not in the folder of the solution" );
        (await Should.ThrowAsync<CKException>( () => editor.OpenItemAsync( TestHelper.Monitor, null, "TypeSource", "Front.NoSource" ) ))
            .Message.ShouldContain( "has no local source file" );
        (await Should.ThrowAsync<CKException>( () => editor.OpenItemAsync( TestHelper.Monitor, null, "TypeSource", "CK.Core.Unknown" ) ))
            .Message.ShouldContain( "is not a type of the local code" );
        File.Delete( source );
        (await Should.ThrowAsync<CKException>( () => editor.OpenItemAsync( TestHelper.Monitor, null, "TypeSource", "Front.DemoConfiguration" ) ))
            .Message.ShouldContain( "doesn't exist" );
        opened.Count.ShouldBe( 2 );
        File.Delete( outside );

        // The analysis is kept in the cache: the solution opened again has it.
        await editor.CloseAsync( TestHelper.Monitor );
        var file = Path.Combine( EditorLocalCode.GetRoot( catalogs.Cache.Root, root ), $"Front.v{PackageAnalysis.Format}.json" );
        Directory.CreateDirectory( Path.GetDirectoryName( file )! );
        File.WriteAllBytes( file, CatalogJson.WriteLocal( analysis ) );
        s = await editor.OpenAsync( TestHelper.Monitor, root );
        s.Problems.ShouldNotContain( p => p.Path.StartsWith( "AppContexts:Front:App" ) );
        await editor.CloseAsync( TestHelper.Monitor );
        File.Delete( file );
    }

    [Test]
    public async Task a_deployment_view_has_the_packages_that_the_deployment_adds_Async()
    {
        var stack = ConfiguratorCommandsTests.CreateStack();
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration
        {
            CacheRoot = Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ),
            AnalyzerProject = "CK.Configurator.Catalog.Worker/CK.Configurator.Catalog.Worker.csproj"
        } );
        (await catalogs.OpenAsync( TestHelper.Monitor, stack, "2026.11.22-0.uc.0.ci.0" )).ShouldNotBeNull();

        var root = Path.Combine( TestHelper.TestProjectFolder, "bin", "AppSets", "Deployment" );
        if( Directory.Exists( root ) ) Directory.Delete( root, recursive: true );
        Directory.CreateDirectory( root );
        File.WriteAllText( Path.Combine( root, "ckonf.jsonc" ), $$"""
            {
              "$configurator": { "World": {{System.Text.Json.JsonSerializer.Serialize( stack )}}, "Version": "2026.11.22-0.uc.0.ci.0" },
              "AppContexts": { "Front": { "App": {} } }
            }
            """ );
        var folder = Path.Combine( root, "Front.App" );
        Directory.CreateDirectory( folder );
        var projectFile = Path.Combine( folder, "Front.App.csproj" );
        var projectText = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="CK.AppIdentity.TransportLayer" Version="1.0.0" />
              </ItemGroup>
            </Project>
            """;
        File.WriteAllText( projectFile, projectText );
        // The "Globalization" singleton (CK.Globalization.Abstractions) is configured by both deployments: "#Production" adds
        // its package, "#Test" doesn't.
        const string section = """ "AppContexts": { "Front": { "App": { "Globalization": {} } } } """;
        Directory.CreateDirectory( Path.Combine( root, "Deployment", "#Production" ) );
        File.WriteAllText( Path.Combine( root, "Deployment", "#Production", "ckonf.jsonc" ),
                           $$"""{ "Deployment": { "Apps": { "$Front": { "Packages": [ "CK.Globalization.Abstractions" ] } } }, {{section}} }""" );
        Directory.CreateDirectory( Path.Combine( root, "Deployment", "#Test" ) );
        var testFile = Path.Combine( root, "Deployment", "#Test", "ckonf.jsonc" );
        File.WriteAllText( testFile, $$"""{ {{section}} }""" );

        var editor = new ConfiguratorEditorService( catalogs );
        var s = await editor.OpenAsync( TestHelper.Monitor, root );
        const string path = "AppContexts:Front:App:Globalization";
        s.Apps.ShouldHaveSingleItem().References.ShouldNotContain( "CK.Globalization.Abstractions" );

        s = await editor.GetStateAsync( TestHelper.Monitor, "#Production" );
        foreach( var p in s.Problems ) TestHelper.Monitor.Info( $"#Production: {p.Severity} {p.Path}: {p.Message} [{p.Fix} {p.FixArgument}]" );
        var production = s.Apps.ShouldHaveSingleItem();
        production.DeploymentPackages.ShouldBe( ["CK.Globalization.Abstractions"] );
        production.Result.ShouldNotBeNull().Kept.ShouldContain( "CK.Globalization.Abstractions" );
        s.Problems.ShouldNotContain( p => p.Path == path );

        // In "#Test", the section is not in the set: the fix adds the package to the deployment, not to the App project.
        s = await editor.GetStateAsync( TestHelper.Monitor, "#Test" );
        foreach( var p in s.Problems ) TestHelper.Monitor.Info( $"#Test: {p.Severity} {p.Path}: {p.Message} [{p.Fix} {p.FixArgument}]" );
        var problem = s.Problems.Where( p => p.Path == path && p.Fix == EditorProblemData.AddPackageFix ).ShouldHaveSingleItem();
        problem.FixArgument.ShouldBe( "CK.Globalization.Abstractions" );
        s = await editor.AddAppPackageAsync( TestHelper.Monitor, "#Test", problem.Path, problem.FixArgument! );
        s.View.ShouldBe( "#Test" );
        s.Problems.ShouldNotContain( p => p.Path == path );
        s.Apps.ShouldHaveSingleItem().DeploymentPackages.ShouldBe( ["CK.Globalization.Abstractions"] );
        s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
        File.ReadAllText( projectFile ).ShouldBe( projectText );
        System.Text.Json.Nodes.JsonNode.Parse( File.ReadAllText( testFile ) )!["Deployment"]!["Apps"]!["$Front"]!["Packages"]!
              .AsArray().Select( n => (string?)n ).ShouldBe( ["CK.Globalization.Abstractions"] );
        // The central view is unchanged.
        s = await editor.GetStateAsync( TestHelper.Monitor, null );
        s.Apps.ShouldHaveSingleItem().References.ShouldNotContain( "CK.Globalization.Abstractions" );
        await editor.CloseAsync( TestHelper.Monitor );
    }

    [Test]
    public async Task the_packages_of_an_App_are_the_references_of_its_App_project_Async()
    {
        var stack = ConfiguratorCommandsTests.CreateStack();
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration
        {
            CacheRoot = Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ),
            AnalyzerProject = "CK.Configurator.Catalog.Worker/CK.Configurator.Catalog.Worker.csproj"
        } );
        var opened = (await catalogs.OpenAsync( TestHelper.Monitor, stack, "2026.11.22-0.uc.0.ci.0" )).ShouldNotBeNull();
        var clientVersion = opened.Catalog.Packages.Single( p => p.PackageId == "CK.AppIdentity.PartyClient" ).Version;

        var root = Path.Combine( TestHelper.TestProjectFolder, "bin", "AppSets", "Commands" );
        if( Directory.Exists( root ) ) Directory.Delete( root, recursive: true );
        Directory.CreateDirectory( root );
        var centralFile = Path.Combine( root, "ckonf.jsonc" );
        File.WriteAllText( centralFile, $$"""
            {
              "$configurator": { "World": {{System.Text.Json.JsonSerializer.Serialize( stack )}}, "Version": "2026.11.22-0.uc.0.ci.0" },
              "AppContexts": {
                "Front": {
                  "App": {
                    "Types": [ "*, CK.AppIdentity.TransportLayer" ],
                    "ExcludedTypes": [ "*, CK.AspNet" ]
                  }
                }
              }
            }
            """ );
        var folder = Path.Combine( root, "Front.App" );
        Directory.CreateDirectory( folder );
        var projectFile = Path.Combine( folder, "Front.App.csproj" );
        // No package of the catalog of the fixture brings another one: the heads are not redundant (the optimization is
        // tested with a fake catalog).
        var projectText = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="CK.AppIdentity.TransportLayer" Version="1.0.0" />
                <PackageReference Include="CK.AppIdentity.HttpEndpoint" Version="1.0.0" />
              </ItemGroup>
              <ItemGroup>
                <ProjectReference Include="..\CK.IO.DynamicConfiguration\CK.IO.DynamicConfiguration.csproj" />
              </ItemGroup>
            </Project>
            """;
        File.WriteAllText( projectFile, projectText );
        // A local project named like a package of the catalog: the App has it as local code.
        Directory.CreateDirectory( Path.Combine( root, "CK.IO.DynamicConfiguration" ) );
        File.WriteAllText( Path.Combine( root, "CK.IO.DynamicConfiguration", "CK.IO.DynamicConfiguration.csproj" ), """<Project Sdk="Microsoft.NET.Sdk" />""" );
        var editor = new ConfiguratorEditorService( catalogs );
        var s = await editor.OpenAsync( TestHelper.Monitor, root );
        const string app = "AppContexts:Front:App";
        string? Value( EditorSnapshot s, string key ) => s.Nodes.FirstOrDefault( n => n.Path == $"{app}:{key}" )?.Value;
        foreach( var p in s.Problems ) TestHelper.Monitor.Info( $"{p.Severity} {p.Path}: {p.Message} [{p.Fix} {p.FixArgument}]" );
        s.Problems.ShouldContain( p => p.Path == $"{app}:Types" && p.Severity == "Error"
                                       && p.Fix == EditorProblemData.MakeReferenceFix && p.FixArgument == "CK.AppIdentity.TransportLayer" );
        s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.OptimizeOutFix );

        // The fix "MakeReference" of a package that the App project references: only "Types" changes (the path of a
        // problem designates the App).
        s = await editor.AddAppPackageAsync( TestHelper.Monitor, null, $"{app}:Types", "CK.AppIdentity.TransportLayer" );
        Value( s, "Types" ).ShouldBe( "[]" );
        s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.MakeReferenceFix );
        // A brought package (not a package of the catalog of the fixture) that is excluded is included again.
        s = await editor.IncludeAgainAsync( TestHelper.Monitor, null, app, "*,CK.AspNet" );
        Value( s, "ExcludedTypes" ).ShouldBe( "[]" );
        s.Apps.ShouldHaveSingleItem().Result.ShouldNotBeNull().Kept.ShouldContain( "CK.AspNet" );
        s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
        File.ReadAllText( projectFile ).ShouldBe( projectText );

        // The candidates: the packages out of the set; the impact of one before adding it.
        var candidates = await editor.GetAppPackageCandidatesAsync( TestHelper.Monitor, app );
        candidates.ShouldNotContain( c => c.PackageId == "CK.AppIdentity.TransportLayer" || c.PackageId == "CK.AppIdentity.HttpEndpoint" );
        // The fixture's packages reference their dependencies directly: an exclusion cuts nothing but itself here (CutBy is
        // tested with a fake catalog).
        candidates.ShouldAllBe( c => c.CutBy.Count == 0 );
        // A local project of the App is not a candidate: its PackageReference would duplicate it.
        opened.Catalog.Packages.Single( p => p.PackageId == "CK.IO.DynamicConfiguration" ).IsModel.ShouldBeTrue();
        candidates.ShouldNotContain( c => c.PackageId == "CK.IO.DynamicConfiguration" );
        candidates.Single( c => c.PackageId == "CK.AppIdentity.PartyClient" ).IsReferenced.ShouldBeFalse();
        var impact = await editor.GetAppPackageImpactAsync( TestHelper.Monitor, app, "CK.AppIdentity.PartyClient" );
        impact.AddsReference.ShouldBeTrue();
        impact.OptimizedOut.ShouldBeEmpty();
        impact.NewPackages.ShouldContain( "CK.AppIdentity.PartyClient" );
        impact.LeavingPackages.ShouldBeEmpty();
        impact.Problems.ShouldBeEmpty();
        // Q4: what it makes available to declare; no other App (the solution has one).
        TestHelper.Monitor.Info( $"Opt-in: {string.Join( ", ", impact.OptInTypes )}." );
        impact.OptInTypes.ShouldNotContain( t => t.EndsWith( "(ConfigurableRealObject)" ) );
        impact.OtherApps.ShouldBeEmpty();

        // A package that the App doesn't reference: its PackageReference (the heads that it brings would be optimized out).
        s = await editor.AddAppPackageAsync( TestHelper.Monitor, null, app, "CK.AppIdentity.PartyClient" );
        s.IsDirty.ShouldBeTrue();
        // The edited App project is a file of the state (S12a): not a view, saved with them.
        var file = s.Files.ShouldHaveSingleItem();
        file.Name.ShouldBe( "Front.App/Front.App.csproj" );
        Path.GetFullPath( file.FilePath ).ShouldBe( Path.GetFullPath( projectFile ) );
        file.IsDirty.ShouldBeTrue();
        file.IsNew.ShouldBeFalse();
        file.ChangedOnDisk.ShouldBeFalse();
        s.Documents.ShouldNotContain( d => Path.GetFullPath( d.FilePath ) == Path.GetFullPath( projectFile ) );
        var withClient = projectText.Replace( """<PackageReference Include="CK.AppIdentity.HttpEndpoint" Version="1.0.0" />""",
                                            $"""
                                            <PackageReference Include="CK.AppIdentity.HttpEndpoint" Version="1.0.0" />
                                                <PackageReference Include="CK.AppIdentity.PartyClient" Version="{clientVersion}" />
                                            """ );
        s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
        File.ReadAllText( projectFile ).ShouldBe( withClient );
        s.Files.ShouldHaveSingleItem().IsDirty.ShouldBeFalse();
        s.Apps.ShouldHaveSingleItem().Heads.ShouldBe( ["CK.AppIdentity.TransportLayer", "CK.AppIdentity.HttpEndpoint", "CK.AppIdentity.PartyClient"] );

        // Undone, redone.
        s = await editor.UndoAsync( TestHelper.Monitor );
        s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
        File.ReadAllText( projectFile ).ShouldBe( projectText );
        s = await editor.RedoAsync( TestHelper.Monitor );
        s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
        File.ReadAllText( projectFile ).ShouldBe( withClient );

        // Q2: an exclusion tells what leaves the set before it is done (HttpEndpoint brings CK.AspNet).
        var exclusion = await editor.GetExclusionImpactAsync( TestHelper.Monitor, app, "*,CK.AspNet" );
        TestHelper.Monitor.Info( $"Leaving: {string.Join( ", ", exclusion.Leaving )}; types: {string.Join( ", ", exclusion.LeavingTypes )}; problems: {string.Join( " ", exclusion.Problems )}." );
        exclusion.Entry.ShouldBe( "*, CK.AspNet" );
        exclusion.Leaving.ShouldContain( "CK.AspNet" );
        exclusion.Leaving.ShouldNotContain( "CK.AppIdentity.HttpEndpoint" );
        // No requirement of the fixture is broken: nothing else to exclude.
        exclusion.Problems.ShouldBeEmpty();
        exclusion.Requirers.ShouldNotBeNull().ShouldBeEmpty();
        // A head that nothing else brings is removed, never excluded (neither its preview nor the command).
        (await Should.ThrowAsync<CKException>( () => editor.GetExclusionImpactAsync( TestHelper.Monitor, app, "*, CK.AppIdentity.HttpEndpoint" ) ))
            .Message.ShouldContain( "remove it rather than excluding it" );
        await Should.ThrowAsync<CKException>( () => editor.ExcludeAppPackageAsync( TestHelper.Monitor, null, app, "*, CK.AppIdentity.HttpEndpoint" ) );
        // With the requirers: one edit, the entries normalized and deduplicated.
        s = await editor.ExcludeAppPackageAsync( TestHelper.Monitor, null, app, "*,CK.AspNet", ["Some.Type, Some.Assembly", "*, CK.AspNet"] );
        Value( s, "ExcludedTypes" ).ShouldBe( """[ "*, CK.AspNet", "Some.Type, Some.Assembly" ]""" );
        (await editor.GetExclusionImpactAsync( TestHelper.Monitor, app, "*, CK.AspNet" )).Problems.ShouldBe( ["'*, CK.AspNet' is already excluded."] );
        s = await editor.UndoAsync( TestHelper.Monitor );
        Value( s, "ExcludedTypes" ).ShouldBe( "[]" );

        // Removing a head: the impact tells what leaves; a brought package is not a head.
        impact = await editor.GetAppPackageImpactAsync( TestHelper.Monitor, app, "CK.AppIdentity.HttpEndpoint", removal: true );
        impact.LeavingPackages.ShouldContain( "CK.AppIdentity.HttpEndpoint" );
        impact.LeavingPackages.ShouldContain( "CK.AspNet" );
        // PartyClient brings it too.
        impact.LeavingPackages.ShouldNotContain( "CK.AppIdentity" );
        impact.NewPackages.ShouldBeEmpty();
        await Should.ThrowAsync<CKException>( () => editor.RemoveAppPackageAsync( TestHelper.Monitor, null, app, "CK.AspNet" ) );
        // Its exclusion written by hand: a warning whose fix removes the reference, and the exclusion goes with it.
        s = await editor.SetValueAsync( TestHelper.Monitor, null, $"{app}:ExcludedTypes", """[ "*, CK.AppIdentity.HttpEndpoint" ]""" );
        s.Problems.ShouldContain( p => p.Severity == "Warning" && p.Fix == EditorProblemData.RemoveReferenceFix && p.FixArgument == "CK.AppIdentity.HttpEndpoint" );
        s = await editor.RemoveAppPackageAsync( TestHelper.Monitor, null, app, "CK.AppIdentity.HttpEndpoint" );
        Value( s, "ExcludedTypes" ).ShouldBe( "[]" );
        s.Apps.ShouldHaveSingleItem().Result.ShouldNotBeNull().Kept.ShouldNotContain( "CK.AspNet" );
        s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
        File.ReadAllText( projectFile ).ShouldNotContain( "HttpEndpoint" );

        // Q6: "Add a type...": the public types of the assemblies of the packages are suggested, a name is added.
        var typeCandidates = await editor.GetAppTypeCandidatesAsync( TestHelper.Monitor, app );
        TestHelper.Monitor.Info( $"{typeCandidates.Count} type candidates." );
        typeCandidates.ShouldContain( t => t.EndsWith( ", CK.AppIdentity.TransportLayer", StringComparison.Ordinal ) );
        var added = typeCandidates.First( t => t.EndsWith( ", CK.AppIdentity.TransportLayer", StringComparison.Ordinal ) );
        s = await editor.AddAppTypeAsync( TestHelper.Monitor, null, app, "  " + added.Replace( ", ", " ,  " ) );
        Value( s, "Types" ).ShouldBe( $"""[ "{added}" ]""" );
        (await editor.GetAppTypeCandidatesAsync( TestHelper.Monitor, app )).ShouldNotContain( added );
        await Should.ThrowAsync<CKException>( () => editor.AddAppTypeAsync( TestHelper.Monitor, null, app, "*, CK.AppIdentity" ) );
        s = await editor.UndoAsync( TestHelper.Monitor );
        Value( s, "Types" ).ShouldBe( "[]" );

        // A single type is excluded, and removed from the "Types".
        s = await editor.ExcludeAppPackageAsync( TestHelper.Monitor, null, app, "No.Such.Type, CK.AppIdentity.TransportLayer" );
        Value( s, "ExcludedTypes" ).ShouldBe( """[ "No.Such.Type, CK.AppIdentity.TransportLayer" ]""" );
        s.Problems.ShouldContain( p => p.Severity == "Warning" && p.FixArgument == "No.Such.Type, CK.AppIdentity.TransportLayer" );
        s = await editor.SetValueAsync( TestHelper.Monitor, null, $"{app}:Types", """[ "Some.Type, Some.Assembly" ]""" );
        s = await editor.RemoveAppTypeAsync( TestHelper.Monitor, null, app, "Some.Type, Some.Assembly" );
        Value( s, "Types" ).ShouldBe( "[]" );
        await editor.CloseAsync( TestHelper.Monitor );
    }

    [TestCase( "  " )]
    [TestCase( "\t" )]
    public void a_PackageReference_is_added_and_removed_with_the_layout_of_the_project( string unit )
    {
        var nl = "\r\n";
        var text = $"<Project Sdk=\"Microsoft.NET.Sdk\">{nl}{nl}{unit}<PropertyGroup>{nl}{unit}{unit}<TargetFramework>net10.0</TargetFramework>{nl}{unit}</PropertyGroup>{nl}{nl}</Project>{nl}";
        // No PackageReference: a new ItemGroup before </Project>.
        var added = ProjectFileEditor.AddPackageReference( TestHelper.Monitor, text, "CK.Mail", "1.0.0" );
        added.ShouldBe( $"<Project Sdk=\"Microsoft.NET.Sdk\">{nl}{nl}{unit}<PropertyGroup>{nl}{unit}{unit}<TargetFramework>net10.0</TargetFramework>{nl}{unit}</PropertyGroup>{nl}{nl}"
                        + $"{unit}<ItemGroup>{nl}{unit}{unit}<PackageReference Include=\"CK.Mail\" Version=\"1.0.0\" />{nl}{unit}</ItemGroup>{nl}</Project>{nl}" );
        ProjectFileEditor.HasPackageReference( added, "ck.mail" ).ShouldBeTrue();
        // After the last one, with its indentation.
        var twice = ProjectFileEditor.AddPackageReference( TestHelper.Monitor, added, "CK.Audit", "2.0.0" );
        twice.ShouldContain( $"<PackageReference Include=\"CK.Mail\" Version=\"1.0.0\" />{nl}{unit}{unit}<PackageReference Include=\"CK.Audit\" Version=\"2.0.0\" />{nl}" );
        // Removed: its line, then the ItemGroup that becomes empty (and its blank line).
        ProjectFileEditor.RemovePackageReference( TestHelper.Monitor, twice, "CK.Audit" ).ShouldBe( added );
        ProjectFileEditor.RemovePackageReference( TestHelper.Monitor, added, "CK.Mail" ).ShouldBe( text.Replace( $"{nl}{nl}</Project>", $"{nl}</Project>" ) );
        ProjectFileEditor.RemovePackageReference( TestHelper.Monitor, text, "CK.Mail" ).ShouldBeNull();
    }

    [Test]
    public void a_PackageReference_in_a_comment_or_with_a_body_is_handled()
    {
        var text = """
            <Project>
              <ItemGroup>
                <PackageReference Include="CK.Audit">
                  <Version>1.0.0</Version>
                </PackageReference>
                <!-- <PackageReference Include="CK.Mail" Version="0.1.0" /> -->
              </ItemGroup>
            </Project>
            """.ReplaceLineEndings( "\n" );
        ProjectFileEditor.HasPackageReference( text, "CK.Mail" ).ShouldBeFalse();
        ProjectFileEditor.RemovePackageReference( TestHelper.Monitor, text, "CK.Mail" ).ShouldBeNull();
        // The comment keeps the ItemGroup (it follows the removed element: the comments right above an element go with it).
        ProjectFileEditor.RemovePackageReference( TestHelper.Monitor, text, "CK.Audit" ).ShouldBe( """
            <Project>
              <ItemGroup>
                <!-- <PackageReference Include="CK.Mail" Version="0.1.0" /> -->
              </ItemGroup>
            </Project>
            """.ReplaceLineEndings( "\n" ) );
        ProjectFileEditor.AddPackageReference( TestHelper.Monitor, text, "CK.Zone", "3.0.0" ).ShouldContain( "</PackageReference>\n    <PackageReference Include=\"CK.Zone\" Version=\"3.0.0\" />\n    <!--" );
    }
}
