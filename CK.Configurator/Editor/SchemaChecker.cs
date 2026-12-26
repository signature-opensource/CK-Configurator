using CK.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CK.Configurator;

/// <summary>
/// The checks of a modeled section against the JSON Schema of its model (CK.ConfigurationReader's
/// <c>ConfigurationModelSchema</c>, the subset that it writes): an unknown key is an error (the model is closed: the
/// reader refuses it), and so are a value where a model is expected (its section, <c>true</c> or <c>false</c>), a value of
/// the wrong type, a value outside its <c>enum</c>, a time span, a uuid or an uri
/// that doesn't parse, and a missing required key (looked up along the levels of the section: <see cref="EditorLevels"/>).
/// The keys that the model reserves (the names of the options of its owner) and the <c>$</c> keys are not checked here. A
/// handle (<c>{ "$SECRET": "..." }</c>) is accepted for any value; an opaque property (an external <c>$ref</c>) is not
/// checked. What only code checks (the model's <c>Validate</c>) is the builders' (the "Build" layer).
/// <para>
/// The open parts of a model are given to a <see cref="IWalker"/>: the slots (<c>x-ck-slots</c>: a key that the model
/// doesn't describe is a slot, the configurable type of its kind checks it), the entries (<c>x-ck-entries</c>: such a key
/// is an entry, checked by the entry model) and the top-level keys of a <c>"Defaults"</c> (<c>x-ck-defaults</c>: the
/// keys that the sections below read). It also receives each section of a named model (a nested model, an entry of a
/// dictionary of models) with the name of its model: a rule of a model's owner applies there.
/// </para>
/// </summary>
sealed class SchemaChecker
{
    /// <summary>
    /// Receives the open parts of a model.
    /// </summary>
    public interface IWalker
    {
        /// <summary>
        /// A section read as a model with slots (a party, a client).
        /// </summary>
        /// <param name="section">The section.</param>
        /// <param name="kinds">The kinds of its slots.</param>
        void OnSlotsOwner( EditorNodeData section, IReadOnlyList<string> kinds );

        /// <summary>
        /// A key of a model with slots that the model doesn't describe: a slot of one of the kinds.
        /// </summary>
        /// <param name="slot">The slot.</param>
        /// <param name="kinds">The kinds of the slots of its owner.</param>
        void OnSlot( EditorNodeData slot, IReadOnlyList<string> kinds );

        /// <summary>
        /// A <c>"Defaults"</c>: the keys that the sections below read are the properties of their models and the keys
        /// of their slots.
        /// </summary>
        /// <param name="defaults">The "Defaults" section.</param>
        /// <param name="names">The properties of the models of the sections below (not <c>x-ck-noDefaults</c>).</param>
        /// <param name="kinds">The kinds of the slots of the sections below.</param>
        void OnDefaults( EditorNodeData defaults, IReadOnlySet<string> names, IReadOnlySet<string> kinds );

        /// <summary>
        /// A section of a nested model, or an entry of a dictionary of models, written as an object.
        /// </summary>
        /// <param name="section">The section.</param>
        /// <param name="modelName">The full name of its model (its <c>$defs</c> key).</param>
        /// <param name="isEntry">True for an entry of a dictionary of models (or of a model with entries).</param>
        void OnModel( EditorNodeData section, string modelName, bool isEntry );
    }

    readonly Func<string, IReadOnlyList<EditorNodeData>> _children;
    readonly Func<string, EditorNodeData?> _find;
    readonly Action<string, string> _error;
    readonly Action<string, string, string>? _missingSecret;
    readonly IWalker? _walker;
    readonly Action<string, string, string>? _ambiguousTimeSpan;
    readonly Action<string, string>? _buildOutput;

