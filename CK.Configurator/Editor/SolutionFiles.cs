using CK.Packaging.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CK.Configurator;

/// <summary>
/// The files that the configurator writes when it sets up a solution (D6): a new solution (its <c>.slnx</c>, its
/// <c>ckonf.json</c>, its <c>nuget.config</c>...), the projects of an AppContext (its Builder) and of an App (its
/// <c>.App</c> and <c>.Host</c>), the edits of the <c>.slnx</c>, and the engines of a Builder.
/// <para>
/// The SDK and the target framework are constants of the configurator version (an upgrade is another configurator).
/// The new files use CRLF on Windows, LF elsewhere (<see cref="Environment.NewLine"/>).
/// </para>
/// </summary>
static class SolutionFiles
{
    /// <summary>
    /// The target framework of the projects.
    /// </summary>
    public const string TargetFramework = "net10.0";

    /// <summary>
    /// The version of the SDK in the <c>global.json</c> (its major version can roll forward).
    /// </summary>
    public const string SdkVersion = "10.0.100";

    /// <summary>
    /// The package of a Builder: it runs the engine after the build of the Builder.
    /// </summary>
    public const string AppBuilderPackage = "CK.AppBuilder";

    /// <summary>
    /// What <see cref="AppBuilderPackage"/> brings (its dependency): the engines that come with it are never written.
    /// </summary>
    public const string AppBuilderEngine = "CK.Engine";

    /// <summary>
    /// The package of a Host: its bootstrap (<c>CKomposableAppHost.Run</c>) and the conventions of the host project.
    /// </summary>
    public const string AppHostPackage = "CK.AppHost";

    /// <summary>
    /// The package preselected in the packages of a new App.
    /// </summary>
    public const string DefaultAppPackage = "CK.AppIdentity";

    static string NL => Environment.NewLine;

    // Joins lines with the new line of the platform, with a final new line.
    static string Lines( params IEnumerable<string> lines ) => string.Concat( lines.Select( l => l + NL ) );

    static string X( string s ) => SecurityElement.Escape( s );

    /// <summary>
    /// The folder of the files of a <c>.slnx</c>.
    /// </summary>
    public const string SolutionItemsFolder = "/Solution Items/";

    /// <summary>
    /// The <c>.slnx</c> of a new solution: its files in "/Solution Items/".
    /// </summary>
    public static string Slnx() => Lines( "<Solution>",
                                          $"  <Folder Name=\"{SolutionItemsFolder}\">",
                                          "    <File Path=\".gitignore\" />",
                                          "    <File Path=\"ckonf.json\" />",
                                          "    <File Path=\"Directory.Build.props\" />",
                                          "    <File Path=\"global.json\" />",
                                          "    <File Path=\"nuget.config\" />",
                                          "  </Folder>",
                                          "</Solution>" );

    /// <summary>
    /// The central configuration of a new solution: its domain, the source of its catalog, no AppContext.
    /// </summary>
    /// <param name="domain">The domain ("Acme/Shop").</param>
    /// <param name="globalDomainPrefix">The prefix of the domain that the names of the projects leave out.</param>
    /// <param name="world">The World of the catalog.</param>
    /// <param name="version">The version of its profile.</param>
    /// <returns>The text.</returns>
    public static string Central( string domain, string globalDomainPrefix, string world, string version )
    {
        static string J( string s ) => JsonSerializer.Serialize( s );
        return Lines( "{",
                      "  // The central configuration of the solution (written by the configurator): the Builder of each AppContext",
                      "  // generates its own ckonf.json from it, then the appsettings.json of its hosts.",
                      $"  \"$configurator\": {{ \"World\": {J( world )}, \"Version\": {J( version )} }},",
                      $"  \"Domain\": {J( domain )},",
                      $"  \"GlobalDomainPrefix\": {J( globalDomainPrefix )},",
                      "  \"AppContexts\": {}",
                      "}" );
    }

