/**
 * The JSON Schemas of the configuration models (CK.ConfigurationReader's ConfigurationModelSchema: a subset of JSON Schema
 * 2020-12 with the "x-ck-*" annotations): the keys of a model as a table (the catalog page) and its properties as a form
 * (the editor page).
 */

/** A JSON Schema (an object). */
export type JsonSchema = { [key: string]: any };

/** A key of a configuration model, from its JSON Schema (the keys of the nested models follow their parent). */
export interface SchemaKey {
    /** The configuration path from the section of the type: "Passkey:RpId", "Schemes:{name}:ClientId". */
    readonly path: string;
    readonly depth: number;
    /** The type, in plain words: "string", "time span", "one of Off, Lax, Strict", "list of string", "section"... */
    readonly type: string;
    /** The schema of an opaque section (Kestrel), when it has one. */
    readonly schemaUri?: string;
    readonly required: boolean;
    readonly defaultValue?: string;
    /**
     * The level when it is not Init, "secret" ("secret (burnt in the binary)" at the Compile level: the build burns its
     * value), "per deployment", "no defaults".
     */
    readonly flags: ReadonlyArray<string>;
    readonly description?: string;
}

/**
 * What a property of a model is, for its editor: a value ("boolean", "integer", "number", "string", "enum", "timespan",
 * "uuid", "uri"), a list of strings ("stringList": an array or a comma separated string), another list ("list"), a
 * nested model ("model"), a dictionary of models by name ("dictionary": the named entries) or an opaque section
 * ("opaque": its own external schema, or none).
 */
export type ModelPropertyKind = 'boolean' | 'integer' | 'number' | 'string' | 'enum' | 'timespan' | 'uuid' | 'uri'
                              | 'stringList' | 'list' | 'model' | 'dictionary' | 'opaque';

/** A property of a model. */
export interface ModelProperty {
    readonly name: string;
    readonly kind: ModelPropertyKind;
    readonly required: boolean;
    /** The default of the model (a JSON value), when it has one. */
    readonly defaultValue?: unknown;
    readonly description?: string;
    /** The level when it is not Init ("Compile", "Run"). */
    readonly level?: string;
    readonly secret: boolean;
    /**
     * The template of the development default of a secret (its [ConfigurationDevDefault]: "{Domain}_{AppContext}"...),
     * when the code declares one.
     */
    readonly devDefault?: string;
    readonly perDeployment: boolean;
    /** The values of an "enum". */
    readonly enumValues?: ReadonlyArray<string>;
    /** The nested model ("model") or the model of an entry ("dictionary" of models). */
    readonly model?: JsonSchema;
    /**
     * The name of the {@link model} (its key in the "$defs" of the schema: the full name of its .NET type, as
     * "CK.Cris.CrisFrontierConfiguration"): an editor recognizes a model by it, never by the name of a key.
     */
    readonly modelName?: string;
    /**
     * Whether a "stringList" holds type names ([ConfigurationTypeNames]: its strings are "typeName"): a single string is
     * one entry, never split on its commas ("Namespace.Type, Assembly", "*, Assembly").
     */
    readonly typeNames: boolean;
    /** The kind of an entry of a dictionary of values (no {@link model}). */
    readonly entryKind?: ModelPropertyKind;
    /** The values of an "enum" entry of a dictionary of values. */
    readonly entryEnumValues?: ReadonlyArray<string>;
    /** The external schema of an opaque section. */
    readonly schemaUri?: string;
    /**
     * The "SealedSection" key that the schema declares in every object: it seals a section of a "Defaults" only
     * (elsewhere the reader refuses it), so a form shows it only there.
     */
    readonly sealedSection: boolean;
    /**
     * Whether it is a reserved key of the reader ("Defaults", "SealedSection"): its description is an inline explanation
     * of the key, not the documentation of the model.
     */
    readonly reserved: boolean;
    /** Whether it is the "Defaults" of a model or of a dictionary (the defaults of the sections below it). */
    readonly defaults: boolean;
}

/** The model of a Cris frontier (CK.Cris): its "Types" and "ExcludedTypes" have the frontier editor. */
export const crisFrontierModel = 'CK.Cris.CrisFrontierConfiguration';

