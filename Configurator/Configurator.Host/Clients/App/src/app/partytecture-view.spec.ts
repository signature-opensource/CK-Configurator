import {
    AppCommands, commandsByPackage, drawnPathOf, layoutPartytecture, Partytecture, PartytectureBox, PartytectureConnection, PartytectureFrontier, PartytectureParty
} from '@local/ck-gen';

// The Partytecture: the layout of the parties, their clients and their connections.
function app( name: string ): string {
    return `AppContexts:${name}:App`;
}

function frontier( path: string ): PartytectureFrontier {
    return { path, name: 'AllExchangeable', isAll: true, count: 3, isOutdated: false } as PartytectureFrontier;
}

function party( name: string, more: Partial<PartytectureParty> = {} ): PartytectureParty {
    return { appPath: app( name ), name: '$' + name, isFleet: false, clients: [], tenants: [], ...more } as unknown as PartytectureParty;
}

function clients( name: string, ...names: string[] ): Partial<PartytectureParty> {
    return { clients: names.map( n => ( { path: `${app( name )}:AppIdentity:Local:PartyClient:${n}`, name: n, frontier: frontier( n ) } ) ) } as unknown as Partial<PartytectureParty>;
}

function connection( from: string, to: string, more: Partial<PartytectureConnection> = {} ): PartytectureConnection {
    const end = ( a: string, b: string ) => {
        const remotePath = `${app( a )}:AppIdentity:Remotes:${b}`;
        return { partyPath: app( a ), remotePath, frontier: frontier( remotePath ) };
    };
    return { from: end( from, to ), to: end( to, from ), isOneSided: false, ...more } as unknown as PartytectureConnection;
}

function architecture( parties: PartytectureParty[], connections: PartytectureConnection[], realObjects: string[] = [] ): Partytecture {
    return {
        appContexts: parties.map( ( p, i ) => {
            const path = p.appPath.replace( /:App$/, '' );
            return { path, name: p.name.substring( 1 ), parties: [p], realObjects: i === 0 ? realObjects.map( name => ( { path: `${path}:${name}`, name } ) ) : [] };
        } ),
        connections
    } as unknown as Partytecture;
}

const sample = () => architecture(
    [party( 'Auth3' ), party( 'Front', clients( 'Front', 'App', 'MiniApp' ) ), party( 'Admin', clients( 'Admin', 'App' ) ), party( 'Worker', { isFleet: true } ), party( 'Worker2' )],
    [connection( 'Auth3', 'Front' ), connection( 'Auth3', 'Admin' ), connection( 'Auth3', 'Worker' ), connection( 'Auth3', 'Worker2' )],
    ['SqlServer'] );

function overlap( a: PartytectureBox, b: PartytectureBox ): boolean {
    return a.x < b.x + b.width && b.x < a.x + a.width && a.y < b.y + b.height && b.y < a.y + a.height;
}

function expectDrawable( a: Partytecture ): void {
    const l = layoutPartytecture( a );
    const boxes: PartytectureBox[] = [...l.parties, ...l.externals, ...l.clients, ...l.realObjects];
    boxes.forEach( ( b, i ) => {
        expect( b.x >= 0 && b.y >= 0 && b.x + b.width <= l.width && b.y + b.height <= l.height ).toBe( true );
        boxes.slice( i + 1 ).forEach( o => expect( [b.path, o.path, overlap( b, o )] ).toEqual( [b.path, o.path, false] ) );
    } );
    l.appContexts.forEach( ( b, i ) => l.appContexts.slice( i + 1 ).forEach( o => expect( overlap( b, o ) ).toBe( false ) ) );
    // Two lines never end at the same place: their labels would overlap.
    const ends = l.lines.flatMap( e => [e.from, e.to] ).concat( l.clients.filter( c => !c.isBelow ).map( c => c.end ) ).map( e => `${e.x}|${Math.round( e.y )}` );
    expect( new Set( ends ).size ).toBe( ends.length );
}

