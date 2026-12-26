import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, effect, input, output, Signal, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { NzButtonModule } from 'ng-zorro-antd/button';
import { NzInputModule } from 'ng-zorro-antd/input';
import { NzInputNumberModule } from 'ng-zorro-antd/input-number';
import { NzSelectModule } from 'ng-zorro-antd/select';
import { NzSwitchModule } from 'ng-zorro-antd/switch';
import { NzTagModule } from 'ng-zorro-antd/tag';
import { NzTooltipModule } from 'ng-zorro-antd/tooltip';
import { ClientTypeOffer, crisFrontierModel, describeTimeSpan, DocumentationText, EditorDefaultedValue, EditorNode, EditorProblem, EditorReportPreview, EditorSectionReport, FrontierBuild, FrontierCandidates, FrontierEditor, FrontierValue, JsonSchema, ModelProperty, ModelSchema, parseTimeSpan, TimeSpanEditor } from '@local/ck-gen';

/** The strings of a list: an array, or a string (one entry for a list of type names, comma separated otherwise). */
function toStrings( v: unknown, typeNames: boolean ): string[] {
    return Array.isArray( v ) ? v.map( String )
         : typeof v === 'string' ? (typeNames ? [v.trim()] : v.split( ',' )).map( s => s.trim() ).filter( s => s.length > 0 )
         : [];
}

/** A JSON value from its text (the text itself when it is not JSON), undefined for no text. */
function parseJson( text: string | null | undefined ): unknown {
    if( text == null ) return undefined;
    try { return JSON.parse( text ); } catch { return text; }
}

/** A value written by the form: the path of the key and its JSON text (missing objects of the path are created). */
export interface ModelFormWrite {
    readonly path: string;
    readonly json: string;
    /**
     * The other values to write with it, in the same edit (one undo step): the required secrets that its section lacks
     * (see {@link ModelForm.emitWrite}).
     */
    readonly also?: ReadonlyArray<{ readonly path: string, readonly json: string }>;
}

/**
 * The form of a modeled section: every property of its model (the JSON Schema of its configurable type), present or
 * not. A value is edited in place (its editor by kind), an absent one shows the value that it takes from a "Defaults"
 * level or the default of the model. The form doesn't edit: it emits the edits, the editor page sends them.
 */
@Component( {
    selector: 'ck-model-form',
    imports: [
        DocumentationText,
        FormsModule,
        FrontierEditor,
        NgTemplateOutlet,
        TimeSpanEditor,
        TranslatePipe,
        NzButtonModule,
        NzInputModule,
        NzInputNumberModule,
        NzSelectModule,
        NzSwitchModule,
        NzTagModule,
        NzTooltipModule
    ],
    templateUrl: './model-form.html'
} )
export class ModelForm {
    /** The JSON Schema of the model. */
    readonly schema = input.required<string>();
    /**
     * The names of the properties that lead to the model of the section from the root of the schema (empty: the root): a
     * nested model, the model of the entries of a dictionary ("Tenants", "Local" for the local party of a tenant).
     */
    readonly submodel = input<ReadonlyArray<string>>( [] );
    /** The path of the section. */
    readonly path = input.required<string>();
    /** The properties of the view. */
    readonly nodes = input.required<ReadonlyArray<EditorNode>>();
    /** The values that the absent keys take from a "Defaults" level. */
    readonly defaulted = input<ReadonlyArray<EditorDefaultedValue>>( [] );
    /** The paths of the keys that the form doesn't show (the page edits them elsewhere). */
    readonly hidden = input<ReadonlyArray<string>>( [] );
    /** Whether the view is a deployment (an edit is written in its overlay; "Reset" reverts to the inherited value). */
    readonly deploymentView = input( false );
    readonly disabled = input( false );
    /**
     * Whether a write or a reset of the form is being done: only its key is disabled, the other ones stay editable and what
     * they write waits for its turn (see {@link hasPending}). It is the signal itself: it is read as soon as it changes.
     */
    readonly writing = input<Signal<boolean>>( signal( false ) );
    /** What the frontier editors offer in "Add..." (the candidates of the App of the section), when it has frontiers. */
    readonly frontierCandidates = input<FrontierCandidates | undefined>();
    /** Whether the form is the one of a client feature: its frontiers are the ones of a client application. */
    readonly clientApplication = input( false );
    /** The build's list of the commands of the owner of a frontier, by the path of the frontier (FE4-d). */
    readonly frontierBuild = input<( path: string ) => FrontierBuild | undefined>( () => undefined );
    /** What the CKonf plugins of the profile report on a section (its entries, its previews), by its path. */
    readonly sectionReport = input<( path: string ) => EditorSectionReport | undefined>( () => undefined );
    /** Reads all the Poco types of the frontier at a path (the frontier editor calls it on demand). */
    readonly loadFrontierTypes = input<( path: string ) => Promise<ReadonlyArray<EditorReportPreview>>>( () => Promise.resolve( [] ) );
    /** The problems of the CKonf plugins on a section and its properties, by the path of the section. */
    readonly sectionProblems = input<( path: string ) => ReadonlyArray<EditorProblem>>( () => [] );
    /** What the "Types" of the form offers when the form is the one of a client (DS4). */
    readonly clientTypes = input<ClientTypeOffer | undefined>();

