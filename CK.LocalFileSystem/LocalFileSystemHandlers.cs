using CK.AspNet;
using CK.Core;
using CK.Cris;
using CK.IO.LocalFileSystem;
using System.Collections.Generic;

namespace CK.LocalFileSystem;

/// <summary>
/// Handles the commands of CK.IO.LocalFileSystem: lists and creates the folders of the machine of the backend, for a
/// local caller only (<see cref="ICommandLocalCallerOnly"/>, <see cref="LocalCaller.IsLocalRequest"/>).
/// </summary>
public sealed class LocalFileSystemHandlers : ISingletonAutoService
{
    /// <summary>
    /// Refuses a <see cref="ICommandLocalCallerOnly"/> command whose HTTP request doesn't come from the machine of the
    /// backend (<see cref="LocalCaller.IsLocalRequest"/>).
    /// </summary>
    /// <param name="c">The message collector.</param>
    /// <param name="command">The command.</param>
    /// <param name="http">The HTTP context of the request.</param>
    [IncomingValidator]
    public void ValidateLocalCaller( UserMessageCollector c, ICommandLocalCallerOnly command, ScopedHttpContext http )
    {
        if( !LocalCaller.IsLocalRequest( http.HttpContext ) )
        {
            c.Error( "This command is accepted from the machine of the server only.", "LocalFileSystem.NotLocalCaller" );
        }
    }

    /// <summary>
    /// Checks the folder and the marker patterns of a <see cref="IGetFoldersQCommand"/>.
    /// </summary>
    /// <param name="c">The message collector.</param>
    /// <param name="command">The command.</param>
    [CommandHandlingValidator]
    public void Validate( UserMessageCollector c, IGetFoldersQCommand command )
    {
        if( LocalFolders.CheckFolder( command.Folder ) is string error ) c.Error( error, "LocalFileSystem.InvalidFolder" );
        if( LocalFolders.CheckMarkerPatterns( command.MarkerPatterns.AsReadOnly() ) is string patterns ) c.Error( patterns, "LocalFileSystem.InvalidMarkerPattern" );
    }

    /// <summary>
    /// Handles <see cref="IGetFoldersQCommand"/>.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="pocos">The poco directory.</param>
    /// <returns>The listing.</returns>
    [CommandHandler]
    public IFolderListing Handle( IGetFoldersQCommand command, PocoDirectory pocos )
    {
        var l = LocalFolders.List( command.Folder,
                                   command.MarkerPatterns.AsReadOnly(),
                                   command.DottedNamesAreHidden,
                                   command.IgnoreHiddenFolders );
        return pocos.Create<IFolderListing>( r =>
        {
            r.Folder = l.Folder;
            r.Matches.AddRange( l.Matches );
            r.Parent = l.Parent;
            foreach( var f in l.Folders )
            {
                r.Folders.Add( pocos.Create<ILocalFolder>( e =>
                {
                    e.Name = f.Name;
                    e.Path = f.Path;
                    e.Matches.AddRange( f.Matches );
                    e.IsHidden = f.IsHidden;
                } ) );
            }
            r.Roots.AddRange( l.Roots );
            r.Home = l.Home;
        } );
    }

    /// <summary>
    /// Checks the parent and the name of a <see cref="ICreateFolderCommand"/>.
    /// </summary>
    /// <param name="c">The message collector.</param>
    /// <param name="command">The command.</param>
    [CommandHandlingValidator]
    public void Validate( UserMessageCollector c, ICreateFolderCommand command )
    {
        if( LocalFolders.CheckNewFolder( command.Parent, command.Name ) is string error ) c.Error( error, "LocalFileSystem.InvalidNewFolder" );
    }

    /// <summary>
    /// Handles <see cref="ICreateFolderCommand"/>.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <returns>The full path of the new folder.</returns>
    [CommandHandler]
    public string Handle( ICreateFolderCommand command ) => LocalFolders.CreateFolder( command.Parent, command.Name );
}