describe( 'the Partytecture', () => {
    it( 'has the most connected party in the center, the others on its left then on its right', () => {
        const l = layoutPartytecture( sample() );
        const x = ( name: string ) => l.parties.find( p => p.name === '$' + name )!.x;
        expect( x( 'Front' ) ).toBe( x( 'Admin' ) );
        expect( x( 'Worker' ) ).toBe( x( 'Worker2' ) );
        expect( x( 'Front' ) ).toBeLessThan( x( 'Auth3' ) );
        expect( x( 'Auth3' ) ).toBeLessThan( x( 'Worker' ) );
        // The clients are on the outer side; only an AppContext with a real object (or several Apps) is drawn.
        expect( l.clients.map( c => c.name ) ).toEqual( ['App', 'MiniApp', 'App'] );
        l.clients.forEach( c => expect( c.x ).toBeLessThan( x( 'Front' ) ) );
        // The label of a client is at its arrow, as the ones of the connections.
        l.clients.forEach( c => expect( [c.labelX, c.labelY] ).toEqual( [x( 'Front' ) - 14, c.end.y - 5] ) );
        expect( l.appContexts.map( c => c.name ) ).toEqual( ['Auth3'] );
        expect( l.lines.length ).toBe( 4 );
        expectDrawable( sample() );
    } );

    it( 'draws any system without overlap', () => {
        expectDrawable( architecture( [], [] ) );
        expectDrawable( architecture( [party( 'Alone', clients( 'Alone', 'A', 'B', 'C' ) )], [] ) );
        const tenants = { tenants: [{ path: app( 'Hub' ) + ':AppIdentity:Tenants:Paris', name: 'Paris', isTemplate: false, clients: [] }] } as unknown as Partial<PartytectureParty>;
        const paris = connection( 'Hub', 'Back' );
        paris.from.partyPath = app( 'Hub' ) + ':AppIdentity:Tenants:Paris';
        const external = connection( 'Hub', 'Mailer', { externalName: 'Mailer' } );
        external.to = {} as typeof external.to;
        const external2 = connection( 'Back', 'Partner', { externalName: 'Partner' } );
        external2.to = {} as typeof external2.to;
        const a = architecture(
            [party( 'Back', clients( 'Back', 'A', 'B', 'C', 'D' ) ), party( 'Hub', { ...tenants, ...clients( 'Hub', 'X', 'Y' ) } ), party( 'Jobs' ), party( 'Stock' ), party( 'Pay' )],
            [connection( 'Hub', 'Back' ), paris, external, external2, connection( 'Jobs', 'Back' ), connection( 'Hub', 'Jobs' ), connection( 'Hub', 'Stock' ), connection( 'Stock', 'Pay' ), connection( 'Back', 'Pay' )] );
        // Two Apps in one AppContext.
        const [jobs] = a.appContexts.splice( 2, 1 );
        a.appContexts[1].parties.push( jobs.parties[0] );
        expectDrawable( a );
    } );

    it( 'highlights what the selected property belongs to', () => {
        const l = layoutPartytecture( sample() );
        expect( drawnPathOf( l, undefined ) ).toBeUndefined();
        expect( drawnPathOf( l, '$configurator' ) ).toBeUndefined();
        expect( drawnPathOf( l, `${app( 'Front' )}:AppIdentity:Local:HttpEndpoint` ) ).toBe( app( 'Front' ) );
        expect( drawnPathOf( l, `${app( 'Front' )}:AppIdentity:Remotes:auth3:CrisChannel` ) ).toBe( `${app( 'Front' )}:AppIdentity:Remotes:Auth3` );
        expect( drawnPathOf( l, `${app( 'Front' )}:AppIdentity:Local:PartyClient:App:Cris` ) ).toBe( `${app( 'Front' )}:AppIdentity:Local:PartyClient:App` );
        expect( drawnPathOf( l, 'AppContexts:Auth3:SqlServer:DefaultDatabaseConnectionString' ) ).toBe( 'AppContexts:Auth3:SqlServer' );
        // "Worker2" is not in "Worker".
        expect( drawnPathOf( l, app( 'Worker2' ) ) ).toBe( app( 'Worker2' ) );
    } );

    it( 'groups the commands of a frontier by package, the unknown ones last', () => {
        const commands = {
            commands: [{ name: 'A', package: 'P.Two' }, { name: 'B', package: 'P.One' }, { name: 'C', package: 'P.Two' }],
            remotes: [{ path: 'AppIdentity:Remotes:Auth3', commands: ['A', 'B', 'C'] }],
            clients: [{ name: 'App', commands: ['A', 'Relayed'] }]
        } as unknown as AppCommands;
        const appPath = app( 'Front' );
        const f = frontier( '' );
        expect( commandsByPackage( commands, { frontier: f, appPath, path: `${appPath}:AppIdentity:Remotes:auth3`, isClient: false } ) )
            .toEqual( [{ name: 'P.One', commands: ['B'] }, { name: 'P.Two', commands: ['A', 'C'] }] );
        expect( commandsByPackage( commands, { frontier: f, appPath, path: `${appPath}:AppIdentity:Local:PartyClient:App`, isClient: true } ) )
            .toEqual( [{ name: 'P.Two', commands: ['A'] }, { name: undefined, commands: ['Relayed'] }] );
        expect( commandsByPackage( commands, { frontier: f, appPath, path: `${appPath}:AppIdentity:Remotes:None`, isClient: false } ) ).toEqual( [] );
    } );
} );
