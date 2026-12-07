using CK.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CK.Configurator;

/// <summary>
/// A local stack of CKli (outside of a stack, "ckli status" lists them).
/// </summary>
/// <param name="Url">The URL of its Stack repository.</param>
/// <param name="IsPrivate">Whether the stack is private.</param>
/// <param name="Path">The folder of the stack (its clone that is not a duplicate).</param>
sealed record CKliStack( string Url, bool IsPrivate, string Path );

/// <summary>
/// The default World of a stack: its repositories ("ckli status" in the stack).
/// </summary>
/// <param name="StackName">The name of the stack ("CK").</param>
/// <param name="StackPath">The folder of the stack (the parent of its Stack repository).</param>
/// <param name="StackUrl">The URL of its Stack repository.</param>
/// <param name="IsPublic">Whether the stack is public.</param>
/// <param name="World">The name of the World.</param>
/// <param name="Repositories">The paths of its repositories, relative to the stack folder ('/' separated: "Core/Basic/CK-Core").</param>
sealed record CKliWorld( string StackName, string StackPath, string? StackUrl, bool IsPublic, string World, IReadOnlyList<string> Repositories )
{
    /// <summary>
    /// Gets the folders of the World that hold repositories, relative to the stack folder ("" is the stack folder itself).
    /// </summary>
    public IReadOnlyList<string> Folders => Repositories.Select( r => r.LastIndexOf( '/' ) is int i && i > 0 ? r[..i] : "" )
                                                        .Distinct( StringComparer.OrdinalIgnoreCase )
                                                        .Order( StringComparer.OrdinalIgnoreCase )
                                                        .ToList();

    /// <summary>
    /// Gets the names of its repositories (the last part of their path).
    /// </summary>
    public IReadOnlyList<string> RepositoryNames => Repositories.Select( r => r[(r.LastIndexOf( '/' ) + 1)..] ).ToList();

    /// <summary>
    /// Gets the URL of a new repository of the stack's owner, without its name: the URL of the Stack repository without
    /// its last part ("https://github.com/signature-opensource/"), null when the stack has no remote.
    /// </summary>
    public string? RepositoryUrlPrefix => StackUrl != null && StackUrl.TrimEnd( '/' ) is var u && u.LastIndexOf( '/' ) is int i && i > 0
                                            ? u[..(i + 1)]
                                            : null;
}

/// <summary>
/// Runs CKli (the "ckli" tool on the PATH) for the new solutions of a stack (CL1-CL9): its "--json" output is read,
/// never its display.
/// </summary>
static class CKli
{
    /// <summary>
    /// The minimal version of CKli ("--json" on "status" and "issue").
    /// </summary>
    public static readonly Version MinimalVersion = new( 0, 62, 0 );

    static readonly Regex _version = new( @"^CKli - (?<v>\d+\.\d+\.\d+)", RegexOptions.CultureInvariant );
    static readonly Regex _repositoryName = new( "^[A-Za-z0-9_.-]+$", RegexOptions.CultureInvariant );
    static readonly Regex _folderName = new( "^[A-Za-z0-9_.-]+$", RegexOptions.CultureInvariant );

    /// <summary>
    /// Runs ckli in a folder: whether it exits with 0, and its output (standard output, then error).
    /// </summary>
    /// <param name="folder">The working folder (it must exist).</param>
    /// <param name="args">The arguments.</param>
    /// <returns>The success and the output.</returns>
    public static (bool Success, string Output, string Error) Run( string folder, params string[] args )
    {
        var info = new ProcessStartInfo( "ckli" )
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // CKli never waits for an answer: a closed input fails what would ask.
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach( var a in args ) info.ArgumentList.Add( a );
        try
        {
            using var p = Process.Start( info )!;
            p.StandardInput.Close();
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit();
            return (p.ExitCode == 0, stdout.Result.Trim(), stderr.Trim());
        }
        catch( System.ComponentModel.Win32Exception ex )
        {
            return (false, "", $"ckli can't be started: {ex.Message}");
        }
    }

    /// <summary>
    /// Gets the version of CKli, or the reason why it can't be used (not on the PATH, too old).
    /// </summary>
    /// <param name="version">The version when it is found.</param>
    /// <returns>Null when CKli can be used, otherwise the problem.</returns>
    public static string? CheckVersion( out Version? version )
    {
        var r = Run( Path.GetTempPath(), "--version" );
        version = r.Success ? ParseVersion( r.Output ) : null;
        if( version == null ) return r.Success ? $"Unexpected 'ckli --version': {r.Output}" : $"CKli is not available: {Message( r )}";
        return version < MinimalVersion ? $"CKli {version} is too old: {MinimalVersion} at least (dotnet tool update -g CKli)." : null;
    }

    /// <summary>
    /// Parses the output of "ckli --version" ("CKli - 0.62.0 - 0.62.0/sha/date").
    /// </summary>
    /// <param name="output">The output.</param>
    /// <returns>The version, null when not found.</returns>
    public static Version? ParseVersion( string output )
    {
        var m = _version.Match( output.Trim() );
        return m.Success ? Version.Parse( m.Groups["v"].Value ) : null;
    }