    /// <summary>
    /// The <c>nuget.config</c> of a new solution: the feeds of the profile, never a credential (NuGet finds them where it
    /// always does: the user's configuration, the environment).
    /// </summary>
    /// <param name="feeds">The feeds of the profile.</param>
    /// <returns>The text.</returns>
    public static string NuGetConfig( IEnumerable<PublishedFeed> feeds )
    {
        var lines = new List<string> { "<configuration>",
                                       "  <!-- The feeds of the profile of the catalog (their credentials, when they need some, are the user's). -->",
                                       "  <packageSources>",
                                       "    <clear />" };
        lines.AddRange( feeds.Select( f => $"    <add key=\"{X( f.Name )}\" value=\"{X( f.Url )}\" />" ) );
        lines.Add( "  </packageSources>" );
        lines.Add( "</configuration>" );
        return Lines( lines );
    }

    /// <summary>
    /// The <c>global.json</c> of a new solution.
    /// </summary>
    public static string GlobalJson() => Lines( "{",
                                                "  \"sdk\": {",
                                                $"    \"version\": \"{SdkVersion}\",",
                                                "    \"rollForward\": \"latestMajor\",",
                                                "    \"allowPrerelease\": false",
                                                "  }",
                                                "}" );

    /// <summary>
    /// The <c>Directory.Build.props</c> of a new solution: what every project shares (a project of an App is not a
    /// package: each one says it, in a stack too).
    /// </summary>
    public static string DirectoryBuildProps() => Lines( "<Project>",
                                                         "  <PropertyGroup>",
                                                         "    <Nullable>enable</Nullable>",
                                                         "    <ImplicitUsings>disable</ImplicitUsings>",
                                                         "  </PropertyGroup>",
                                                         "</Project>" );

    /// <summary>
    /// The <c>.gitignore</c> of a new solution: the build outputs, the logs, the generated code of the hosts and what
    /// Yarn writes (the "#Dev" folder has its own).
    /// </summary>
    public static string GitIgnore() => Lines( "# The build outputs.",
                                               "[Bb]in/",
                                               "[Oo]bj/",
                                               "# The IDEs.",
                                               ".vs/",
                                               ".idea/",
                                               "*.user",
                                               "# The logs of the Builders and of the hosts.",
                                               "[Ll]ogs/",
                                               "# The generated code of the hosts (written by their Builder).",
                                               "$StObjGen/",
                                               "# Yarn (the client applications): no Zero-Install.",
                                               "node_modules/",
                                               ".yarn/*",
                                               "!.yarn/patches",
                                               "!.yarn/plugins",
                                               "!.yarn/releases",
                                               "!.yarn/sdks",
                                               "!.yarn/versions",
                                               "**/.yarn/install-state.gz",
                                               "**/.yarn/ck-install-state" );

    /// <summary>
    /// The <c>.App</c> project of an App: its packages are its <c>PackageReference</c>s (its heads).
    /// </summary>
    /// <param name="packages">The packages and their version.</param>
    /// <returns>The text.</returns>
    public static string AppProject( IEnumerable<(string Id, string Version)> packages )
    {
        var lines = new List<string> { "<Project Sdk=\"Microsoft.NET.Sdk\">",
                                       "  <PropertyGroup>",
                                       $"    <TargetFramework>{TargetFramework}</TargetFramework>",
                                       "    <IsPackable>false</IsPackable>",
                                       "    <!-- The engine discovers the App in its bin folder: its packages are copied there. -->",
                                       "    <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>",
                                       "  </PropertyGroup>",
                                       "  <!-- The packages of the App: its set is every Model package that they bring. -->",
                                       "  <ItemGroup>" };
        lines.AddRange( packages.Select( p => PackageReference( p.Id, p.Version ) ) );
        lines.Add( "  </ItemGroup>" );
        lines.Add( "</Project>" );
        return Lines( lines );
    }