/** The build's list of the commands of the owner of a frontier (FE4-d): the frontier editor compares its preview
 * "Commands" with it. */
export interface FrontierBuild {
    /** When the App was built, undefined when it never was. */
    readonly builtAt?: string;
    /** Whether the configuration of the App changed since its build. */
    readonly changedSince: boolean;
    /** The full names of the commands that the owner can send in the build, undefined when the build doesn't know it. */
    readonly commands?: ReadonlyArray<string>;
}

/**
 * A Cris frontier as the configuration writes it at a path (the model form computes it from its nodes, the frontier
 * editor edits it): its entries, or the text of a value that is not an object (an error: a frontier is always an object).
 */
export interface FrontierValue {
    /** Whether the frontier is written at this path. */
    readonly written: boolean;
    /** The JSON text of a written value that is not an object. */
    readonly invalid?: string;
    readonly types: ReadonlyArray<string>;
    readonly excluded: ReadonlyArray<string>;
    /** The frontier that applies when it is not written here: the one of a "Defaults" level. */
    readonly inherited?: { readonly types: ReadonlyArray<string>, readonly excluded: ReadonlyArray<string>, readonly from: string };
}

/**
 * What the "Types" of a client offers in "Add..." (DS4): the types of the set of its App that the spaces of its features
 * cover, grouped by the least feature that covers them ("TypeScript" packages, "NgApp" packages).
 */
export interface ClientTypeOffer {
    readonly groups: ReadonlyArray<{ readonly feature: string, readonly types: ReadonlyArray<{ readonly name: string, readonly typeName: string }> }>;
    /** The client features that declare a space, when the client has none of them: it has nothing to choose. */
    readonly missing: ReadonlyArray<string>;
}

/** The kinds of a leaf: a value, an enum, a duration, a secret (a string) or a list of strings. */
const leafKinds: ReadonlySet<ModelPropertyKind> = new Set( ['boolean', 'integer', 'number', 'string', 'enum', 'timespan', 'uuid', 'uri', 'stringList'] );

/** A model: its JSON Schema, its nested models resolved. */
export class ModelSchema {
    readonly #defs: JsonSchema;

    private constructor( readonly root: JsonSchema ) {
        this.#defs = root['$defs'] ?? {};
    }

    /** Parses the JSON Schema of a model (undefined when it is not valid JSON). */
    static parse( text: string | undefined | null ): ModelSchema | undefined {
        if( !text ) return undefined;
        try {
            return new ModelSchema( JSON.parse( text ) );
        } catch {
            return undefined;
        }
    }

