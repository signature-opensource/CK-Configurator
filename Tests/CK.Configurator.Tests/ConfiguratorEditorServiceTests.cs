using CK.Core;
using CK.Testing;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using Shouldly;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.Configurator.Tests;

[TestFixture]
public class ConfiguratorEditorServiceTests
{
    const string _central = """
        {
          "$configurator": { "World": "https://github.com/signature-opensource/CK-Stack", "Version": "2026.11.24-0.uc.0.ci.0" },
          // The domain of the parties.
          "Domain": "CK",
          "AppContexts": {
            "App": {
              "App": {
                "Local": {
                  /* The endpoint. */
                  "HttpEndpoint": { "InProcess": true },
                  "Ports": [ 1, 2 ],
                  "Limit": -1.5,
                  "Nothing": null
                }
              }
            }
          }
        }
        """;

    const string _local = "AppContexts:App:App:Local";

    static ConfiguratorEditorService CreateEditor() => new( new ConfiguratorCatalogService( new ConfiguratorConfiguration() ) );

    static string CreateSolution( string name, string text, bool bom = false )
    {
        var folder = Path.Combine( TestHelper.TestProjectFolder, "bin", "Editor", name );
        Directory.CreateDirectory( folder );
        var bytes = Encoding.UTF8.GetBytes( text );
        if( bom ) bytes = Encoding.UTF8.GetPreamble().Concat( bytes ).ToArray();
        File.WriteAllBytes( Path.Combine( folder, "ckonf.jsonc" ), bytes );
        return folder;
    }

