import { TestBed } from '@angular/core/testing';
import { AppCommand, AppCommands, AppHandler, CrisHandling, crisStepsOf, filterCommands, HttpCrisEndpoint } from '@local/ck-gen';
import { appConfig } from './app.config';

// CH2: the commands of an App, each with the methods that handle it in the order of their execution.
function handler( type: string, method: string, assembly?: string ): AppHandler {
    return { type, method, assembly, parameter: assembly ? 'Acme.IOneCommand' : undefined } as AppHandler;
}

function command( name: string, more: Partial<AppCommand> ): AppCommand {
    return {
        name, kind: 'Command', exposure: 'Public', sensitive: false, ambientValues: [], incomingValidators: [], handlingValidators: [],
        configurators: [], restorers: [], postHandlers: [], remotes: [], clients: [], isLocal: false, ...more
    } as unknown as AppCommand;
}

const one = command( 'Acme.IOneCommand', {
    postHandlers: [handler( 'Acme.Log', 'After' )],
    handler: handler( 'Acme.OneService', 'HandleAsync', 'Acme' ),
    handlingValidators: [handler( 'Acme.Rights', 'Check' )],
    incomingValidators: [handler( 'Acme.Local', 'Validate', 'App' )],
    clients: ['Web'],
    remotes: ['AppIdentity:Remotes:Worker']
} );
const two = command( 'Acme.ITwoCommand', { incomingValidators: [handler( 'Acme.Actor', 'Validate' )] } );

describe( 'CrisHandling', () => {
    it( 'orders the steps by their execution and drops the empty ones', () => {
        expect( crisStepsOf( one ).map( s => s.kind ) ).toEqual( ['IncomingValidators', 'HandlingValidators', 'Handler', 'PostHandlers'] );
    } );

    it( 'filters on the commands and on their handlers', () => {
        expect( filterCommands( [one, two], '', true ) ).toEqual( [one] );
        expect( filterCommands( [one, two], '', false ) ).toEqual( [one, two] );
        expect( filterCommands( [one, two], 'actor.val', false ) ).toEqual( [two] );
        expect( filterCommands( [one, two], 'actor.val', true ) ).toEqual( [] );
    } );

    it( 'links the handlers to their source', async () => {
        const sent: Array<{ constructor: { name: string } }> = [];
        const sources = {
            localUnavailable: false,
            sources: [
                { assembly: 'Acme', type: 'Acme.OneService', method: 'HandleAsync', parameter: 'Acme.IOneCommand', line: 12, url: 'https://github.com/o/r/blob/abc/One.cs#L12' },
                { assembly: 'App', type: 'Acme.Local', method: 'Validate', parameter: 'Acme.IOneCommand', line: 3, path: 'C:/Sln/App/Local.cs' }
            ]
        };
        await TestBed.configureTestingModule( {
            imports: [CrisHandling],
            providers: [...appConfig.providers, { provide: HttpCrisEndpoint, useValue: { ambientValuesOverride: {}, sendOrThrowAsync: ( c: { constructor: { name: string } } ) => { sent.push( c ); return Promise.resolve( sources ); } } }]
        } ).compileComponents();
        const f = TestBed.createComponent( CrisHandling );
        const selected: string[] = [];
        f.componentInstance.selectPath.subscribe( p => selected.push( p ) );
        f.componentRef.setInput( 'appPath', 'AppContexts:A:App' );
        f.componentRef.setInput( 'commands', { builtAt: '2026-12-24T10:00:00Z', changedSince: false, commands: [one, two], events: [], remotes: [], clients: [] } as unknown as AppCommands );
        f.detectChanges();
        await new Promise( r => setTimeout( r ) );
        f.detectChanges();
        const page = f.nativeElement as HTMLElement;
        // "Handled here only" is on by default.
        expect( page.querySelectorAll( '.ck-cris-handling-command' ).length ).toBe( 1 );
        const links = Array.from( page.querySelectorAll( 'dd a' ) ) as HTMLAnchorElement[];
        expect( links.map( a => a.textContent!.trim() ) ).toEqual( ['Local.Validate', 'OneService.HandleAsync', 'AppIdentity:Remotes:Worker'] );
        expect( links[1].getAttribute( 'href' ) ).toBe( 'https://github.com/o/r/blob/abc/One.cs#L12' );
        // A handler of the local code is opened by the backend, that never receives a path.
        links[0].click();
        expect( sent.length ).toBe( 2 );
        expect( sent[1] ).toMatchObject( { appPath: 'AppContexts:A:App', assembly: 'App', type: 'Acme.Local', method: 'Validate' } );
        expect( JSON.stringify( Object.values( sent[1] ) ) ).not.toContain( 'C:/Sln' );
        links[2].click();
        expect( selected ).toEqual( ['AppContexts:A:App:AppIdentity:Remotes:Worker'] );
    } );

    it( 'asks again for the missing sources when the state of the editor changes', async () => {
        // The catalog is not opened yet: no source. Then its worker knows all of them.
        const source = ( h: AppHandler ) => ( { ...h, line: 1, url: 'https://github.com/o/r/blob/abc/A.cs#L1' } );
        const answers = [[], [one.handler!, one.incomingValidators[0]].map( source )];
        let count = 0;
        await TestBed.configureTestingModule( {
            imports: [CrisHandling],
            providers: [...appConfig.providers, { provide: HttpCrisEndpoint, useValue: { ambientValuesOverride: {}, sendOrThrowAsync: () => Promise.resolve( { localUnavailable: false, sources: answers[count++] ?? [] } ) } }]
        } ).compileComponents();
        const f = TestBed.createComponent( CrisHandling );
        const updateAsync = async () => { f.detectChanges(); await new Promise( r => setTimeout( r ) ); f.detectChanges(); };
        f.componentRef.setInput( 'appPath', 'AppContexts:A:App' );
        f.componentRef.setInput( 'commands', { builtAt: '2026-12-24T10:00:00Z', changedSince: false, commands: [one], events: [], remotes: [], clients: [] } as unknown as AppCommands );
        f.componentRef.setInput( 'state', {} );
        await updateAsync();
        const links = () => ( f.nativeElement as HTMLElement ).querySelectorAll( 'dd a[href]' ).length;
        expect( [count, links()] ).toEqual( [1, 0] );
        f.componentRef.setInput( 'state', {} );
        await updateAsync();
        expect( [count, links()] ).toEqual( [2, 2] );
        // Nothing is missing (the handlers of an older build, without assembly, have no source): nothing is asked.
        f.componentRef.setInput( 'state', {} );
        await updateAsync();
        expect( count ).toBe( 2 );
    } );
} );