    /** What waits for the end of the current write, by the path of its key, in order. */
    readonly #pending = signal<ReadonlyArray<{ readonly path: string, readonly action: () => void }>>( [] );
    /** The path of the last key that is written. */
    readonly #writtenPath = signal( '' );
    /** The number typed in a field, by its path, until the field is left. */
    readonly #numbers = new Map<string, number | null>();

    /** Whether some edits wait for the end of the current write: the form must not be left before they are emitted. */
    readonly hasPending = computed( () => this.#pending().length > 0 );

    /** True while an edit that waited is emitted: it follows another write, whose error must stay visible. */
    flushing = false;

    constructor() {
        // Once a write is done, the next edit is done on the new state of the document.
        effect( () => {
            if( this.writing()() || this.disabled() || !this.hasPending() ) return;
            untracked( () => {
                const [next, ...others] = this.#pending();
                this.#pending.set( others );
                this.flushing = true;
                try { this.#run( next.path, next.action ); } finally { this.flushing = false; }
            } );
        } );
    }

    /** Whether the control of a key is disabled: the form is, or this key (or what contains it, or is in it) is being written. */
    isDisabled( path: string ): boolean {
        if( this.disabled() ) return true;
        const p = path.toLowerCase() + ':';
        const overlaps = ( other: string ) => { const o = other.toLowerCase() + ':'; return o.startsWith( p ) || p.startsWith( o ); };
        return ( this.writing()() && overlaps( this.#writtenPath() ) ) || this.#pending().some( e => overlaps( e.path ) );
    }

    /** Does an edit now, or once the writes before it are done: it must read the document when it runs. */
    #edit( path: string, action: () => void ): void {
        if( this.writing()() || this.hasPending() ) this.#pending.update( l => [...l, { path, action }] );
        else this.#run( path, action );
    }

    #run( path: string, action: () => void ): void {
        this.#writtenPath.set( path );
        action();
    }

    /** The offer of the "Types" of a client, when the key is the "Types" of the form of a client. */
    clientTypesAt( keyPath: string ): ClientTypeOffer | undefined {
        const offer = this.clientTypes();
        return offer && keyPath.toLowerCase() === (this.path() + ':Types').toLowerCase() ? offer : undefined;
    }

    /** A value to write. */
    readonly write = output<ModelFormWrite>();
    /** A key to reset (removed: the value comes from a "Defaults" level or the default of the model). */
    readonly reset = output<EditorNode>();
    /** A page to select (a property that is a page: a dictionary, a model, see {@link isPageProperty}). */
    readonly selectPath = output<string>();
    /**
     * The "..." menu of a written key (D4): the editor page opens the contextual menu of the key. A kept key (see
     * {@link isKept}) offers no removal.
     */
    readonly menu = output<{ node: EditorNode, event: MouseEvent, keep: boolean, reset?: 'Reset' | 'Remove' | null }>();

    /** The paths of the folded rows that are opened (a folded row is closed by default, see {@link isFolded}). */
    readonly #opened = signal<ReadonlySet<string>>( new Set() );

    /** The new name of an entry, by the path of its dictionary. */
    readonly newEntry = signal<ReadonlyMap<string, string>>( new Map() );

    readonly model = computed( () => ModelSchema.parse( this.schema() ) );

    /** The model of the section: the root of the schema or its submodel (undefined when the schema has none). */
    readonly sectionModel = computed( () => {
        const m = this.model();
        let s: JsonSchema | undefined = m?.root;
        for( const name of this.submodel() ) {
            const lower = name.toLowerCase();
            s = s ? m!.properties( s ).find( p => p.name.toLowerCase() === lower )?.model : undefined;
        }
        return s;
    } );

    readonly #byPath = computed( () => {
        const m = new Map<string, EditorNode>();
        for( const n of this.nodes() ) m.set( n.path.toLowerCase(), n );
        return m;
    } );