    /// <summary>
    /// Lists the local stacks: "ckli status --json" outside of any stack (in the temporary folder).
    /// </summary>
    /// <returns>The stacks.</returns>
    public static IReadOnlyList<CKliStack> GetStacks()
    {
        var data = RunJson( Path.GetTempPath(), "status", "--json" );
        return ParseStacks( data ) ?? Throw.CKException<IReadOnlyList<CKliStack>>( "'ckli status' in the temporary folder found a stack: the local stacks are not listed." );
    }

    /// <summary>
    /// Gets the default World of the stack of a folder: "ckli status --json --skip-pull-stack" in it.
    /// </summary>
    /// <param name="stackPath">A folder of the stack.</param>
    /// <returns>The World.</returns>
    public static CKliWorld GetWorld( string stackPath )
    {
        if( !Directory.Exists( stackPath ) ) Throw.CKException( $"The folder '{stackPath}' doesn't exist." );
        var data = RunJson( stackPath, "status", "--json", "--skip-pull-stack" );
        return ParseWorld( data ) ?? Throw.CKException<CKliWorld>( $"The folder '{stackPath}' is not in a CKli stack." );
    }

    /// <summary>
    /// Runs a command with "--json": its "data" when it succeeds; otherwise an exception with its error messages.
    /// </summary>
    /// <param name="folder">The working folder.</param>
    /// <param name="args">The arguments (with "--json").</param>
    /// <returns>The "data" object.</returns>
    public static JsonObject RunJson( string folder, params string[] args )
    {
        var r = Run( folder, args );
        JsonObject? doc = null;
        try
        {
            doc = JsonNode.Parse( r.Output ) as JsonObject;
        }
        catch( System.Text.Json.JsonException )
        {
        }
        var command = $"ckli {string.Join( ' ', args )}";
        if( doc == null ) Throw.CKException( $"'{command}' failed: {Message( r )}" );
        if( doc["success"]?.GetValue<bool>() is not true || !r.Success )
        {
            Throw.CKException( $"'{command}' failed: {JsonErrors( doc )}" );
        }
        return doc["data"] as JsonObject ?? [];
    }

    // The error and warning messages of a "--json" document.
    static string JsonErrors( JsonObject doc )
    {
        var messages = (doc["messages"] as JsonArray ?? [])
                        .OfType<JsonObject>()
                        .Where( m => m["level"]?.ToString() is "Error" or "Fatal" )
                        .Select( m => m["text"]?.ToString() )
                        .Where( t => !string.IsNullOrWhiteSpace( t ) )
                        .ToList();
        return messages.Count > 0 ? string.Join( Environment.NewLine, messages ) : "(no error message)";
    }

    static string Message( (bool Success, string Output, string Error) r )
        => string.Join( Environment.NewLine, new[] { r.Output, r.Error }.Where( s => s.Length > 0 ) );

    /// <summary>
    /// Reads the local stacks of the "data" of "ckli status --json" outside of a stack (the duplicates are skipped).
    /// </summary>
    /// <param name="data">The "data" object.</param>
    /// <returns>The stacks, null when the status is the one of a stack.</returns>
    public static IReadOnlyList<CKliStack>? ParseStacks( JsonObject data )
    {
        if( data["stacks"] is not JsonArray stacks ) return null;
        var result = new List<CKliStack>();
        foreach( var s in stacks.OfType<JsonObject>() )
        {
            var url = s["url"]?.ToString();
            if( url == null ) continue;
            bool isPrivate = s["isPrivate"]?.GetValue<bool>() ?? false;
            foreach( var p in (s["paths"] as JsonArray ?? []).OfType<JsonObject>() )
            {
                if( p["isDuplicate"]?.GetValue<bool>() is true || p["path"]?.ToString() is not string path ) continue;
                result.Add( new CKliStack( url, isPrivate, Path.GetFullPath( path ) ) );
            }
        }
        return result;
    }

    /// <summary>
    /// Reads the World of the "data" of "ckli status --json" in a stack.
    /// </summary>
    /// <param name="data">The "data" object.</param>
    /// <returns>The World, null when the status is the one outside of a stack.</returns>
    public static CKliWorld? ParseWorld( JsonObject data )
    {
        if( data["stack"] is not JsonObject stack || stack["workingFolder"]?.ToString() is not string stackRepository ) return null;
        // The stack folder is the parent of its Stack repository (".PublicStack", ".PrivateStack").
        var stackPath = Path.GetDirectoryName( Path.GetFullPath( stackRepository ) )!;
        var repositories = (data["repos"] as JsonArray ?? [])
                            .OfType<JsonObject>()
                            .Select( r => r["name"]?.ToString()?.Replace( '\\', '/' ) )
                            .OfType<string>()
                            .ToList();
        return new CKliWorld( stack["name"]?.ToString() ?? Path.GetFileName( stackPath ),
                              stackPath,
                              stack["originUrl"]?.ToString(),
                              stack["isPublic"]?.GetValue<bool>() ?? false,
                              data["world"]?.ToString() ?? "",
                              repositories );
    }