    #kindOf( p: JsonSchema ): { kind: ModelPropertyKind, nested?: JsonSchema, modelName?: string, schemaUri?: string, typeNames?: boolean } {
        const nested = this.resolve( p );
        if( nested ) return { kind: 'model', nested, modelName: ModelSchema.#defName( p ) };
        if( p['$ref'] ) return { kind: 'opaque', schemaUri: p['$ref'] };
        if( p['anyOf'] ) return { kind: 'stringList', typeNames: ( p['anyOf'] as JsonSchema[] ).some( a => a['x-ck-format'] === 'typeName' ) };
        if( p['type'] === 'array' ) return { kind: p['items']?.['type'] === 'string' && !p['items']?.['enum'] ? 'stringList' : 'list' };
        if( p['type'] === 'object' && p['additionalProperties'] ) {
            return { kind: 'dictionary', nested: this.resolve( p['additionalProperties'] ), modelName: ModelSchema.#defName( p['additionalProperties'] ) };
        }
        if( Array.isArray( p['enum'] ) ) return { kind: 'enum' };
        if( p['x-ck-format'] === 'timespan' ) return { kind: 'timespan' };
        if( p['format'] === 'uuid' || p['format'] === 'uri' ) return { kind: p['format'] };
        if( ['boolean', 'integer', 'number', 'string'].includes( p['type'] ) ) return { kind: p['type'] };
        return { kind: 'opaque' };
    }

    /**
     * The JSON text of a new section of a model: its required secrets are handles with the automatic name
     * ({ "$SECRET": "(auto)" }), nothing else is written (the defaults of the model apply).
     */
    static newSection( schema: ModelSchema | undefined, model: JsonSchema | undefined ): string {
        if( !schema || !model ) return '{}';
        const section: { [key: string]: unknown } = {};
        for( const p of schema.properties( model ) ) {
            if( p.secret && p.required ) section[p.name] = { '$SECRET': '(auto)' };
        }
        return JSON.stringify( section );
    }

    /**
     * Whether a property is "flat" (D2): its values are leaves (values, enums, durations, secrets, lists of strings), or
     * a dictionary of them, or a nested model or a dictionary of models whose properties are all leaves. A flat property
     * is edited in the page of its owner (it is no node of the tree); a list, an opaque section, a "Defaults" and a
     * model that is open (the slots of a party: its features) are not flat. Decided on the shape of the model, never on
     * the value.
     */
    isFlat( p: ModelProperty ): boolean {
        if( p.defaults ) return false;
        if( p.sealedSection || leafKinds.has( p.kind ) ) return true;
        if( p.kind === 'dictionary' ) return !p.model || this.#isFlatModel( p.model );
        if( p.kind === 'model' ) return this.#isFlatModel( p.model );
        return false;
    }

    #isFlatModel( model: JsonSchema | undefined ): boolean {
        if( !model ) return false;
        const open = model['x-ck-slots'] || (model['additionalProperties'] && model['additionalProperties'] !== false);
        return !open && this.properties( model ).every( q => q.reserved || leafKinds.has( q.kind ) );
    }

    /** The name of a "#/$defs/..." reference (undefined for anything else). */
    static #defName( s: JsonSchema | undefined ): string | undefined {
        const ref: string | undefined = s?.['$ref'];
        return ref?.startsWith( '#/$defs/' ) ? ref.substring( 8 ) : undefined;
    }

    /** Resolves a "#/$defs/..." reference (undefined for anything else). */
    resolve( s: JsonSchema | undefined ): JsonSchema | undefined {
        const ref: string | undefined = s?.['$ref'];
        return ref?.startsWith( '#/$defs/' ) ? this.#defs[ref.substring( 8 )] : undefined;
    }

    /**
     * The properties of a model (the root by default), in the order of the schema, without the ones that the build writes
     * ([ConfigurationBuildOutput]): the configuration never has them.
     */
    properties( model: JsonSchema = this.root ): ReadonlyArray<ModelProperty> {
        const properties: JsonSchema = model['properties'] ?? {};
        const required: ReadonlyArray<string> = model['required'] ?? [];
        return Object.keys( properties ).filter( name => !properties[name]['x-ck-buildOutput'] ).map( name => {
            const p: JsonSchema = properties[name];
            const { kind, nested, modelName, schemaUri, typeNames } = this.#kindOf( p );
            // A dictionary of values: the kind of its entries.
            const entry: JsonSchema | undefined = kind === 'dictionary' && !nested ? p['additionalProperties'] : undefined;
            return {
                name,
                kind,
                entryKind: entry ? this.#kindOf( entry ).kind : undefined,
                entryEnumValues: entry?.['enum'],
                required: required.includes( name ),
                defaultValue: p['default'],
                description: p['description'],
                level: p['x-ck-level'],
                secret: !!p['x-ck-secret'],
                devDefault: p['x-ck-devDefault'],
                perDeployment: !!p['x-ck-perDeployment'],
                enumValues: p['enum'],
                model: nested,
                modelName: nested ? modelName : undefined,
                typeNames: !!typeNames,
                schemaUri,
                sealedSection: !!p['x-ck-sealedSection'],
                reserved: !!p['x-ck-sealedSection'] || !!p['x-ck-defaults'],
                defaults: !!p['x-ck-defaults']
            };
        } );
    }
}

/**
 * The keys of a model from its JSON Schema: one row per property, the properties of a nested model (a $ref to its
 * $defs) under it, with their configuration path. A model that contains itself is not expanded again.
 */