    [Test]
    public async Task opening_a_solution_gives_its_properties_comments_and_catalog_Async()
    {
        var editor = CreateEditor();
        (await editor.GetStateAsync( TestHelper.Monitor )).ShouldBe( EditorSnapshot.Closed );
        var s = await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "open", _central ) );
        s.CatalogWorld.ShouldBe( "https://github.com/signature-opensource/CK-Stack" );
        s.CatalogVersion.ShouldBe( "2026.11.24-0.uc.0.ci.0" );
        s.IsDirty.ShouldBeFalse();
        s.ChangedOnDisk.ShouldBeFalse();
        // Its catalog is not opened: nothing is checked.
        s.Problems.ShouldHaveSingleItem().Message.ShouldContain( "is not opened: the documents are not checked" );
        var domain = s.Nodes.Single( n => n.Path == "Domain" );
        domain.ShouldBe( new EditorNodeData( "Domain", "Domain", 0, "String", "\"CK\"", "The domain of the parties." ) );
        var endpoint = s.Nodes.Single( n => n.Path == _local + ":HttpEndpoint" );
        endpoint.Depth.ShouldBe( 4 );
        endpoint.Kind.ShouldBe( "Object" );
        endpoint.Value.ShouldBeNull();
        endpoint.Comment.ShouldBe( "The endpoint." );
        s.Nodes.Single( n => n.Path == _local + ":HttpEndpoint:InProcess" ).Kind.ShouldBe( "Boolean" );
        s.Nodes.Single( n => n.Path == _local + ":Ports" ).ShouldBe( new EditorNodeData( _local + ":Ports", "Ports", 4, "Array", "[ 1, 2 ]", null ) );
        s.Nodes.Single( n => n.Path == _local + ":Limit" ).Kind.ShouldBe( "Number" );
        s.Nodes.Single( n => n.Path == _local + ":Nothing" ).Kind.ShouldBe( "Null" );
        // Document order: a property is followed by the ones of its value.
        s.Nodes.Select( n => n.Name ).Take( 6 ).ShouldBe( ["$configurator", "World", "Version", "Domain", "AppContexts", "App"] );
    }

    [Test]
    public async Task an_object_is_edited_as_its_source_text_Async()
    {
        var editor = CreateEditor();
        await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "object-text", _central ) );
        // Its comments included, with a zero base indentation.
        var text = await editor.GetValueTextAsync( null, _local );
        text.ShouldBe( """
            {
              /* The endpoint. */
              "HttpEndpoint": { "InProcess": true },
              "Ports": [ 1, 2 ],
              "Limit": -1.5,
              "Nothing": null
            }
            """.ReplaceLineEndings( "\n" ) );
        (await editor.GetValueTextAsync( null, _local + ":Missing" )).ShouldBeNull();
        (await editor.GetValueTextAsync( null, _local + ":Limit" )).ShouldBe( "-1.5" );

        // Any edit of its content: the text is written back at its place and read again as written.
        var edited = text!.Replace( "\"Nothing\": null", "\"Added\": 3" );
        var s = await editor.SetValueAsync( TestHelper.Monitor, null, _local, edited );
        s.Nodes.ShouldNotContain( n => n.Name == "Nothing" );
        s.Nodes.Single( n => n.Path == _local + ":Added" ).Value.ShouldBe( "3" );
        s.Nodes.Single( n => n.Path == _local + ":HttpEndpoint" ).Comment.ShouldBe( "The endpoint." );
        (await editor.GetValueTextAsync( null, _local )).ShouldBe( edited );
    }

    [Test]
    public async Task the_comment_of_a_property_is_edited_with_its_value_Async()
    {
        var editor = CreateEditor();
        await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "comment-text", _central ) );
        // "Edit as JSON": the comment above the property, then its value.
        (await editor.GetValueTextAsync( null, "Domain" )).ShouldBe( "// The domain of the parties.\n\"CK\"" );
        (await editor.GetValueTextAsync( null, _local + ":HttpEndpoint" )).ShouldBe( "/* The endpoint. */\n{ \"InProcess\": true }" );

        // The comment of the text replaces the one of the property.
        var s = await editor.SetValueAsync( TestHelper.Monitor, null, "Domain", "// The domain.\n// Two lines.\n\"CK\"", withLeadingComments: true );
        s.Nodes.Single( n => n.Path == "Domain" ).Comment.ShouldBe( "The domain.\nTwo lines." );
        (await editor.GetValueTextAsync( null, "Domain" )).ShouldBe( "// The domain.\n// Two lines.\n\"CK\"" );
        // No comment removes it.
        s = await editor.SetValueAsync( TestHelper.Monitor, null, _local + ":HttpEndpoint", "{ \"InProcess\": false }", withLeadingComments: true );
        s.Nodes.Single( n => n.Path == _local + ":HttpEndpoint" ).Comment.ShouldBeNull();
        // A value alone (a form) keeps the comment.
        s = await editor.SetValueAsync( TestHelper.Monitor, null, "Domain", "\"Other\"" );
        s.Nodes.Single( n => n.Path == "Domain" ).Comment.ShouldBe( "The domain.\nTwo lines." );
    }

    [Test]
    public async Task edits_are_undone_and_redone_and_saved_with_the_comments_and_the_BOM_Async()
    {
        var folder = CreateSolution( "edits", _central, bom: true );
        var file = Path.Combine( folder, "ckonf.jsonc" );
        var editor = CreateEditor();
        await editor.OpenAsync( TestHelper.Monitor, folder );

        // The names are case insensitive.
        var s = await editor.SetValueAsync( TestHelper.Monitor, null, "domain", "\"Other\"" );
        s.IsDirty.ShouldBeTrue();
        s.CanUndo.ShouldBeTrue();
        s.Nodes.Single( n => n.Path == "Domain" ).Value.ShouldBe( "\"Other\"" );
        s = await editor.AddPropertyAsync( TestHelper.Monitor, null, _local, "PartyClient", "{ \"App\": { \"NgApp\": true } }" );
        s.Nodes.Single( n => n.Path == _local + ":PartyClient:App:NgApp" ).Value.ShouldBe( "true" );
        s = await editor.RemovePropertyAsync( TestHelper.Monitor, null, _local + ":Nothing" );
        s.Nodes.ShouldNotContain( n => n.Name == "Nothing" );

        s = await editor.UndoAsync( TestHelper.Monitor );
        s.Nodes.ShouldContain( n => n.Name == "Nothing" );
        s.CanRedo.ShouldBeTrue();
        s = await editor.RedoAsync( TestHelper.Monitor );
        s.Nodes.ShouldNotContain( n => n.Name == "Nothing" );
        s.CanRedo.ShouldBeFalse();

        s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
        s.IsDirty.ShouldBeFalse();
        var bytes = File.ReadAllBytes( file );
        bytes.AsSpan().StartsWith( Encoding.UTF8.GetPreamble() ).ShouldBeTrue();
        // The saved text keeps the newline of the file (the one of the checkout, here).
        var saved = Encoding.UTF8.GetString( bytes.AsSpan( 3 ) ).ReplaceLineEndings( "\n" );
        saved.ShouldContain( "// The domain of the parties.\n  \"Domain\": \"Other\"," );
        saved.ShouldContain( "/* The endpoint. */" );
        saved.ShouldNotContain( "Nothing" );

        // Undoing back to the saved text: not dirty.
        s = await editor.UndoAsync( TestHelper.Monitor );
        s.IsDirty.ShouldBeTrue();
        s = await editor.RedoAsync( TestHelper.Monitor );
        s.IsDirty.ShouldBeFalse();
    }

    [Test]
    public async Task a_change_on_disk_is_detected_and_the_save_must_overwrite_or_reload_Async()
    {
        var folder = CreateSolution( "disk", _central );
        var file = Path.Combine( folder, "ckonf.jsonc" );
        var editor = CreateEditor();
        await editor.OpenAsync( TestHelper.Monitor, folder );
        await editor.SetValueAsync( TestHelper.Monitor, null, "Domain", "\"Mine\"" );

        File.WriteAllText( file, _central.Replace( "\"CK\"", "\"Theirs\"" ) );
        (await editor.GetStateAsync( TestHelper.Monitor )).ChangedOnDisk.ShouldBeTrue();
        var ex = await Should.ThrowAsync<CKException>( () => editor.SaveAsync( TestHelper.Monitor, null, overwrite: false ) );
        ex.Message.ShouldContain( "changed on disk since it was read" );
        File.ReadAllText( file ).ShouldContain( "\"Theirs\"" );

        var s = await editor.ReloadAsync( TestHelper.Monitor, null );
        s.ChangedOnDisk.ShouldBeFalse();
        s.IsDirty.ShouldBeFalse();
        s.CanUndo.ShouldBeFalse();
        s.Nodes.Single( n => n.Path == "Domain" ).Value.ShouldBe( "\"Theirs\"" );

        await editor.SetValueAsync( TestHelper.Monitor, null, "Domain", "\"Mine\"" );
        File.WriteAllText( file, _central );
        s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: true );
        s.ChangedOnDisk.ShouldBeFalse();
        File.ReadAllText( file ).ShouldContain( "\"Mine\"" );
    }

    [Test]
    public async Task the_comment_of_a_page_is_written_wrapped_and_removed_in_one_undo_step_Async()
    {
        var editor = CreateEditor();
        await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "page-comment", _central ) );
        var paragraph = string.Join( ' ', Enumerable.Repeat( "word", 40 ) );
        var s = await editor.SetCommentAsync( TestHelper.Monitor, null, "AppContexts", paragraph + "\n\nSecond." );
        // The comment is read back with its lines (the client joins the lines of a paragraph).
        var comment = s.Nodes.Single( n => n.Path == "AppContexts" ).Comment.ShouldNotBeNull();
        comment.Split( '\n' ).ShouldAllBe( l => l.Length <= ConfiguratorEditorService.CommentWidth - 5 );
        comment.ShouldEndWith( "\n\nSecond." );
        var text = (await editor.GetValueTextAsync( null, "AppContexts" ))!;
        text.Split( '\n' ).Where( l => l.StartsWith( "//" ) ).ShouldAllBe( l => l.Length <= ConfiguratorEditorService.CommentWidth - 2 );
        text.ShouldContain( "\n//\n// Second.\n{" );
        // The comment above an object replaces its block comment.
        s = await editor.SetCommentAsync( TestHelper.Monitor, null, _local + ":HttpEndpoint", "The new endpoint." );
        s.Nodes.Single( n => n.Path == _local + ":HttpEndpoint" ).Comment.ShouldBe( "The new endpoint." );
        // Empty removes it; one undo step brings it back.
        s = await editor.SetCommentAsync( TestHelper.Monitor, null, _local + ":HttpEndpoint", "" );
        s.Nodes.Single( n => n.Path == _local + ":HttpEndpoint" ).Comment.ShouldBeNull();
        s = await editor.UndoAsync( TestHelper.Monitor );
        s.Nodes.Single( n => n.Path == _local + ":HttpEndpoint" ).Comment.ShouldBe( "The new endpoint." );
        (await Should.ThrowAsync<CKException>( () => editor.SetCommentAsync( TestHelper.Monitor, null, "Missing", "c" ) )).Message.ShouldContain( "doesn't exist" );

        // C4: the page of a type that is there by its type only: its section is written with its comment, one undo step.
        s = await editor.SetCommentAsync( TestHelper.Monitor, null, _local + ":Implicit:Feature", "Written with its section.", createSection: true );
        (await editor.GetValueTextAsync( null, _local + ":Implicit" ))!.ShouldBe( "{\n  // Written with its section.\n  \"Feature\": {}\n}" );
        var written = s.Nodes.Single( n => n.Path == _local + ":Implicit:Feature" );
        written.Kind.ShouldBe( "Object" );
        written.Comment.ShouldBe( "Written with its section." );
        s = await editor.UndoAsync( TestHelper.Monitor );
        s.Nodes.ShouldNotContain( n => n.Path.StartsWith( _local + ":Implicit" ) );
        // An existing property is only commented.
        s = await editor.SetCommentAsync( TestHelper.Monitor, null, _local + ":HttpEndpoint", "Only commented.", createSection: true );
        s.Nodes.Single( n => n.Path == _local + ":HttpEndpoint" ).Comment.ShouldBe( "Only commented." );
        await Should.ThrowAsync<ArgumentException>( () => editor.SetCommentAsync( TestHelper.Monitor, "#Production", _local + ":Implicit", "c", createSection: true ) );
    }

    [Test]
    public async Task a_ckonf_json_is_opened_and_moved_to_ckonf_jsonc_when_it_is_saved_Async()
    {
        var folder = CreateSolution( "former-name", _central );
        File.Move( Path.Combine( folder, "ckonf.jsonc" ), Path.Combine( folder, "ckonf.json" ), overwrite: true );
        var slnx = Path.Combine( folder, "former-name.slnx" );
        File.WriteAllText( slnx, "<Solution>\n  <Folder Name=\"/Solution Items/\">\n    <File Path=\"ckonf.json\" />\n  </Folder>\n</Solution>" );
        ConfiguratorEditorService.CheckSolutionFolder( folder ).ShouldBeNull();
        var editor = CreateEditor();
        await editor.OpenAsync( TestHelper.Monitor, folder );
        await editor.SetValueAsync( TestHelper.Monitor, null, "Domain", "\"Moved\"" );
        var s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
        s.IsDirty.ShouldBeFalse();
        s.ChangedOnDisk.ShouldBeFalse();
        File.Exists( Path.Combine( folder, "ckonf.json" ) ).ShouldBeFalse();
        File.ReadAllText( Path.Combine( folder, "ckonf.jsonc" ) ).ShouldContain( "// The domain of the parties." );
        File.ReadAllText( slnx ).ShouldBe( "<Solution>\n  <Folder Name=\"/Solution Items/\">\n    <File Path=\"ckonf.jsonc\" />\n  </Folder>\n</Solution>" );
        // The next save writes the new file.
        await editor.SetValueAsync( TestHelper.Monitor, null, "Domain", "\"Again\"" );
        await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
        File.ReadAllText( Path.Combine( folder, "ckonf.jsonc" ) ).ShouldContain( "\"Again\"" );

        // Both files: which one is right is unknown.
        File.WriteAllText( Path.Combine( folder, "ckonf.json" ), _central );
        ConfiguratorEditorService.CheckSolutionFolder( folder ).ShouldNotBeNull().ShouldContain( "which one is right is unknown" );
        File.Delete( Path.Combine( folder, "ckonf.json" ) );
        File.Delete( slnx );
    }

    [Test]
    public async Task errors_Async()
    {
        var editor = CreateEditor();
        (await Should.ThrowAsync<CKException>( () => editor.UndoAsync( TestHelper.Monitor ) )).Message.ShouldBe( "No solution is opened." );
        var empty = Path.Combine( TestHelper.TestProjectFolder, "bin", "Editor", "empty" );
        Directory.CreateDirectory( empty );
        (await Should.ThrowAsync<CKException>( () => editor.OpenAsync( TestHelper.Monitor, empty ) )).Message.ShouldContain( "has no 'ckonf.jsonc'" );
        // The handling validator of IOpenSolutionCommand: a validation error, not an execution one.
        ConfiguratorEditorService.CheckSolutionFolder( empty ).ShouldNotBeNull().ShouldContain( "has no 'ckonf.jsonc'" );
        ConfiguratorEditorService.CheckSolutionFolder( Path.Combine( empty, "Missing" ) ).ShouldNotBeNull().ShouldContain( "doesn't exist" );
        ConfiguratorEditorService.CheckSolutionFolder( " " ).ShouldBe( "The folder of the solution is required." );
        var invalid = CreateSolution( "invalid", "{ \"a\": 1, " );
        (await Should.ThrowAsync<CKException>( () => editor.OpenAsync( TestHelper.Monitor, invalid ) )).Message.ShouldContain( "is not a valid JSON(C) document" );

        await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "errors", _central ) );
        await Should.ThrowAsync<CKException>( () => editor.SetValueAsync( TestHelper.Monitor, null, "Missing", "1" ) );
        await Should.ThrowAsync<CKException>( () => editor.AddPropertyAsync( TestHelper.Monitor, null, "", "Domain", "1" ) );
        await Should.ThrowAsync<CKException>( () => editor.SetValueAsync( TestHelper.Monitor, null, "Domain", "{ oops" ) );
        var s = await editor.GetStateAsync( TestHelper.Monitor );
        s.IsDirty.ShouldBeFalse();
        s.CanUndo.ShouldBeFalse();
        (await editor.CloseAsync( TestHelper.Monitor )).ShouldBe( EditorSnapshot.Closed );
    }
}