    /// <summary>
    /// The <c>.Host</c> project of an App: an executable that references its App and the Builder of its AppContext.
    /// </summary>
    /// <param name="appHostVersion">The version of <see cref="AppHostPackage"/>.</param>
    /// <param name="appProject">The path of the App project, relative to the Host project.</param>
    /// <param name="builderProject">The path of the Builder project, relative to the Host project.</param>
    /// <returns>The text.</returns>
    public static string HostProject( string appHostVersion, string appProject, string builderProject )
        => Lines( "<Project Sdk=\"Microsoft.NET.Sdk\">",
                  "  <PropertyGroup>",
                  $"    <TargetFramework>{TargetFramework}</TargetFramework>",
                  "    <OutputType>Exe</OutputType>",
                  "    <IsPackable>false</IsPackable>",
                  "  </PropertyGroup>",
                  "  <ItemGroup>",
                  "    <!-- The bootstrap of the host (Program.cs) and the conventions of the host project. -->",
                  PackageReference( AppHostPackage, appHostVersion ),
                  $"    <ProjectReference Include=\"{X( appProject )}\" />",
                  "  </ItemGroup>",
                  "  <ItemGroup>",
                  "    <!-- The Builder of the AppContext writes the generated code of the host: this orders the builds. -->",
                  $"    <ProjectReference Include=\"{X( builderProject )}\" ReferenceOutputAssembly=\"false\" Private=\"false\" />",
                  "  </ItemGroup>",
                  "</Project>" );

    /// <summary>
    /// The <c>Program.cs</c> of a Host.
    /// </summary>
    public static string HostProgram() => Lines( "return CK.Core.CKomposableAppHost.Run( args );" );

    /// <summary>
    /// The <c>Properties/launchSettings.json</c> of a Host: it runs in the Development environment.
    /// </summary>
    /// <param name="hostName">The name of the Host project.</param>
    /// <returns>The text.</returns>
    public static string LaunchSettings( string hostName )
        => Lines( "{",
                  "  \"profiles\": {",
                  $"    {JsonSerializer.Serialize( hostName )}: {{",
                  "      \"commandName\": \"Project\",",
                  "      \"environmentVariables\": {",
                  "        \"DOTNET_ENVIRONMENT\": \"Development\"",
                  "      }",
                  "    }",
                  "  }",
                  "}" );

    /// <summary>
    /// The Builder project of an AppContext: CK.AppBuilder, the engines that its Apps require and the references to
    /// their App projects.
    /// </summary>
    /// <param name="appBuilderVersion">The version of <see cref="AppBuilderPackage"/>.</param>
    /// <param name="engines">The engines and their version.</param>
    /// <param name="appProjects">The paths of the App projects, relative to the Builder project.</param>
    /// <returns>The text.</returns>
    public static string BuilderProject( string appBuilderVersion, IEnumerable<(string Id, string Version)> engines, IEnumerable<string> appProjects )
    {
        var lines = new List<string> { "<Project Sdk=\"Microsoft.NET.Sdk\">",
                                       "  <PropertyGroup>",
                                       $"    <TargetFramework>{TargetFramework}</TargetFramework>",
                                       "    <IsPackable>false</IsPackable>",
                                       "  </PropertyGroup>",
                                       "  <!-- CK.AppBuilder runs the engine after the build; the engines are the ones that the packages of the Apps require. -->",
                                       "  <ItemGroup>",
                                       PackageReference( AppBuilderPackage, appBuilderVersion ) };
        lines.AddRange( engines.Select( e => PackageReference( e.Id, e.Version ) ) );
        lines.Add( "  </ItemGroup>" );
        lines.Add( "  <!-- The App projects: a change in one of them builds the Builder again (and the code of its host). -->" );
        lines.Add( "  <ItemGroup>" );
        lines.AddRange( appProjects.Select( p => $"    <ProjectReference Include=\"{X( p )}\" />" ) );
        lines.Add( "  </ItemGroup>" );
        lines.Add( "</Project>" );
        return Lines( lines );
    }