export function schemaKeys( schemaText: string ): ReadonlyArray<SchemaKey> {
    let root: JsonSchema;
    try {
        root = JSON.parse( schemaText );
    } catch {
        return [];
    }
    const defs: JsonSchema = root['$defs'] ?? {};
    const result: SchemaKey[] = [];
    const resolve = ( s: JsonSchema ): { schema: JsonSchema, def?: string } => {
        const ref: string | undefined = s['$ref'];
        if( ref?.startsWith( '#/$defs/' ) ) {
            const def = ref.substring( 8 );
            return { schema: defs[def] ?? {}, def };
        }
        return { schema: s };
    };
    const walk = ( model: JsonSchema, prefix: string, depth: number, visiting: ReadonlyArray<string> ) => {
        const properties: JsonSchema = model['properties'] ?? {};
        const required: ReadonlyArray<string> = model['required'] ?? [];
        for( const name of Object.keys( properties ) ) {
            const p: JsonSchema = properties[name];
            // "SealedSection" is no key of the model: a "Defaults" seals one of its sections with it.
            // Nor is what the build writes.
            if( p['x-ck-sealedSection'] || p['x-ck-buildOutput'] ) continue;
            const flags: string[] = [];
            if( p['x-ck-level'] ) flags.push( p['x-ck-level'] );
            if( p['x-ck-secret'] ) flags.push( p['x-ck-level'] === 'Compile' ? 'secret (burnt in the binary)' : 'secret' );
            if( p['x-ck-perDeployment'] ) flags.push( 'per deployment' );
            if( p['x-ck-noDefaults'] ) flags.push( 'no defaults' );
            const path = prefix + name;
            // The nested model (a section, the items of a list, the entries of a dictionary) and its path.
            let nested: { schema: JsonSchema, def?: string, path: string } | undefined;
            let type: string;
            let schemaUri: string | undefined;
            const r = resolve( p );
            if( r.def ) {
                type = 'section';
                nested = { ...r, path: path + ':' };
            } else if( p['$ref'] ) {
                type = 'section';
                schemaUri = p['$ref'];
            } else if( p['type'] === 'array' && p['items'] ) {
                const item = resolve( p['items'] );
                if( item.def ) {
                    type = 'list of sections';
                    nested = { ...item, path: path + ':{n}:' };
                } else {
                    type = 'list of ' + valueType( p['items'] );
                }
            } else if( p['anyOf'] ) {
                const array: JsonSchema | undefined = ( p['anyOf'] as JsonSchema[] ).find( a => a['type'] === 'array' );
                type = array?.['items']?.['x-ck-format'] === 'typeName'
                        ? 'list of type names (or one type name)'
                        : 'list of ' + ( array ? valueType( array['items'] ?? {} ) : 'values' ) + ' (or a comma separated string)';
            } else if( p['type'] === 'object' && p['additionalProperties'] ) {
                const entry = resolve( p['additionalProperties'] );
                type = 'sections by name';
                if( entry.def ) nested = { ...entry, path: path + ':{name}:' };
            } else if( Object.keys( p ).every( k => k === 'description' || k.startsWith( 'x-ck-' ) ) ) {
                type = 'section';
            } else {
                type = valueType( p );
            }
            result.push( {
                path,
                depth,
                type,
                schemaUri,
                required: required.includes( name ),
                defaultValue: p['default'] !== undefined ? String( p['default'] ) : undefined,
                flags,
                description: p['description']
            } );
            if( nested && !visiting.includes( nested.def! ) ) {
                walk( nested.schema, nested.path, depth + 1, [...visiting, nested.def!] );
            }
        }
    };
    walk( root, '', 0, [] );
    return result;
}

/** The type of a value in plain words. */
function valueType( s: JsonSchema ): string {
    if( Array.isArray( s['enum'] ) ) return 'one of ' + ( s['enum'] as string[] ).join( ', ' );
    if( s['format'] === 'uuid' ) return 'guid';
    if( s['format'] === 'uri' ) return 'uri';
    if( s['x-ck-format'] === 'timespan' ) return 'time span';
    return s['type'] ?? 'value';
}