    /// <summary>
    /// Checks a new repository of a World before CKli creates it: its folder in the World, its name (the last part of its
    /// URL, not taken by a repository of the World), its folder that doesn't exist or is empty.
    /// </summary>
    /// <param name="world">The World.</param>
    /// <param name="worldFolder">The folder of the repository in the World, relative to the stack folder ("" or "Sample/Shops").</param>
    /// <param name="repositoryUrl">The URL of the repository to create.</param>
    /// <param name="name">The name of the repository.</param>
    /// <returns>The full path of the folder where CKli runs (the repository is created in it).</returns>
    public static string CheckNewRepository( CKliWorld world, string? worldFolder, string repositoryUrl, out string name )
    {
        if( !Uri.TryCreate( repositoryUrl?.Trim(), UriKind.Absolute, out var url ) || url.Scheme is not ("https" or "http" or "file") )
        {
            Throw.CKException( $"Invalid repository URL '{repositoryUrl}': an absolute URL (\"https://github.com/Owner/Name\")." );
        }
        // The owner, then the name: an URL of an owner ("https://github.com/Owner/") names no repository.
        var parts = url.AbsolutePath.Split( '/', StringSplitOptions.RemoveEmptyEntries );
        if( parts.Length < 2 ) Throw.CKException( $"The URL '{repositoryUrl!.Trim()}' has no repository name: its last part is the name (\"https://github.com/Owner/Name\")." );
        name = parts[^1];
        if( name.EndsWith( ".git", StringComparison.OrdinalIgnoreCase ) ) name = name[..^4];
        if( !_repositoryName.IsMatch( name ) ) Throw.CKException( $"Invalid repository name '{name}': letters, digits, '.', '_' and '-'." );
        if( name.EndsWith( "-Stack", StringComparison.OrdinalIgnoreCase ) ) Throw.CKException( $"'{name}' is the name of a Stack repository." );
        var n = name;
        var taken = world.Repositories.FirstOrDefault( r => r[(r.LastIndexOf( '/' ) + 1)..].Equals( n, StringComparison.OrdinalIgnoreCase ) );
        if( taken != null ) Throw.CKException( $"The World '{world.World}' already has the repository '{taken}'." );
        var segments = (worldFolder ?? "").Replace( '\\', '/' ).Split( '/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries );
        if( segments.Length > 0 && segments[0].StartsWith( '@' ) ) Throw.CKException( $"The folder '{worldFolder}' is a Long Term Support World: a new repository goes in the default World." );
        foreach( var s in segments )
        {
            if( !_folderName.IsMatch( s ) || s is "." or ".." ) Throw.CKException( $"Invalid folder '{worldFolder}': '/' separated names of letters, digits, '.', '_' and '-'." );
        }
        var relative = string.Join( '/', segments );
        var inRepository = world.Repositories.FirstOrDefault( r => relative.Equals( r, StringComparison.OrdinalIgnoreCase )
                                                                   || relative.StartsWith( r + "/", StringComparison.OrdinalIgnoreCase ) );
        if( inRepository != null ) Throw.CKException( $"The folder '{relative}' is in the repository '{inRepository}': a repository is not in another one." );
        if( segments.Length > 0 && segments[0].StartsWith( '.' ) ) Throw.CKException( $"The folder '{relative}' is hidden: a repository of the World is not in it." );
        var folder = Path.GetFullPath( Path.Combine( [world.StackPath, .. segments] ) );
        var target = Path.Combine( folder, name );
        if( Directory.Exists( target ) && Directory.EnumerateFileSystemEntries( target ).Any() ) Throw.CKException( $"The folder '{target}' exists and is not empty." );
        if( File.Exists( target ) ) Throw.CKException( $"'{target}' is a file." );
        return folder;
    }

    /// <summary>
    /// Gets whether a folder is in a CKli stack: one of its parents (or itself) has a Stack repository (a ".PublicStack"
    /// or ".PrivateStack" folder).
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <returns>True when the folder is in a stack.</returns>
    public static bool IsInStack( string folder )
    {
        for( var d = new DirectoryInfo( Path.GetFullPath( folder ) ); d != null; d = d.Parent )
        {
            if( Directory.Exists( Path.Combine( d.FullName, ".PublicStack" ) ) || Directory.Exists( Path.Combine( d.FullName, ".PrivateStack" ) ) ) return true;
        }
        return false;
    }

    /// <summary>
    /// Gets whether a commit can be made on a branch of a repository in a stack: only on a "dev/" branch (and a "fix/"
    /// one of the Fix Workflow), never on a bare branch of the branch model.
    /// </summary>
    /// <param name="branch">The current branch.</param>
    /// <returns>True when a commit can be made on it.</returns>
    public static bool CanCommitOn( string branch ) => branch.StartsWith( "dev/", StringComparison.Ordinal ) || branch.StartsWith( "fix/", StringComparison.Ordinal );
}
