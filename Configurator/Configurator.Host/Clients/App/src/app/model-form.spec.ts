import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { EditorNode, ModelForm, ModelSchema, schemaKeys } from '@local/ck-gen';
import { appConfig } from './app.config';

// The fields stay editable while a value is being written: their edits wait for their turn.
const schema = JSON.stringify( {
    type: 'object',
    properties: {
        One: { type: 'string' }, Two: { type: 'string' }, Count: { type: 'integer' }, Secret: { type: 'string', 'x-ck-secret': true }
    }
} );
const node = ( name: string, value: string | undefined, kind: string, depth = 1 ) => ( { path: 'S' + name, name: name.split( ':' ).pop(), kind, value, depth } ) as unknown as EditorNode;

describe( 'the form of a model', () => {
    it( 'ignores what the build writes', () => {
        const text = JSON.stringify( { type: 'object', properties: { Frontier: { type: 'string' }, Filter: { type: 'string', readOnly: true, 'x-ck-buildOutput': true } } } );
        expect( ModelSchema.parse( text )!.properties().map( p => p.name ) ).toEqual( ['Frontier'] );
        expect( schemaKeys( text ).map( k => k.path ) ).toEqual( ['Frontier'] );
    } );

    async function create() {
        await TestBed.configureTestingModule( { imports: [ModelForm], providers: [...appConfig.providers] } ).compileComponents();
        const f = TestBed.createComponent( ModelForm );
        const writing = signal( false );
        const written: string[] = [];
        const start = ( text: string ) => { written.push( text ); writing.set( true ); };
        f.componentInstance.write.subscribe( w => start( w.path + '=' + w.json ) );
        f.componentInstance.reset.subscribe( n => start( n.path + ' reset' ) );
        f.componentRef.setInput( 'schema', schema );
        f.componentRef.setInput( 'path', 'S' );
        f.componentRef.setInput( 'writing', writing );
        const updateAsync = async () => { f.detectChanges(); await new Promise( r => setTimeout( r ) ); f.detectChanges(); };
        const showAsync = ( ...nodes: EditorNode[] ) => { f.componentRef.setInput( 'nodes', nodes ); return updateAsync(); };
        /** The current write is done: the new state of the document. */
        const doneAsync = ( ...nodes: EditorNode[] ) => { writing.set( false ); return showAsync( ...nodes ); };
        const field = ( key: string, i = 0 ) => ( f.nativeElement as HTMLElement ).querySelectorAll<HTMLInputElement>( `[data-ck-path="s:${key}"] input` )[i];
        const type = ( e: HTMLInputElement, text: string ) => { e.value = text; e.dispatchEvent( new Event( 'input' ) ); };
        const leaveAsync = ( e: HTMLInputElement ) => { e.dispatchEvent( new FocusEvent( 'blur' ) ); return updateAsync(); };
        return { form: f.componentInstance, written, showAsync, doneAsync, updateAsync, field, type, leaveAsync };
    }

    it( 'disables only the key that is written, the other edits wait', async () => {
        const e = await create();
        await e.showAsync();
        e.type( e.field( 'one' ), 'a' );
        await e.leaveAsync( e.field( 'one' ) );
        expect( e.written ).toEqual( ['S:One="a"'] );
        expect( [e.field( 'one' ).disabled, e.field( 'two' ).disabled] ).toEqual( [true, false] );
        // Typed and left during the write: emitted after it.
        e.type( e.field( 'two' ), 'b' );
        await e.leaveAsync( e.field( 'two' ) );
        expect( [e.written.length, e.form.hasPending(), e.field( 'two' ).disabled] ).toEqual( [1, true, true] );
        await e.doneAsync( node( ':One', '"a"', 'String' ) );
        expect( e.written ).toEqual( ['S:One="a"', 'S:Two="b"'] );
        expect( [e.form.hasPending(), e.field( 'one' ).disabled, e.field( 'two' ).value] ).toEqual( [false, false, 'b'] );
        // Typed during the write, not left yet: the new state doesn't change it.
        e.type( e.field( 'one' ), 'abc' );
        await e.doneAsync( node( ':One', '"a"', 'String' ), node( ':Two', '"b"', 'String' ) );
        expect( e.field( 'one' ).value ).toBe( 'abc' );
        expect( e.written.length ).toBe( 2 );
    } );

    it( 'does an edit that waited on the new state', async () => {
        const e = await create();
        const secret = ( name: string ) => [node( ':Secret', undefined, 'Object' ), node( ':Secret:$SECRET', JSON.stringify( name ), 'String', 2 )];
        await e.showAsync( ...secret( '(auto)' ) );
        e.type( e.field( 'secret', 0 ), 'Mine' );
        await e.leaveAsync( e.field( 'secret', 0 ) );
        e.type( e.field( 'secret', 1 ), 'dev' );
        await e.leaveAsync( e.field( 'secret', 1 ) );
        await e.doneAsync( ...secret( 'Mine' ) );
        // The name that was just written is kept.
        expect( e.written ).toEqual( ['S:Secret={"$SECRET":"Mine"}', 'S:Secret={"$SECRET":"Mine","$DEV_DEFAULT":"dev"}'] );
    } );

    it( 'writes a number when its field is left', async () => {
        const e = await create();
        await e.showAsync();
        e.type( e.field( 'count' ), '1' );
        e.type( e.field( 'count' ), '15' );
        await e.updateAsync();
        expect( e.written ).toEqual( [] );
        e.field( 'count' ).dispatchEvent( new KeyboardEvent( 'keydown', { key: 'Enter', keyCode: 13, bubbles: true } as KeyboardEventInit ) );
        await e.updateAsync();
        expect( e.written ).toEqual( ['S:Count=15'] );
        await e.doneAsync( node( ':Count', '15', 'Number' ) );
        e.form.leaveNumber( 'S:Count' );
        expect( e.written.length ).toBe( 1 );
    } );
} );