    /// <summary>
    /// Initializes a new checker.
    /// </summary>
    /// <param name="children">The properties of an object, by its path.</param>
    /// <param name="find">A property by its path.</param>
    /// <param name="error">Reports an error on a path.</param>
    /// <param name="walker">The optional receiver of the open parts of the models.</param>
    /// <param name="missingSecret">
    /// Reports a missing required secret (the path of its section, the path of its key, the message): its fix writes its
    /// handle. Without it, the missing secret is an <paramref name="error"/> like any missing required key.
    /// </param>
    /// <param name="ambiguousTimeSpan">
    /// Reports a valid time span whose days are easily read as hours or seconds (<c>"24:00:00"</c>, <c>"7"</c>): the path of
    /// its key, the message and its unambiguous text.
    /// </param>
    /// <param name="buildOutput">
    /// Reports a written value that only the build writes (<c>x-ck-buildOutput</c>): its path and the message, its fix removes
    /// it. Without it, it is an <paramref name="error"/>.
    /// </param>
    public SchemaChecker( Func<string, IReadOnlyList<EditorNodeData>> children,
                          Func<string, EditorNodeData?> find,
                          Action<string, string> error,
                          IWalker? walker = null,
                          Action<string, string, string>? missingSecret = null,
                          Action<string, string, string>? ambiguousTimeSpan = null,
                          Action<string, string>? buildOutput = null )
    {
        _children = children;
        _find = find;
        _error = error;
        _walker = walker;
        _missingSecret = missingSecret;
        _ambiguousTimeSpan = ambiguousTimeSpan;
        _buildOutput = buildOutput;
    }

    /// <summary>
    /// Checks a section.
    /// </summary>
    /// <param name="section">The property of the section (a section or <c>true</c>).</param>
    /// <param name="schema">The JSON Schema of the model.</param>
    /// <param name="typeName">The name of the configurable type (for the messages).</param>
    /// <param name="reserved">The keys that the model leaves to others (the options of its owner).</param>
    /// <param name="checkRequired">
    /// False for a section of a "Defaults" level: the defaults are partial, a required key is checked where it is used.
    /// </param>
    /// <param name="isDefaults">
    /// True for a section of a "Defaults" level: a key that is read on its owner's own section only (<c>x-ck-noDefaults</c>)
    /// is an error.
    /// </param>
    public void Check( EditorNodeData section, JsonObject schema, string typeName, IReadOnlySet<string> reserved, bool checkRequired, bool isDefaults = false )
    {
        _checkRequired = checkRequired;
        _isDefaults = isDefaults;
        var defs = schema["$defs"] as JsonObject;
        CheckModel( section.Path, section.Kind == "Object", schema, defs, typeName, reserved, isRoot: true );
    }

    bool _checkRequired;
    bool _isDefaults;
    // In a written section that is taken whole (x-ck-nearestDefaults): the levels above don't complete it, nor its nested ones.
    bool _isWhole;

    /// <summary>
    /// Gets the names of the properties of a model's schema (empty for a null schema).
    /// </summary>
    /// <param name="schema">The schema.</param>
    /// <returns>The property names (case insensitive).</returns>
    public static HashSet<string> PropertyNames( JsonObject? schema )
    {
        var names = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        if( schema?["properties"] is JsonObject properties ) names.UnionWith( properties.Select( kv => kv.Key ) );
        return names;
    }