    /// <summary>
    /// The <c>Program.cs</c> of a Builder.
    /// </summary>
    public static string BuilderProgram() => Lines( "return await CK.Setup.CKomposableAppBuilder.RunAsync();" );

    static string PackageReference( string id, string version ) => $"    <PackageReference Include=\"{X( id )}\" Version=\"{X( version )}\" />";

    /// <summary>
    /// The path of a project from a folder, as MSBuild writes it ('\' separated).
    /// </summary>
    /// <param name="fromFolder">The folder of the referencing project.</param>
    /// <param name="projectFile">The referenced project file.</param>
    /// <returns>The relative path.</returns>
    public static string RelativeProjectPath( string fromFolder, string projectFile )
        => System.IO.Path.GetRelativePath( fromFolder, projectFile ).Replace( '/', '\\' );

    #region The .slnx
    static readonly Regex _comment = new( "<!--.*?-->", RegexOptions.Singleline | RegexOptions.CultureInvariant );
    static readonly Regex _folder = new( """<Folder\b[^>]*?\bName\s*=\s*"(?<n>[^"]*)"[^>]*?(?:/>|>(?<c>.*?)</Folder\s*>)""", RegexOptions.Singleline | RegexOptions.CultureInvariant );
    static readonly Regex _project = Item( "Project" );
    static readonly Regex _file = Item( "File" );
    static readonly Regex _solutionClose = new( """</Solution\s*>""", RegexOptions.CultureInvariant );

    // An item of a .slnx with its path ("Project", "File").
    static Regex Item( string element ) => new( $$$"""<{{{element}}}\b[^>]*?\bPath\s*=\s*"(?<p>[^"]*)"[^>]*?(?:/>|>.*?</{{{element}}}\s*>)""", RegexOptions.Singleline | RegexOptions.CultureInvariant );

    static string Mask( string text ) => _comment.Replace( text, m => new string( ' ', m.Length ) );

    static string SlnxPath( string path ) => path.Replace( '\\', '/' );

    /// <summary>
    /// Gets the paths of the projects of a <c>.slnx</c> ('/' separated).
    /// </summary>
    /// <param name="text">The text of the <c>.slnx</c>.</param>
    /// <returns>The paths.</returns>
    public static IReadOnlyList<string> GetSlnxProjects( string text )
        => _project.Matches( Mask( text ) ).Select( m => SlnxPath( m.Groups["p"].Value ) ).ToList();

    /// <summary>
    /// Gets the name of the folder of the <c>.slnx</c> that holds a project ("/Front/"), null when it is at the root.
    /// </summary>
    /// <param name="text">The text of the <c>.slnx</c>.</param>
    /// <param name="path">The path of the project.</param>
    /// <returns>The folder name or null.</returns>
    public static string? FindSlnxFolder( string text, string path )
    {
        var masked = Mask( text );
        foreach( Match f in _folder.Matches( masked ) )
        {
            if( _project.Matches( f.Groups["c"].Value ).Any( p => SlnxPath( p.Groups["p"].Value ).Equals( SlnxPath( path ), StringComparison.OrdinalIgnoreCase ) ) )
            {
                return f.Groups["n"].Value;
            }
        }
        return null;
    }

    /// <summary>
    /// Adds projects to a <c>.slnx</c>: at the end of a folder (created at the end of the solution when it doesn't exist),
    /// or at the end of the solution. A project that is already there is skipped.
    /// </summary>
    /// <param name="text">The text of the <c>.slnx</c>.</param>
    /// <param name="folder">The folder ("/Front/"), null for the root.</param>
    /// <param name="paths">The paths of the projects, relative to the solution.</param>
    /// <returns>The new text.</returns>
    public static string AddSlnxProjects( string text, string? folder, IEnumerable<string> paths ) => AddSlnxItems( text, folder, paths, "Project", _project );

