using CK.Testing;
using NUnit.Framework;
using Shouldly;
using System;
using System.IO;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.LocalFileSystem.Tests;

[TestFixture]
public class LocalFoldersTests
{
    static string CreateTree()
    {
        var root = Path.GetFullPath( Path.Combine( TestHelper.TestProjectFolder, "bin", "LocalFolders" ) );
        if( Directory.Exists( root ) )
        {
            foreach( var d in new DirectoryInfo( root ).EnumerateDirectories( "*", SearchOption.AllDirectories ) ) d.Attributes = FileAttributes.Normal;
            Directory.Delete( root, recursive: true );
        }
        Directory.CreateDirectory( Path.Combine( root, "Solution" ) );
        File.WriteAllText( Path.Combine( root, "Solution", "ckonf.jsonc" ), "{}" );
        File.WriteAllText( Path.Combine( root, "Solution", "Solution.slnx" ), "<Solution />" );
        Directory.CreateDirectory( Path.Combine( root, "OnlySlnx" ) );
        File.WriteAllText( Path.Combine( root, "OnlySlnx", "A.slnx" ), "<Solution />" );
        // A match is in the folder itself, never in a subfolder.
        Directory.CreateDirectory( Path.Combine( root, "deep", "Sub" ) );
        File.WriteAllText( Path.Combine( root, "deep", "Sub", "ckonf.jsonc" ), "{}" );
        Directory.CreateDirectory( Path.Combine( root, "Empty" ) );
        var hidden = Directory.CreateDirectory( Path.Combine( root, "Hidden" ) );
        hidden.Attributes |= FileAttributes.Hidden;
        Directory.CreateDirectory( Path.Combine( root, ".dotted" ) );
        File.WriteAllText( Path.Combine( root, "root.slnx" ), "<Solution />" );
        return root;
    }

    [Test]
    public void a_listing_has_the_subfolders_sorted_with_their_matches()
    {
        var root = CreateTree();
        LocalFolders.CheckFolder( root ).ShouldBeNull();
        var l = LocalFolders.List( root + Path.DirectorySeparatorChar, ["ckonf.jsonc", "*.slnx"] );
        l.Folder.ShouldBe( root );
        l.Parent.ShouldBe( Path.GetDirectoryName( root ) );
        l.Matches.ShouldBe( ["root.slnx"] );
        l.Folders.Select( f => f.Name ).ShouldBe( [".dotted", "deep", "Empty", "Hidden", "OnlySlnx", "Solution"] );
        // Outside Windows, .NET gives the hidden attribute to a dotted name and ignores the one set on "Hidden".
        bool windows = OperatingSystem.IsWindows();
        string[] hidden = windows ? ["Hidden"] : [".dotted"];
        l.Folders.Where( f => f.IsHidden ).Select( f => f.Name ).ShouldBe( hidden );
        l.Folders.Single( f => f.Name == "Solution" ).Matches.ShouldBe( ["ckonf.jsonc", "Solution.slnx"] );
        l.Folders.Single( f => f.Name == "OnlySlnx" ).Matches.ShouldBe( ["A.slnx"] );
        l.Folders.Single( f => f.Name == "deep" ).Matches.ShouldBeEmpty();
        l.Folders.Single( f => f.Name == "Solution" ).Path.ShouldBe( Path.Combine( root, "Solution" ) );
        l.Roots.ShouldNotBeEmpty();
        l.Home.ShouldBe( Environment.GetFolderPath( Environment.SpecialFolder.UserProfile ) );
        // A dotted name can be hidden, and the hidden folders can be ignored.
        string[] dottedHidden = windows ? [".dotted", "Hidden"] : [".dotted"];
        string[] notHidden = windows ? [".dotted", "deep", "Empty", "OnlySlnx", "Solution"] : ["deep", "Empty", "Hidden", "OnlySlnx", "Solution"];
        string[] notDottedNorHidden = windows ? ["deep", "Empty", "OnlySlnx", "Solution"] : ["deep", "Empty", "Hidden", "OnlySlnx", "Solution"];
        LocalFolders.List( root, [], dottedNamesAreHidden: true ).Folders.Where( f => f.IsHidden ).Select( f => f.Name ).ShouldBe( dottedHidden );
        LocalFolders.List( root, [], ignoreHiddenFolders: true ).Folders.Select( f => f.Name ).ShouldBe( notHidden );
        LocalFolders.List( root, [], dottedNamesAreHidden: true, ignoreHiddenFolders: true ).Folders.Select( f => f.Name ).ShouldBe( notDottedNorHidden );
        // Without pattern, nothing matches.
        LocalFolders.List( root, [] ).Folders.ShouldAllBe( f => f.Matches.Count == 0 );
        // The home folder by default.
        LocalFolders.List( null, [] ).Folder.ShouldBe( Path.TrimEndingDirectorySeparator( LocalFolders.Home ) );
    }