    void CheckModel( string path, bool isObject, JsonObject model, JsonObject? defs, string typeName, IReadOnlySet<string> reserved, bool isRoot )
    {
        bool wasWhole = _isWhole;
        _isWhole |= IsNearestDefaults( model ) && _find( path ) is { Kind: not ("Null" or EditorAppSets.ImplicitKind) };
        var properties = model["properties"] as JsonObject ?? new JsonObject();
        var slotKinds = model["x-ck-slots"] is JsonArray k ? k.Select( x => x!.GetValue<string>() ).ToList() : null;
        var entries = model["x-ck-entries"]?.GetValue<bool>() == true ? model["additionalProperties"] as JsonObject : null;
        var entryModel = entries != null ? Resolve( entries, defs ) : null;
        if( isObject && slotKinds != null && _walker != null && _find( path ) is { } owner ) _walker.OnSlotsOwner( owner, slotKinds );
        if( isObject )
        {
            foreach( var c in _children( path ) )
            {
                if( c.Name.StartsWith( '$' ) || (isRoot && reserved.Contains( c.Name )) ) continue;
                // "SealedSection" is reserved in every object (CK.ConfigurationReader): checked by the ConfigurationChecker.
                if( c.Name.Equals( ConfigurationChecker.SealedSectionKey, StringComparison.OrdinalIgnoreCase ) ) continue;
                var p = properties.FirstOrDefault( kv => kv.Key.Equals( c.Name, StringComparison.OrdinalIgnoreCase ) );
                if( p.Key == null && slotKinds != null )
                {
                    _walker?.OnSlot( c, slotKinds );
                    continue;
                }
                if( p.Key == null && entryModel != null )
                {
                    CheckEntry( c, entryModel, DefName( entries! ), defs, typeName );
                    continue;
                }
                if( p.Key == null )
                {
                    _error( c.Path, $"Unknown key '{c.Name}' in '{typeName}': its keys are {(properties.All( IsBuildOutput ) ? "none" : $"'{string.Join( "', '", properties.Where( kv => !IsBuildOutput( kv ) ).Select( kv => kv.Key ) )}'")}." );
                    continue;
                }
                if( IsBuildOutput( p ) )
                {
                    (_buildOutput ?? _error)( c.Path, $"'{c.Name}' is written by the build, never by the configuration: remove it." );
                    continue;
                }
                if( isRoot && _isDefaults && p.Value is JsonObject nd && nd["x-ck-noDefaults"]?.GetValue<bool>() == true )
                {
                    _error( c.Path, $"'{c.Name}' can't be set in a \"Defaults\": '{typeName}' reads it on the party's own section only." );
                    continue;
                }
                if( p.Value is JsonObject ps )
                {
                    if( ps["x-ck-defaults"]?.GetValue<bool>() == true ) CheckDefaults( c, model, defs );
                    else
                    {
                        bool w = _isWhole;
                        _isWhole |= IsNearestDefaults( ps );
                        CheckValue( c, ps, defs, typeName );
                        _isWhole = w;
                    }
                }
            }
        }
        if( _checkRequired && model["required"] is JsonArray required )
        {
            foreach( var name in required.Select( r => r?.GetValue<string>() ).Where( r => r != null ) )
            {
                if( !(_isWhole ? [path] : EditorLevels.Of( path )).Any( l => _find( $"{l}:{name}" ) is { Kind: not "Null" } ) )
                {
                    if( _missingSecret != null && model["properties"]?[name!]?["x-ck-secret"]?.GetValue<bool>() == true )
                    {
                        _missingSecret( path, $"{path}:{name}", $"'{name}' is required in '{typeName}': a secret, its handle names it ({{ \"$SECRET\": \"(auto)\" }})." );
                    }
                    else
                    {
                        _error( path, $"'{name}' is required in '{typeName}'." );
                    }
                }
            }
        }
        _isWhole = wasWhole;
    }

    // A value that the build writes ([ConfigurationBuildOutput]).
    static bool IsBuildOutput( KeyValuePair<string, JsonNode?> p ) => p.Value is JsonObject o && o["x-ck-buildOutput"]?.GetValue<bool>() == true;

    // A model or a property whose section is the one of the nearest level that has it (DefaultsMode.Nearest).
    static bool IsNearestDefaults( JsonObject schema ) => schema["x-ck-nearestDefaults"]?.GetValue<bool>() == true;

    // An entry of a model with entries (or of a dictionary of models): a section of the entry model, true (the entry with
    // its defaults) or false (no entry).
    void CheckEntry( EditorNodeData e, JsonObject entryModel, string? modelName, JsonObject? defs, string typeName )
    {
        CheckModelSection( e, entryModel, modelName, isEntry: true, defs, typeName );
    }