    /// <summary>
    /// Adds files to a <c>.slnx</c>, as <see cref="AddSlnxProjects(string, string?, IEnumerable{string})"/> does for projects.
    /// </summary>
    /// <param name="text">The text of the <c>.slnx</c>.</param>
    /// <param name="folder">The folder ("/Solution Items/"), null for the root.</param>
    /// <param name="paths">The paths of the files, relative to the solution.</param>
    /// <returns>The new text.</returns>
    public static string AddSlnxFiles( string text, string? folder, IEnumerable<string> paths ) => AddSlnxItems( text, folder, paths, "File", _file );

    static string AddSlnxItems( string text, string? folder, IEnumerable<string> paths, string element, Regex item )
    {
        var existing = item.Matches( Mask( text ) ).Select( m => SlnxPath( m.Groups["p"].Value ) ).ToList();
        var added = paths.Select( SlnxPath ).Where( p => !existing.Contains( p, StringComparer.OrdinalIgnoreCase ) ).ToList();
        if( added.Count == 0 ) return text;
        var nl = NewLine( text );
        var masked = Mask( text );
        if( folder != null )
        {
            var f = _folder.Matches( masked ).FirstOrDefault( m => m.Groups["n"].Value.Equals( folder, StringComparison.OrdinalIgnoreCase ) );
            if( f != null && f.Groups["c"].Success )
            {
                // Before its </Folder>, at the indentation of the folder plus two spaces.
                int close = f.Index + f.Length - "</Folder>".Length;
                while( close > 0 && text[close] != '<' ) --close;
                var indent = Indentation( text, f.Index ) + "  ";
                int lineStart = LineStart( text, close );
                var block = string.Concat( added.Select( p => $"{indent}<{element} Path=\"{X( p )}\" />{nl}" ) );
                if( text.AsSpan( lineStart, close - lineStart ).IsWhiteSpace() ) return text.Insert( lineStart, block );
                return text.Insert( close, nl + block );
            }
            var group = $"  <Folder Name=\"{X( folder )}\">{nl}"
                        + string.Concat( added.Select( p => $"    <{element} Path=\"{X( p )}\" />{nl}" ) )
                        + $"  </Folder>{nl}";
            return InsertBeforeSolutionClose( text, masked, group );
        }
        return InsertBeforeSolutionClose( text, masked, string.Concat( added.Select( p => $"  <{element} Path=\"{X( p )}\" />{nl}" ) ) );
    }

    static string InsertBeforeSolutionClose( string text, string masked, string block )
    {
        var close = _solutionClose.Matches( masked ).LastOrDefault()
                    ?? throw new InvalidOperationException( "The solution file has no </Solution>." );
        int lineStart = LineStart( text, close.Index );
        if( text.AsSpan( lineStart, close.Index - lineStart ).IsWhiteSpace() ) return text.Insert( lineStart, block );
        return text.Insert( close.Index, NewLine( text ) + block );
    }

    /// <summary>
    /// Removes projects from a <c>.slnx</c> (their lines when they are alone on them), then the folders that become empty.
    /// </summary>
    /// <param name="text">The text of the <c>.slnx</c>.</param>
    /// <param name="paths">The paths of the projects, relative to the solution.</param>
    /// <returns>The new text.</returns>
    public static string RemoveSlnxProjects( string text, IEnumerable<string> paths )
    {
        var removed = new HashSet<string>( paths.Select( SlnxPath ), StringComparer.OrdinalIgnoreCase );
        // From the end: the indices before a removal are kept.
        foreach( var m in _project.Matches( Mask( text ) ).Reverse() )
        {
            if( removed.Contains( SlnxPath( m.Groups["p"].Value ) ) ) text = RemoveSpan( text, m.Index, m.Index + m.Length );
        }
        foreach( var f in _folder.Matches( Mask( text ) ).Reverse() )
        {
            if( f.Groups["c"].Success && string.IsNullOrWhiteSpace( f.Groups["c"].Value ) ) text = RemoveSpan( text, f.Index, f.Index + f.Length );
        }
        return text;
    }