    [Test]
    public void a_root_has_no_parent()
    {
        var root = LocalFolders.Roots()[0];
        LocalFolders.List( root, [] ).Parent.ShouldBeNull();
    }

    [Test]
    public void the_folder_to_list_must_be_an_existing_full_path()
    {
        LocalFolders.CheckFolder( null ).ShouldBeNull();
        LocalFolders.CheckFolder( "" ).ShouldBeNull();
        LocalFolders.CheckFolder( "relative" ).ShouldNotBeNull();
        LocalFolders.CheckFolder( Path.Combine( TestHelper.TestProjectFolder, "does-not-exist" ) ).ShouldNotBeNull();
    }

    [TestCase( "ckonf.jsonc", true )]
    [TestCase( "*.slnx", true )]
    [TestCase( "a?c.*", true )]
    [TestCase( "", false )]
    [TestCase( "../x", false )]
    [TestCase( "..\\x", false )]
    [TestCase( "..", false )]
    [TestCase( "sub/ckonf.jsonc", false )]
    public void a_marker_pattern_is_a_file_name( string pattern, bool valid )
    {
        (LocalFolders.CheckMarkerPatterns( [pattern] ) == null).ShouldBe( valid );
    }

    [Test]
    public void the_number_of_marker_patterns_is_limited()
    {
        LocalFolders.CheckMarkerPatterns( Enumerable.Range( 0, LocalFolders.MaxMarkerPatterns ).Select( i => $"{i}.txt" ).ToList() ).ShouldBeNull();
        LocalFolders.CheckMarkerPatterns( Enumerable.Range( 0, LocalFolders.MaxMarkerPatterns + 1 ).Select( i => $"{i}.txt" ).ToList() ).ShouldNotBeNull();
    }

    [TestCase( "New folder", true )]
    [TestCase( "v1.0", true )]
    [TestCase( "", false )]
    [TestCase( " lead", false )]
    [TestCase( "trail ", false )]
    [TestCase( "dot.", false )]
    [TestCase( ".", false )]
    [TestCase( "..", false )]
    [TestCase( "a/b", false )]
    [TestCase( "a\\b", false )]
    [TestCase( "CON", false )]
    [TestCase( "nul.txt", false )]
    [TestCase( "COM1", false )]
    [TestCase( "COM10", true )]
    [TestCase( "Console", true )]
    public void the_name_of_a_new_folder( string name, bool valid )
    {
        (LocalFolders.CheckFolderName( name ) == null).ShouldBe( valid );
    }

    [Test]
    public void a_folder_is_created_in_an_existing_one()
    {
        var root = CreateTree();
        LocalFolders.CheckNewFolder( root, "Solution" ).ShouldNotBeNull();
        LocalFolders.CheckNewFolder( root, "root.slnx" ).ShouldNotBeNull();
        LocalFolders.CheckNewFolder( Path.Combine( root, "missing" ), "X" ).ShouldNotBeNull();
        LocalFolders.CheckNewFolder( "relative", "X" ).ShouldNotBeNull();
        LocalFolders.CheckNewFolder( root, "New" ).ShouldBeNull();
        var created = LocalFolders.CreateFolder( root, "New" );
        created.ShouldBe( Path.Combine( root, "New" ) );
        Directory.Exists( created ).ShouldBeTrue();
        LocalFolders.CheckNewFolder( root, "New" ).ShouldNotBeNull();
    }
}