    // The section of a model (an entry, a nested model): an object, true (the model with its defaults: its required keys
    // come from the levels) or false (no entry, the default of a nested model). Another value is an error.
    void CheckModelSection( EditorNodeData n, JsonObject model, string? modelName, bool isEntry, JsonObject? defs, string typeName )
    {
        if( n.Kind == "Object" )
        {
            if( modelName != null ) _walker?.OnModel( n, modelName, isEntry );
            CheckModel( n.Path, true, model, defs, typeName, new HashSet<string>(), isRoot: false );
        }
        else if( n.Kind == "Boolean" )
        {
            if( n.Value == "true" ) CheckModel( n.Path, false, model, defs, typeName, new HashSet<string>(), isRoot: false );
        }
        else if( n.Kind != "Null" ) _error( n.Path, $"'{n.Name}' is a section, true or false." );
    }

    // A "Defaults" of a model: its top-level keys are the ones that the sections below read (their content is a bag).
    void CheckDefaults( EditorNodeData n, JsonObject model, JsonObject? defs )
    {
        if( n.Kind == "Null" ) return;
        if( n.Kind != "Object" )
        {
            _error( n.Path, $"'{n.Name}' is a section." );
            return;
        }
        if( _walker == null ) return;
        var names = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        var kinds = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        CollectBelow( model, defs, names, kinds, new HashSet<JsonObject>() );
        _walker.OnDefaults( n, names, kinds );
    }

    // The keys of the models of the sections below a model (its nested models, its entries), recursively.
    static void CollectBelow( JsonObject model, JsonObject? defs, HashSet<string> names, HashSet<string> kinds, HashSet<JsonObject> visited )
    {
        if( model["additionalProperties"] is JsonObject ap && Resolve( ap, defs ) is { } entry ) Collect( entry, defs, names, kinds, visited );
        if( model["properties"] is not JsonObject properties ) return;
        foreach( var (_, value) in properties )
        {
            if( value is not JsonObject p ) continue;
            var nested = Resolve( p, defs )
                         ?? (p["items"] is JsonObject items ? Resolve( items, defs ) : null)
                         ?? (p["additionalProperties"] is JsonObject a ? Resolve( a, defs ) : null);
            if( nested != null ) Collect( nested, defs, names, kinds, visited );
        }
    }

    static void Collect( JsonObject model, JsonObject? defs, HashSet<string> names, HashSet<string> kinds, HashSet<JsonObject> visited )
    {
        if( !visited.Add( model ) ) return;
        if( model["properties"] is JsonObject properties )
        {
            foreach( var (name, value) in properties )
            {
                if( name.Equals( "Defaults", StringComparison.OrdinalIgnoreCase ) ) continue;
                if( value is JsonObject p && p["x-ck-noDefaults"]?.GetValue<bool>() == true ) continue;
                names.Add( name );
            }
        }
        if( model["x-ck-slots"] is JsonArray k ) kinds.UnionWith( k.Select( x => x!.GetValue<string>() ) );
        CollectBelow( model, defs, names, kinds, visited );
    }

    static JsonObject? Resolve( JsonObject s, JsonObject? defs )
    {
        return DefName( s ) is string name ? defs?[name] as JsonObject : null;
    }

    // The $defs key of a reference to a model (the full name of its .NET type), null for another schema.
    static string? DefName( JsonObject s )
    {
        return s["$ref"]?.GetValue<string>() is string r && r.StartsWith( "#/$defs/", StringComparison.Ordinal ) ? r.Substring( 8 ) : null;
    }

