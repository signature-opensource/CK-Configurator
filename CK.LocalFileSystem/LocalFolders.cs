using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CK.LocalFileSystem;

/// <summary>
/// A folder of a <see cref="LocalFolderListing"/>: its name, its full path, its files that match a marker pattern and
/// whether it is hidden.
/// </summary>
/// <param name="Name">The name of the folder.</param>
/// <param name="Path">Its full path.</param>
/// <param name="Matches">The names of its files that match a marker pattern, sorted.</param>
/// <param name="IsHidden">Whether the folder is hidden (see <see cref="LocalFolders.List"/>).</param>
public sealed record LocalFolderEntry( string Name, string Path, IReadOnlyList<string> Matches, bool IsHidden );

/// <summary>
/// The content of a folder: its full path, its files that match a marker pattern, its parent, its subfolders, the roots
/// of the file system and the home folder.
/// </summary>
/// <param name="Folder">The full path of the listed folder.</param>
/// <param name="Matches">Its files that match a marker pattern, sorted.</param>
/// <param name="Parent">Its parent, null for a root.</param>
/// <param name="Folders">Its subfolders (not the unreadable ones, nor the hidden ones when they are ignored), sorted by name.</param>
/// <param name="Roots">The roots of the file system: the ready drives on Windows, "/" elsewhere.</param>
/// <param name="Home">The home folder of the user.</param>
public sealed record LocalFolderListing( string Folder,
                                         IReadOnlyList<string> Matches,
                                         string? Parent,
                                         IReadOnlyList<LocalFolderEntry> Folders,
                                         IReadOnlyList<string> Roots,
                                         string Home );

/// <summary>
/// Lists and creates the folders of the local file system: the work of the handlers of CK.IO.LocalFileSystem.
/// </summary>
public static class LocalFolders
{
    /// <summary>
    /// The maximal number of marker patterns of a listing.
    /// </summary>
    public const int MaxMarkerPatterns = 32;