    readonly #hidden = computed( () => new Set( this.hidden().map( p => p.toLowerCase() ) ) );

    readonly #defaultedByPath = computed( () => {
        const m = new Map<string, EditorDefaultedValue>();
        for( const d of this.defaulted() ) m.set( d.path.toLowerCase(), d );
        return m;
    } );

    properties( schema: JsonSchema | undefined ): ReadonlyArray<ModelProperty> {
        const m = this.model();
        return m ? m.properties( schema ?? m.root ) : [];
    }

    /** The written property at a path (a removed one, an absent locked one and an implicit section are not). */
    node( path: string ): EditorNode | undefined {
        const n = this.#byPath().get( path.toLowerCase() );
        return n && n.origin !== 'Removed' && n.kind !== 'Absent' && n.kind !== 'Implicit' ? n : undefined;
    }

    /**
     * Whether a property is a page (D2, D5): a dictionary or a model that is not flat (ModelSchema.isFlat), not a
     * "Defaults". The form shows its summary and its link, its page edits it.
     */
    isPageProperty( p: ModelProperty ): boolean {
        return (p.kind === 'model' || p.kind === 'dictionary') && !p.defaults && !!this.model() && !this.model()!.isFlat( p );
    }

    /** The property at a path, written or implicit (the structure of the "AppIdentity" is always there). */
    pageNode( path: string ): EditorNode | undefined {
        const n = this.#byPath().get( path.toLowerCase() );
        return n && n.origin !== 'Removed' && n.kind !== 'Absent' ? n : undefined;
    }

    /** The JSON of a new property that is a page: an empty section (the required keys of a model). */
    newSection( p: ModelProperty ): string {
        return p.kind === 'model' ? ModelSchema.newSection( this.model(), p.model ) : '{}';
    }

    /**
     * Whether the row of a property is folded: a "Defaults" (the defaults of the sections below, rarely edited) shows
     * only its label until it is opened.
     */
    isFolded( p: ModelProperty ): boolean {
        return p.name === 'Defaults';
    }

    /** Whether a folded row is opened. */
    isOpened( path: string ): boolean {
        return this.#opened().has( path.toLowerCase() );
    }

    /** Opens or closes a folded row. */
    toggleFold( path: string ): void {
        const key = path.toLowerCase();
        const opened = new Set( this.#opened() );
        if( !opened.delete( key ) ) opened.add( key );
        this.#opened.set( opened );
    }

    isHidden( path: string ): boolean {
        return this.#hidden().has( path.toLowerCase() );
    }

    /**
     * Whether a property is shown: not {@link hidden}, and a "SealedSection" only in a section of a "Defaults" (an
     * ancestor of its section is a "Defaults"): elsewhere it seals nothing.
     */
    isShown( p: ModelProperty, keyPath: string ): boolean {
        if( this.isHidden( keyPath ) ) return false;
        if( !p.sealedSection ) return true;
        const segments = keyPath.toLowerCase().split( ':' );
        return segments.slice( 0, -2 ).includes( 'defaults' );
    }

    defaultedValue( path: string ): EditorDefaultedValue | undefined {
        return this.#defaultedByPath().get( path.toLowerCase() );
    }

    /** The names of the entries of a dictionary (its child properties). */
    entries( path: string ): ReadonlyArray<string> {
        const prefix = path.toLowerCase() + ':';
        const depth = path.split( ':' ).length;
        return this.nodes().filter( n => n.path.toLowerCase().startsWith( prefix ) && n.depth === depth && n.origin !== 'Removed' ).map( n => n.name );
    }

    /** The current value of a key (parsed JSON), undefined when absent. */
    value( path: string ): unknown {
        const n = this.node( path );
        if( !n || n.value == null ) return undefined;
        try { return JSON.parse( n.value ); } catch { return n.value; }
    }

    /** The text of the value that an absent key takes: from a "Defaults" level, otherwise the default of the model. */
    effective( path: string, p: ModelProperty ): { text: string, from?: string } | undefined {
        const d = this.defaultedValue( path );
        if( d ) return { text: d.value ?? '{...}', from: d.from };
        if( p.defaultValue !== undefined ) return { text: JSON.stringify( p.defaultValue ) };
        return undefined;
    }

    /** The readable text of a duration ("5 min") from its JSON text, returned as is when it is not a duration. */
    durationText( json: string, dayUnit: string ): string {
        const v = parseJson( json );
        const ticks = typeof v === 'string' ? parseTimeSpan( v ) : undefined;
        return ticks === undefined ? json : describeTimeSpan( ticks, dayUnit );
    }

    /** The automatic name of a secret (the builders resolve it: the environment, the domain and the path). */
    readonly autoName = '(auto)';

    /** A handle: the value is a secret ({ "$SECRET": "..." }, with its optional "$DEV_DEFAULT"). */
    isHandle( path: string ): boolean {
        return this.handleName( path ) !== undefined;
    }

    /** The name that a handle writes ("(auto)" included), undefined when it is not a handle. */
    handleName( path: string ): string | undefined {
        const h = this.value( path + ':$SECRET' ) ?? this.value( path + ':$SECRET?' );
        return typeof h === 'string' ? h : undefined;
    }

    /** The name chosen for a secret: empty for the automatic name. */
    chosenName( path: string ): string {
        const name = this.handleName( path );
        return !name || name.toLowerCase() === this.autoName ? '' : name;
    }

    /** The development default that a handle writes ("$DEV_DEFAULT"). */
    writtenDevDefault( path: string ): string | undefined {
        const d = this.value( path + ':$DEV_DEFAULT' );
        return typeof d === 'string' ? d : undefined;
    }

    /** Writes a handle (a deployment never writes a development default). */
    writeHandle( path: string, name: string, devDefault: string | undefined ): void {
        this.#edit( path, () => this.#emitHandle( path, name, devDefault ) );
    }

    #emitHandle( path: string, name: string, devDefault: string | undefined ): void {
        const h: { [key: string]: string } = { '$SECRET': name };
        if( devDefault !== undefined && !this.deploymentView() ) h['$DEV_DEFAULT'] = devDefault;
        this.#emit( path, JSON.stringify( h ) );
    }

    /** The name input of a secret: empty is the automatic name. */
    writeSecretName( path: string, text: string ): void {
        const name = text.trim() || this.autoName;
        this.#edit( path + ':$SECRET', () => {
            if( name === this.handleName( path ) || (name === this.autoName && this.chosenName( path ) === '') ) return;
            this.#emitHandle( path, name, this.writtenDevDefault( path ) );
        } );
    }

    /** The development default input of a secret: empty removes it (the one of the code, if any, applies). */
    writeDevDefault( path: string, text: string ): void {
        this.#edit( path + ':$DEV_DEFAULT', () => {
            if( text === (this.writtenDevDefault( path ) ?? '') ) return;
            this.#emitHandle( path, this.handleName( path ) ?? this.autoName, text === '' ? undefined : text );
        } );
    }

    secretStatusColor( status: string ): string {
        return status === 'Set' ? 'green' : status === 'Missing' ? 'red' : status === 'Default' ? 'blue' : 'default';
    }

    /**
     * The list of strings of a key (an array, or a comma separated string; a list of type names never splits its string:
     * it is one entry). The same array is returned while the value of the key doesn't change: it is the model of a select,
     * a new array at each change detection would never stabilize.
     */
    stringList( path: string, typeNames = false ): string[] {
        const text = this.node( path )?.value ?? '';
        const cached = this.#stringLists.get( path );
        if( cached && cached.text === text ) return cached.list;
        const list = toStrings( this.value( path ), typeNames );
        this.#stringLists.set( path, { text, list } );
        return list;
    }

    readonly #stringLists = new Map<string, { text: string, list: string[] }>();

    /** Whether a property (or the entries of a dictionary) is a Cris frontier: the frontier editor edits it (FE1). */
    isFrontier( p: ModelProperty ): boolean {
        return p.modelName === crisFrontierModel;
    }

    /**
     * The frontier at a path, for its editor: its written lists (a section of type names), or the text of a value that is
     * not an object, and the frontier of a "Defaults" level that applies when it is not written. The same object is
     * returned while its texts don't change (it is an input of the editor).
     */
    frontier( path: string ): FrontierValue {
        const n = this.node( path );
        const types = this.node( path + ':Types' )?.value;
        const excluded = this.node( path + ':ExcludedTypes' )?.value;
        const dTypes = this.defaultedValue( path + ':Types' );
        const dExcluded = this.defaultedValue( path + ':ExcludedTypes' );
        const key = [n?.kind, n?.value, types, excluded, dTypes?.value, dTypes?.from, dExcluded?.value].join( '\u0001' );
        const cached = this.#frontiers.get( path );
        if( cached && cached.key === key ) return cached.value;
        const value: FrontierValue = {
            written: !!n,
            invalid: n && n.kind !== 'Object' ? n.value ?? '' : undefined,
            types: toStrings( parseJson( types ), true ),
            excluded: toStrings( parseJson( excluded ), true ),
            inherited: dTypes || dExcluded
                        ? {
                            types: toStrings( parseJson( dTypes?.value ), true ),
                            excluded: toStrings( parseJson( dExcluded?.value ), true ),
                            from: dTypes?.from ?? dExcluded!.from
                          }
                        : undefined
        };
        this.#frontiers.set( path, { key, value } );
        return value;
    }

    readonly #frontiers = new Map<string, { key: string, value: FrontierValue }>();

    /** Writes a frontier (its whole object), or removes it (null). */
    writeFrontier( path: string, json: string | null ): void {
        if( json !== null ) {
            this.emitWrite( path, json );
            return;
        }
        this.#emitReset( path );
    }

    /** Resets a written key (now, or after the current write). */
    #emitReset( path: string ): void {
        this.#edit( path, () => {
            const n = this.node( path );
            if( n ) this.reset.emit( n );
        } );
    }

    /** The JSON text of a key, for the JSON editor of a list or an opaque section. */
    jsonText( path: string ): string {
        return this.node( path )?.value ?? '';
    }

    toJson( value: unknown ): string {
        return JSON.stringify( value );
    }

    /**
     * Emits a write. Any write in a section fills, silently and in the same edit, the required secrets that it lacks
     * (R2): their handles with the automatic name, a section edited by the form never misses a required secret (it is
     * created by its first write when it is not written). A secret that a "Defaults" level gives is not missing. In a
     * deployment, the overlay writes only its own values: the write is emitted as is.
     */
    emitWrite( path: string, json: string ): void {
        this.#edit( path, () => this.#emit( path, json ) );
    }

    #emit( path: string, json: string ): void {
        const also = this.#missingRequiredSecrets( path );
        this.write.emit( also.length > 0 ? { path, json, also } : { path, json } );
    }

    /** The handles of the required secrets that the section lacks, but the written key. */
    #missingRequiredSecrets( written: string ): ReadonlyArray<{ path: string, json: string }> {
        const model = this.sectionModel();
        const section = this.path();
        const prefix = section.toLowerCase() + ':';
        if( this.deploymentView() || !model || !written.toLowerCase().startsWith( prefix ) ) return [];
        const writtenKey = written.substring( prefix.length ).split( ':' )[0].toLowerCase();
        return this.properties( model )
                   .filter( p => p.secret && p.required && p.name.toLowerCase() !== writtenKey )
                   .map( p => `${section}:${p.name}` )
                   .filter( k => !this.node( k ) && !this.defaultedValue( k ) )
                   .map( k => ( { path: k, json: '{"$SECRET":"(auto)"}' } ) );
    }

    /** A text input: its JSON string, or a reset when it is emptied. */
    writeText( path: string, text: string ): void {
        if( text === '' ) this.#emitReset( path );
        else this.#edit( path, () => {
            if( !this.node( path ) || this.value( path ) !== text ) this.#emit( path, JSON.stringify( text ) );
        } );
    }

    /** Writes the choice of a select (an enum, a list of strings): cleared (null, an empty list), the key is reset. */
    writeChoice( path: string, value: unknown ): void {
        if( value === null || value === undefined || (Array.isArray( value ) && value.length === 0) ) {
            this.#emitReset( path );
            return;
        }
        this.emitWrite( path, JSON.stringify( value ) );
    }

    /** A number being typed (each digit changes it) or stepped: it is written when its field is left, or on Enter. */
    typeNumber( path: string, value: number | null ): void {
        this.#numbers.set( path, value );
    }

    /** Writes the typed number, if any. */
    leaveNumber( path: string ): void {
        const value = this.#numbers.get( path );
        if( value === undefined ) return;
        this.#numbers.delete( path );
        this.writeNumber( path, value );
    }

    writeNumber( path: string, value: number | null ): void {
        if( value === null || value === undefined ) this.#emitReset( path );
        else this.#edit( path, () => {
            if( this.value( path ) !== value ) this.#emit( path, String( value ) );
        } );
    }

    /**
     * Adds an entry to a dictionary: an empty section for a dictionary of models, the default of the kind of its values
     * otherwise.
     */
    addEntry( path: string, p?: ModelProperty ): void {
        const name = ( this.newEntry().get( path ) ?? '' ).trim();
        if( !name ) return;
        const json = !p || p.model ? ModelSchema.newSection( this.model(), p?.model )
                   : p.entryKind === 'boolean' ? 'false'
                   : p.entryKind === 'integer' || p.entryKind === 'number' ? '0'
                   : p.entryKind === 'timespan' ? '"00:00:00"'
                   : p.entryKind === 'enum' && p.entryEnumValues?.length ? JSON.stringify( p.entryEnumValues[0] )
                   : '""';
        this.emitWrite( `${path}:${name}`, json );
        this.setNewEntry( path, '' );
    }

    setNewEntry( path: string, name: string ): void {
        const m = new Map( this.newEntry() );
        m.set( path, name );
        this.newEntry.set( m );
    }

    /**
     * Whether a key is never removed by the form (R2): a required key (a required secret is filled with its section, or by
     * the fix of its error). The deployment view still reverts what its overlay writes.
     */
    isKept( p: ModelProperty ): boolean {
        return p.required;
    }

    /**
     * How the "..." menu of a written key resets it (U1): a value is reset to its default ("Reset", a secret has no default:
     * "Remove"), without confirmation; a model, a dictionary or a page is a thing (null): it is removed once confirmed.
     */
    resetOf( p: ModelProperty, isPage: boolean ): 'Reset' | 'Remove' | null {
        return isPage || p.kind === 'model' || p.kind === 'dictionary' ? null : p.secret ? 'Remove' : 'Reset';
    }
}