    void CheckValue( EditorNodeData n, JsonObject p, JsonObject? defs, string typeName )
    {
        if( n.Kind == "Null" ) return;
        // A handle stands for any value.
        if( n.Kind == "Object" )
        {
            var children = _children( n.Path );
            if( children.Any( c => ConfigurationSecret.IsHandleKey( c.Name, out _ ) )
                && children.Count( c => !ConfigurationSecret.IsDevDefaultKey( c.Name ) ) == 1 )
            {
                return;
            }
        }
        var nested = Resolve( p, defs );
        if( nested != null )
        {
            // A nested model: its section, true (the model with its defaults) or false (its default).
            CheckModelSection( n, nested, DefName( p ), isEntry: false, defs, typeName );
            return;
        }
        // An opaque property: its own (external) schema.
        if( p["$ref"] != null ) return;
        if( p["anyOf"] is JsonArray anyOf )
        {
            if( IsTypeNames( anyOf ) )
            {
                // A list of type names ([ConfigurationTypeNames]): an array of strings or one type name (never split).
                if( n.Kind != "String" && !IsArrayOf( n, "string" ) ) _error( n.Path, $"'{n.Name}' is a list of type names (or one type name)." );
                else CheckTypeNames( n );
                return;
            }
            // A string list: an array of strings or a comma separated string.
            if( n.Kind != "String" && !IsArrayOf( n, "string" ) ) _error( n.Path, $"'{n.Name}' is a list of strings (or a comma separated string)." );
            return;
        }
        switch( p["type"]?.GetValue<string>() )
        {
            case "boolean":
                if( n.Kind != "Boolean" ) _error( n.Path, $"'{n.Name}' is true or false." );
                break;
            case "integer":
                if( n.Kind != "Number" || !long.TryParse( n.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _ ) ) _error( n.Path, $"'{n.Name}' is an integer." );
                break;
            case "number":
                if( n.Kind != "Number" ) _error( n.Path, $"'{n.Name}' is a number." );
                break;
            case "string":
                CheckString( n, p );
                break;
            case "array":
                if( n.Kind != "Array" ) _error( n.Path, $"'{n.Name}' is a list." );
                else if( p["items"] is JsonObject items && items["type"]?.GetValue<string>() is string itemType && !IsArrayOf( n, itemType ) )
                {
                    _error( n.Path, $"'{n.Name}' is a list of {itemType}." );
                }
                break;
            case "object":
                if( n.Kind != "Object" ) _error( n.Path, $"'{n.Name}' is a section." );
                else if( p["additionalProperties"] is JsonObject entry )
                {
                    // A dictionary of models, or of values. The "Defaults" of a dictionary of models holds the defaults of
                    // its entries.
                    var entryModel = Resolve( entry, defs );
                    bool hasDefaults = p["properties"] is JsonObject dp && dp.ContainsKey( "Defaults" );
                    foreach( var e in _children( n.Path ) )
                    {
                        // "SealedSection" seals the dictionary: it is no entry.
                        if( e.Name.Equals( ConfigurationChecker.SealedSectionKey, StringComparison.OrdinalIgnoreCase ) ) continue;
                        if( entryModel == null ) CheckValue( e, entry, defs, typeName );
                        else if( hasDefaults && e.Name.Equals( "Defaults", StringComparison.OrdinalIgnoreCase ) ) CheckDefaults( e, p, defs );
                        else CheckEntry( e, entryModel, DefName( entry ), defs, typeName );
                    }
                }
                break;
        }
    }