    static string NewLine( string text )
    {
        int i = text.IndexOf( '\n' );
        return i < 0 ? Environment.NewLine : (i > 0 && text[i - 1] == '\r' ? "\r\n" : "\n");
    }

    static int LineStart( string text, int index ) => index == 0 ? 0 : text.LastIndexOf( '\n', index - 1 ) + 1;

    static string Indentation( string text, int index )
    {
        int start = LineStart( text, index );
        var before = text.AsSpan( start, index - start );
        return before.IsWhiteSpace() ? before.ToString() : "";
    }

    // Removes [start, end[: with its whole lines when only whitespace surrounds it on them.
    static string RemoveSpan( string text, int start, int end )
    {
        int lineStart = LineStart( text, start );
        int lineEnd = text.IndexOf( '\n', end );
        lineEnd = lineEnd < 0 ? text.Length : lineEnd + 1;
        if( text.AsSpan( lineStart, start - lineStart ).IsWhiteSpace() && text.AsSpan( end, lineEnd - end ).IsWhiteSpace() )
        {
            start = lineStart;
            end = lineEnd;
        }
        return text.Remove( start, end - start );
    }
    #endregion

    #region The engines of a Builder
    /// <summary>
    /// Gets the engines that packages require: the <c>[RequiredEngine]</c> of the Model assemblies of their closure, and
    /// the ones that these engines require, with the packages they bring (an engine is the package named after its
    /// assembly): CK.SqlServer.Setup.Runtime brings CK.Setupable.Runtime that requires CK.Setupable.Engine.
    /// </summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="packages">The packages (their closure in the catalog is considered).</param>
    /// <returns>The names of the required engines.</returns>
    public static IReadOnlySet<string> RequiredEngines( Catalog.Catalog catalog, IEnumerable<string> packages )
    {
        var byId = catalog.Packages.ToDictionary( p => p.PackageId, StringComparer.OrdinalIgnoreCase );
        var dependencies = EditorAppSets.CatalogDependencies( catalog );
        var required = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        var todo = new Queue<string>();
        foreach( var id in EditorAppSets.CloseReferences( packages, dependencies ) )
        {
            foreach( var a in byId[id].Assemblies.Where( a => a.Role is Catalog.AssemblyRole.Model or Catalog.AssemblyRole.ModelDefiner ) )
            {
                foreach( var e in a.RequiredEngines ) todo.Enqueue( e.Name );
            }
        }
        while( todo.TryDequeue( out var e ) )
        {
            if( !required.Add( e ) || !byId.ContainsKey( e ) ) continue;
            // An engine, and what it brings, can require other engines.
            foreach( var p in EditorAppSets.CloseReferences( [e], dependencies ) )
            {
                foreach( var r in byId[p].Assemblies.SelectMany( a => a.RequiredEngines ) ) todo.Enqueue( r.Name );
            }
        }
        return required;
    }

