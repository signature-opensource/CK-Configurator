using CK.Core;
using CK.Transform.Core;
using CK.Xml.Transform;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Configurator;

/// <summary>
/// Edits the <c>PackageReference</c>s and the <c>ProjectReference</c>s of a project file with the XML language of
/// CK.Transform: the other characters (whitespace, comments, the other elements) are kept. A reference in a comment is
/// ignored. The text must be a well-formed project file (an <see cref="InvalidOperationException"/> is thrown otherwise).
/// </summary>
static class ProjectFileEditor
{
    // The MSBuild names are case insensitive.
    const StringComparison _msbuild = StringComparison.OrdinalIgnoreCase;

    /// <summary>
    /// Gets whether the project has a <c>PackageReference</c> to a package (case insensitive).
    /// </summary>
    /// <param name="text">The text of the project file.</param>
    /// <param name="packageId">The package identifier.</param>
    /// <returns>True when the project references the package.</returns>
    public static bool HasPackageReference( string text, string packageId )
    {
        return References( Parse( text ), "PackageReference" ).Any( r => r.Include.Equals( packageId, _msbuild ) );
    }

    /// <summary>
    /// Gets the identifiers of the <c>PackageReference</c>s of a project.
    /// </summary>
    /// <param name="text">The text of the project file.</param>
    /// <returns>The package identifiers.</returns>
    public static IReadOnlyList<string> GetPackageReferences( string text )
        => References( Parse( text ), "PackageReference" ).Select( r => r.Include ).ToList();

    /// <summary>
    /// Gets the <c>PackageReference</c>s of a project with their <c>Version</c> attribute (trimmed, null when there is
    /// none: a <c>Version</c> element, a central package management).
    /// </summary>
    /// <param name="text">The text of the project file.</param>
    /// <returns>The package identifiers and their versions.</returns>
    public static IReadOnlyList<(string PackageId, string? Version)> GetPackageVersions( string text )
        => References( Parse( text ), "PackageReference" ).Select( r => (r.Include, r.Element.GetAttribute( "Version", _msbuild )?.Trim()) ).ToList();

    /// <summary>
    /// Sets the <c>Version</c> attribute of the <c>PackageReference</c>s of a package that have one: only its value
    /// changes.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="text">The text of the project file.</param>
    /// <param name="packageId">The package identifier.</param>
    /// <param name="version">The version.</param>
    /// <returns>The new text, null when the project has no such reference.</returns>
    public static string? SetPackageVersion( IActivityMonitor monitor, string text, string packageId, string version )
    {
        var code = Parse( text );
        var elements = References( code, "PackageReference" ).Where( r => r.Include.Equals( packageId, _msbuild )
                                                                          && r.Element.GetAttribute( "Version", _msbuild ) != null )
                                                              .Select( r => r.Element )
                                                              .ToList();
        if( elements.Count == 0 ) return null;
        // The attribute is set from the last element: the spans of the previous ones are not changed.
        return Edit( monitor, code, editor => Enumerable.Reverse( elements ).All( e => editor.SetXmlAttribute( monitor, e, "Version", version, _msbuild ) ) );
    }

    /// <summary>
    /// Gets the <c>Include</c> of the <c>ProjectReference</c>s of a project (as written).
    /// </summary>
    /// <param name="text">The text of the project file.</param>
    /// <returns>The paths.</returns>
    public static IReadOnlyList<string> GetProjectReferences( string text )
        => References( Parse( text ), "ProjectReference" ).Select( r => r.Include ).ToList();

    /// <summary>
    /// Adds a <c>ProjectReference</c> after the last one, with its indentation (a project without one gets a new
    /// <c>ItemGroup</c>). Nothing changes when the project already references it.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="text">The text of the project file.</param>
    /// <param name="include">The path of the project (relative to the referencing one).</param>
    /// <returns>The new text.</returns>
    public static string AddProjectReference( IActivityMonitor monitor, string text, string include )
    {
        if( References( Parse( text ), "ProjectReference" ).Any( r => SamePath( r.Include, include ) ) ) return text;
        return AddReference( monitor, text, "ProjectReference", $"<ProjectReference Include={XmlEncoding.QuoteAttributeValue( include )} />" );
    }

    /// <summary>
    /// Removes the <c>ProjectReference</c> of a project (its lines when it is alone on them), and its <c>ItemGroup</c> when
    /// it becomes empty.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="text">The text of the project file.</param>
    /// <param name="include">The path of the project (relative to the referencing one).</param>
    /// <returns>The new text, null when the project doesn't reference it.</returns>
    public static string? RemoveProjectReference( IActivityMonitor monitor, string text, string include )
        => RemoveReference( monitor, text, "ProjectReference", r => SamePath( r, include ) );