    void CheckString( EditorNodeData n, JsonObject p )
    {
        if( n.Kind != "String" )
        {
            _error( n.Path, $"'{n.Name}' is a string." );
            return;
        }
        var value = JsonSerializer.Deserialize<string>( n.Value! ) ?? "";
        if( p["enum"] is JsonArray values )
        {
            var names = values.Select( v => v?.GetValue<string>() ).ToList();
            if( !names.Contains( value, StringComparer.OrdinalIgnoreCase ) ) _error( n.Path, $"'{n.Name}' is one of '{string.Join( "', '", names )}'." );
        }
        else if( p["x-ck-format"]?.GetValue<string>() == "timespan" )
        {
            if( !TimeSpan.TryParse( value, CultureInfo.InvariantCulture, out var t ) ) _error( n.Path, $"'{n.Name}' is a time span (\"00:05:00\", \"1.00:00:00\")." );
            else if( _ambiguousTimeSpan != null && t.Days != 0 && !value.Contains( '.' ) && value.Count( c => c == ':' ) < 3 )
            {
                // Neither "d.hh:mm:ss" nor "d:hh:mm:ss": a number alone, or "hh:mm:ss" with more than 23 hours that is read "d:hh:mm".
                var days = Math.Abs( t.Days );
                var text = t.ToString( "c", CultureInfo.InvariantCulture );
                _ambiguousTimeSpan( n.Path, $"'{n.Name}' is \"{value}\": its first number is read as days ({days} day{(days > 1 ? "s" : "")}). Write \"{text}\" if this is intended.", text );
            }
        }
        else if( p["format"]?.GetValue<string>() == "uuid" )
        {
            if( !Guid.TryParse( value, out _ ) ) _error( n.Path, $"'{n.Name}' is a uuid." );
        }
        else if( p["format"]?.GetValue<string>() == "uri" )
        {
            if( !Uri.TryCreate( value, UriKind.RelativeOrAbsolute, out _ ) ) _error( n.Path, $"'{n.Name}' is an uri." );
        }
    }

    // The schema of a [ConfigurationTypeNames] list: its string is a "typeName".
    static bool IsTypeNames( JsonArray anyOf )
        => anyOf.OfType<JsonObject>().Any( a => a["x-ck-format"]?.GetValue<string>() == "typeName" );

    // Each entry of a list of type names: a name (no comma), an assembly qualified name or "*, Assembly".
    void CheckTypeNames( EditorNodeData n )
    {
        IEnumerable<string> entries;
        try
        {
            using var d = JsonDocument.Parse( n.Value!, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true } );
            entries = d.RootElement.ValueKind == JsonValueKind.Array
                        ? d.RootElement.EnumerateArray().Select( e => e.GetString() ?? "" ).ToList()
                        : [d.RootElement.GetString() ?? ""];
        }
        catch( JsonException )
        {
            return;
        }
        foreach( var e in entries )
        {
            if( TypeNameError( e ) is string error ) _error( n.Path, $"'{n.Name}': {error}" );
        }
    }

    /// <summary>
    /// Checks the syntax of an entry of a list of type names: a name (no comma: "AllExchangeable", a named frontier...), an
    /// assembly qualified name (<c>"Namespace.Type, Assembly"</c>) or the glob of an assembly (<c>"*, Assembly"</c>).
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <returns>The error, null when the syntax is valid.</returns>
    internal static string? TypeNameError( string entry )
    {
        var e = entry.Trim();
        if( e.Length == 0 ) return "an entry is empty.";
        var comma = e.IndexOf( ',' );
        if( comma < 0 ) return null;
        var type = e[..comma].Trim();
        var assembly = e[(comma + 1)..].Trim();
        if( type.Length == 0 || assembly.Length == 0 )
        {
            return $"'{e}' is not a type name: an entry is a name, \"Namespace.Type, Assembly\" or \"*, Assembly\".";
        }
        return null;
    }

    static bool IsArrayOf( EditorNodeData n, string itemType )
    {
        if( n.Kind != "Array" ) return false;
        try
        {
            using var d = JsonDocument.Parse( n.Value!, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true } );
            return d.RootElement.EnumerateArray().All( e => itemType switch
            {
                "string" => e.ValueKind == JsonValueKind.String,
                "boolean" => e.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "integer" or "number" => e.ValueKind == JsonValueKind.Number,
                "object" => e.ValueKind == JsonValueKind.Object,
                _ => true
            } );
        }
        catch( JsonException )
        {
            return false;
        }
    }
}