    static readonly EnumerationOptions _folderOptions = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = true
    };

    static readonly EnumerationOptions _fileOptions = new()
    {
        AttributesToSkip = FileAttributes.System,
        IgnoreInaccessible = true
    };

    /// <summary>
    /// Gets the home folder of the user.
    /// </summary>
    public static string Home => Environment.GetFolderPath( Environment.SpecialFolder.UserProfile );

    /// <summary>
    /// Checks a folder to list: null or empty (the home folder), or a fully qualified path of an existing folder.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <returns>Null when the folder can be listed, else the error.</returns>
    public static string? CheckFolder( string? folder )
    {
        if( string.IsNullOrEmpty( folder ) ) return null;
        if( !Path.IsPathFullyQualified( folder ) ) return $"'{folder}' is not a full path.";
        if( !Directory.Exists( folder ) ) return $"The folder '{folder}' doesn't exist.";
        return null;
    }

    /// <summary>
    /// Checks the marker patterns of a listing: at most <see cref="MaxMarkerPatterns"/>, each one a file name with
    /// <c>*</c> and <c>?</c> only (no folder: neither a separator nor "..").
    /// </summary>
    /// <param name="patterns">The patterns.</param>
    /// <returns>Null when the patterns are valid, else the error.</returns>
    public static string? CheckMarkerPatterns( IReadOnlyCollection<string> patterns )
    {
        if( patterns.Count > MaxMarkerPatterns ) return $"At most {MaxMarkerPatterns} marker patterns can be used.";
        foreach( var p in patterns )
        {
            if( string.IsNullOrWhiteSpace( p )
                || p.Contains( "..", StringComparison.Ordinal )
                || p.IndexOfAny( ['/', '\\'] ) >= 0
                || p.IndexOfAny( Path.GetInvalidFileNameChars().Where( c => c != '*' && c != '?' ).ToArray() ) >= 0 )
            {
                return $"Invalid marker pattern '{p}': a file name with '*' and '?' only.";
            }
        }
        return null;
    }

    /// <summary>
    /// Lists a folder. The folder and the patterns must have been checked (<see cref="CheckFolder"/>,
    /// <see cref="CheckMarkerPatterns"/>).
    /// </summary>
    /// <param name="folder">The folder, null or empty for the home folder.</param>
    /// <param name="markerPatterns">The file name patterns that mark a folder.</param>
    /// <param name="dottedNamesAreHidden">
    /// Whether a folder whose name starts with a dot is hidden. A folder with the hidden or the system attribute always is
    /// (on Unix, .NET gives the hidden attribute to a dotted name).
    /// </param>
    /// <param name="ignoreHiddenFolders">Whether the hidden folders are skipped.</param>
    /// <returns>The listing.</returns>
    public static LocalFolderListing List( string? folder,
                                           IReadOnlyList<string> markerPatterns,
                                           bool dottedNamesAreHidden = false,
                                           bool ignoreHiddenFolders = false )
    {
        var home = Home;
        var info = new DirectoryInfo( string.IsNullOrEmpty( folder ) ? home : folder );
        var full = Path.TrimEndingDirectorySeparator( info.FullName );
        var folders = info.EnumerateDirectories( "*", _folderOptions )
                          .Select( d => (Info: d, IsHidden: IsHidden( d, dottedNamesAreHidden )) )
                          .Where( d => !(ignoreHiddenFolders && d.IsHidden) )
                          .Select( d => new LocalFolderEntry( d.Info.Name,
                                                              Path.TrimEndingDirectorySeparator( d.Info.FullName ),
                                                              Matches( d.Info, markerPatterns ),
                                                              d.IsHidden ) )
                          .OrderBy( f => f.Name, StringComparer.OrdinalIgnoreCase )
                          .ToList();
        return new LocalFolderListing( full, Matches( info, markerPatterns ), info.Parent?.FullName, folders, Roots(), home );
    }

    static bool IsHidden( DirectoryInfo d, bool dottedNamesAreHidden )
        => (d.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0
           || (dottedNamesAreHidden && d.Name.StartsWith( '.' ));

    /// <summary>
    /// Gets the roots of the file system: the ready drives on Windows, "/" elsewhere.
    /// </summary>
    /// <returns>The roots.</returns>
    public static IReadOnlyList<string> Roots()
    {
        if( !OperatingSystem.IsWindows() ) return ["/"];
        return DriveInfo.GetDrives().Where( d => d.IsReady ).Select( d => d.RootDirectory.FullName ).ToList();
    }

    static IReadOnlyList<string> Matches( DirectoryInfo folder, IReadOnlyList<string> patterns )
    {
        if( patterns.Count == 0 ) return [];
        try
        {
            return patterns.SelectMany( p => folder.EnumerateFiles( p, _fileOptions ) )
                           .Select( f => f.Name )
                           .Distinct( StringComparer.OrdinalIgnoreCase )
                           .Order( StringComparer.OrdinalIgnoreCase )
                           .ToList();
        }
        catch( IOException )
        {
            // A folder that disappears or can't be read while it is listed has no match.
            return [];
        }
        catch( UnauthorizedAccessException )
        {
            return [];
        }
    }

    /// <summary>
    /// Checks the creation of a folder: its parent is a fully qualified path of an existing folder, its name is a single
    /// valid folder name that doesn't exist in it.
    /// </summary>
    /// <param name="parent">The folder in which the new one is created.</param>
    /// <param name="name">The name of the new folder.</param>
    /// <returns>Null when the folder can be created, else the error.</returns>
    public static string? CheckNewFolder( string? parent, string? name )
    {
        if( string.IsNullOrEmpty( parent ) || !Path.IsPathFullyQualified( parent ) ) return $"'{parent}' is not a full path.";
        if( !Directory.Exists( parent ) ) return $"The folder '{parent}' doesn't exist.";
        if( CheckFolderName( name ) is string error ) return error;
        var path = Path.Combine( parent, name! );
        if( Directory.Exists( path ) || File.Exists( path ) ) return $"'{name}' already exists in '{parent}'.";
        return null;
    }

    /// <summary>
    /// Checks the name of a new folder: not empty, without a leading or trailing space nor a trailing dot, neither "." nor
    /// "..", without a separator nor an invalid character, and not a reserved device name of Windows ("CON", "NUL",
    /// "COM1"...).
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>Null for a valid name, else the error.</returns>
    public static string? CheckFolderName( string? name )
    {
        if( string.IsNullOrWhiteSpace( name ) ) return "The name of the folder is empty.";
        if( name.Trim() != name ) return "The name of a folder can't start nor end with a space.";
        if( name is "." or ".." || name.EndsWith( '.' ) ) return $"'{name}' is not a valid folder name.";
        if( name.IndexOfAny( ['/', '\\'] ) >= 0 || name.IndexOfAny( Path.GetInvalidFileNameChars() ) >= 0 )
        {
            return $"'{name}' contains a character that a folder name can't contain.";
        }
        if( IsReservedDeviceName( name ) ) return $"'{name}' is a name reserved by Windows.";
        return null;
    }

    // Windows refuses these names, with any extension, whatever the case: refused everywhere so that a folder can be moved.
    static bool IsReservedDeviceName( string name )
    {
        var dot = name.IndexOf( '.' );
        var stem = (dot < 0 ? name : name[..dot]).ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL"
               || (stem.Length == 4 && (stem.StartsWith( "COM", StringComparison.Ordinal ) || stem.StartsWith( "LPT", StringComparison.Ordinal )) && stem[3] is >= '1' and <= '9');
    }

    /// <summary>
    /// Creates a folder. Its parent and its name must have been checked (<see cref="CheckNewFolder"/>).
    /// </summary>
    /// <param name="parent">The folder in which the new one is created.</param>
    /// <param name="name">The name of the new folder.</param>
    /// <returns>The full path of the new folder.</returns>
    public static string CreateFolder( string parent, string name )
    {
        return Path.TrimEndingDirectorySeparator( Directory.CreateDirectory( Path.Combine( parent, name ) ).FullName );
    }
}
