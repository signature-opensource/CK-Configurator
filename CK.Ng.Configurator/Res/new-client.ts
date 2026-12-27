/**
 * What "Add a client" writes for each kind of client: its packages, its features and what they require (a feature doesn't
 * write the ones that it requires: the build refuses a client that misses one).
 */

/** The kinds of a new client. */
export type NewClientKind = 'Angular' | 'TypeScript' | 'Empty';

/** What a new client needs. */
export interface NewClient {
    /** The packages of its App. */
    readonly packageIds: ReadonlyArray<string>;
    /** Its section (JSON). */
    readonly json: string;
    /** The "HttpEndpoint" of its party (JSON), when its party must have one. */
    readonly httpEndpointJson?: string;
}

/** The first port from a given one that no value uses. */
function freePort( from: number, used: ReadonlySet<number> ): number {
    let port = from;
    while( used.has( port ) ) ++port;
    return port;
}

/**
 * Computes what a new client needs.
 * @param kind Its kind.
 * @param isHosted Whether its party serves it ("Hosting"): only for an Angular client.
 * @param nodes The properties of the central configuration: the ports that they use are not given again.
 */
export function newClient( kind: NewClientKind, isHosted: boolean, nodes: ReadonlyArray<{ readonly path: string, readonly value?: string | null }> ): NewClient {
    if( kind === 'Empty' ) return { packageIds: ['CK.AppIdentity.PartyClient'], json: '{}' };
    if( kind === 'TypeScript' ) return { packageIds: ['CK.TypeScript'], json: '{ "TypeScript": true }' };
    const ports = new Set<number>();
    for( const n of nodes ) {
        if( /:DevServerPort$/i.test( n.path ) ) ports.add( Number( n.value ) );
        else if( /:HttpEndpoint:/i.test( n.path ) ) for( const m of ( n.value ?? '' ).matchAll( /:(\d+)/g ) ) ports.add( Number( m[1] ) );
    }
    const ngApp = `"TypeScript": true, "NgApp": { "DevServerPort": ${freePort( 4200, ports )} }`;
    if( !isHosted ) return { packageIds: ['CK.TS.Angular'], json: `{ ${ngApp} }` };
    return {
        packageIds: ['CK.TS.Angular', 'CK.TS.AspNet.Clients'],
        json: `{ ${ngApp}, "Hosting": true }`,
        httpEndpointJson: `{ "Urls": "http://localhost:${freePort( 5000, ports )}" }`
    };
}