    /// <summary>
    /// Changes the path of a <c>ProjectReference</c>: only the value of its <c>Include</c> changes (its other attributes and
    /// its metadata are kept).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="text">The text of the project file.</param>
    /// <param name="include">The current path (relative to the referencing project).</param>
    /// <param name="newInclude">The new path.</param>
    /// <returns>The new text, null when the project doesn't reference it.</returns>
    public static string? ReplaceProjectReference( IActivityMonitor monitor, string text, string include, string newInclude )
    {
        var code = Parse( text );
        var r = References( code, "ProjectReference" ).FirstOrDefault( r => SamePath( r.Include, include ) );
        if( r.Element == null ) return null;
        return Edit( monitor, code, editor => editor.SetXmlAttribute( monitor, r.Element, "Include", newInclude, _msbuild ) );
    }

    static bool SamePath( string a, string b ) => a.Replace( '/', '\\' ).Equals( b.Replace( '/', '\\' ), StringComparison.OrdinalIgnoreCase );

    /// <summary>
    /// Adds a <c>PackageReference</c> after the last one, with its indentation. A project without one gets a new
    /// <c>ItemGroup</c> at its end.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="text">The text of the project file.</param>
    /// <param name="packageId">The package identifier.</param>
    /// <param name="version">The version.</param>
    /// <returns>The new text.</returns>
    public static string AddPackageReference( IActivityMonitor monitor, string text, string packageId, string version )
        => AddReference( monitor, text,
                         "PackageReference",
                         $"<PackageReference Include={XmlEncoding.QuoteAttributeValue( packageId )} Version={XmlEncoding.QuoteAttributeValue( version )} />" );

    /// <summary>
    /// Removes the <c>PackageReference</c> of a package (its lines when it is alone on them), and its <c>ItemGroup</c>
    /// when it becomes empty.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="text">The text of the project file.</param>
    /// <param name="packageId">The package identifier.</param>
    /// <returns>The new text, null when the project doesn't reference the package.</returns>
    public static string? RemovePackageReference( IActivityMonitor monitor, string text, string packageId )
        => RemoveReference( monitor, text, "PackageReference", r => r.Equals( packageId, _msbuild ) );

    // Adds an element after the last one of its kind, or in a new ItemGroup at the end of the project.
    static string AddReference( IActivityMonitor monitor, string text, string elementName, string xml )
    {
        var code = Parse( text );
        var last = References( code, elementName ).LastOrDefault().Element;
        return Edit( monitor, code, editor =>
        {
            if( last != null ) return editor.AddXmlElement( monitor, last.ParentElement!, xml, last ) != null;
            var group = editor.AddXmlElement( monitor, Root( code ), "<ItemGroup />" );
            return group != null && editor.AddXmlElement( monitor, group, xml ) != null;
        } );
    }

    // Removes the first element of a kind whose Include matches, and its ItemGroup when it becomes empty.
    static string? RemoveReference( IActivityMonitor monitor, string text, string elementName, Func<string, bool> include )
    {
        var code = Parse( text );
        var r = References( code, elementName ).FirstOrDefault( r => include( r.Include ) );
        if( r.Element == null ) return null;
        return Edit( monitor, code, editor =>
        {
            // The elements before the removed one are not changed: the group is found again at its start tag.
            int groupIndex = r.Element.ParentElement!.StartTagIndex;
            editor.RemoveXmlElement( r.Element );
            var group = code.GetXmlElementAt( groupIndex );
            if( group != null && XmlFile.IsEmpty( group ) ) editor.RemoveXmlElement( group );
            return true;
        } );
    }

    // The elements of the project's ItemGroups that have an Include (its value trimmed).
    static IEnumerable<(XmlElementSpan Element, string Include)> References( SourceCode code, string elementName )
    {
        Root( code );
        return code.SelectXmlElements( $"Project/ItemGroup/{elementName}", _msbuild )
                   .Select( e => (Element: e, Include: e.GetAttribute( "Include", _msbuild )?.Trim()) )
                   .Where( r => r.Include != null )!;
    }

    static SourceCode Parse( string text ) => XmlFile.Parse( text, "Project" );

    static XmlElementSpan Root( SourceCode code ) => XmlFile.Root( code, "Project" );

    static string Edit( IActivityMonitor monitor, SourceCode code, Func<SourceCodeEditor, bool> edit ) => XmlFile.Edit( monitor, code, edit );
}