    /// <summary>
    /// Gets the required engines that a Builder doesn't have (directly or brought by its references, CK.AppBuilder or the
    /// App projects): only the ones that no other missing engine brings.
    /// </summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="builderReferences">The <c>PackageReference</c>s of the Builder.</param>
    /// <param name="appPackages">The packages of the Apps of the AppContext (the closure of their references).</param>
    /// <returns>The engines to add, ordered by name.</returns>
    public static IReadOnlyList<string> MissingEngines( Catalog.Catalog catalog,
                                                       IReadOnlyCollection<string> builderReferences,
                                                       IEnumerable<string> appPackages )
    {
        var apps = appPackages.ToList();
        var required = RequiredEngines( catalog, apps );
        var dependencies = EditorAppSets.CatalogDependencies( catalog );
        var kept = builderReferences.ToList();
        if( kept.Contains( AppBuilderPackage, StringComparer.OrdinalIgnoreCase ) ) kept.Add( AppBuilderEngine );
        var brought = EditorAppSets.CloseReferences( kept.Concat( apps ), dependencies ).ToHashSet( StringComparer.OrdinalIgnoreCase );
        brought.UnionWith( kept );
        var missing = required.Where( e => !brought.Contains( e ) ).ToList();
        return missing.Where( e => !missing.Any( m => !m.Equals( e, StringComparison.OrdinalIgnoreCase )
                                                      && EditorAppSets.CloseReferences( [m], dependencies ).Contains( e, StringComparer.OrdinalIgnoreCase ) ) )
                      .Order( StringComparer.OrdinalIgnoreCase )
                      .ToList();
    }

    /// <summary>
    /// Gets what synchronizes the engines of a Builder with the packages of its Apps (L10'): its engines become the
    /// smallest set of the required ones (<see cref="MissingEngines"/> from its other references). An engine is a package
    /// of the catalog with an engine assembly: the other references (CK.AppBuilder, a package outside the catalog) are
    /// never removed. The packages come from one profile: an engine that no Model requires anymore is not needed.
    /// </summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="builderReferences">The <c>PackageReference</c>s of the Builder.</param>
    /// <param name="appPackages">The packages of the Apps of the AppContext (the closure of their references).</param>
    /// <returns>The engines to add and the ones to remove, ordered by name.</returns>
    public static (IReadOnlyList<string> Added, IReadOnlyList<string> Removed) EngineChanges( Catalog.Catalog catalog,
                                                                                            IReadOnlyCollection<string> builderReferences,
                                                                                            IEnumerable<string> appPackages )
    {
        var engines = builderReferences.Where( r => IsEngine( catalog, r ) ).ToList();
        var others = builderReferences.Where( r => !IsEngine( catalog, r ) ).ToList();
        var target = MissingEngines( catalog, others, appPackages );
        var added = target.Where( e => !engines.Contains( e, StringComparer.OrdinalIgnoreCase ) ).ToList();
        var removed = engines.Where( e => !target.Contains( e, StringComparer.OrdinalIgnoreCase ) )
                             .Order( StringComparer.OrdinalIgnoreCase )
                             .ToList();
        return (added, removed);
    }

    /// <summary>
    /// Gets the engines that the other references of a Builder bring (their NuGet dependencies): a Builder that references
    /// them too has a redundant reference.
    /// </summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="builderReferences">The <c>PackageReference</c>s of the Builder.</param>
    /// <param name="engines">The engines to consider (the removed ones of <see cref="EngineChanges"/>).</param>
    /// <returns>The engines that another reference brings.</returns>
    public static IReadOnlyList<string> BroughtEngines( Catalog.Catalog catalog,
                                                        IReadOnlyCollection<string> builderReferences,
                                                        IEnumerable<string> engines )
    {
        var dependencies = EditorAppSets.CatalogDependencies( catalog );
        return engines.Where( e => EditorAppSets.CloseReferences( builderReferences.Where( r => !r.Equals( e, StringComparison.OrdinalIgnoreCase ) ), dependencies )
                                                .Contains( e, StringComparer.OrdinalIgnoreCase ) )
                      .ToList();
    }

    /// <summary>
    /// Gets whether a package is an engine: a package of the catalog with an engine assembly.
    /// </summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="packageId">The package identifier.</param>
    /// <returns>True for an engine.</returns>
    public static bool IsEngine( Catalog.Catalog catalog, string packageId )
        => catalog.Packages.Any( p => p.PackageId.Equals( packageId, StringComparison.OrdinalIgnoreCase )
                                      && p.Assemblies.Any( a => a.Role == Catalog.AssemblyRole.Engine ) );
    #endregion
}
