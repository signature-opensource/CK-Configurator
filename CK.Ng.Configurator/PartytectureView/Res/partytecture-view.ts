import { NgTemplateOutlet } from '@angular/common';
import { afterNextRender, Component, computed, DestroyRef, effect, ElementRef, inject, input, output, OutputEmitterRef, signal, untracked } from '@angular/core';
import { FontAwesomeModule } from '@fortawesome/angular-fontawesome';
import { faXmark } from '@fortawesome/free-solid-svg-icons';
import { TranslatePipe } from '@ngx-translate/core';
import { NzAlertModule } from 'ng-zorro-antd/alert';
import {
    AppCommands, EditorProblem, GetAppCommandsQCommand, GetPartytectureQCommand, HttpCrisEndpoint,
    Partytecture, PartytectureAppContext, PartytectureBadge, PartytectureClient, PartytectureDrawing, PartytectureEnd, PartytectureFrontier,
    PartytectureParty, PartytectureRealObject
} from '@local/ck-gen';

/** A box of the drawing. */
export interface PartytectureBox {
    /** The path that a click selects. */
    readonly path: string;
    readonly name: string;
    readonly x: number;
    readonly y: number;
    readonly width: number;
    readonly height: number;
}

/** A drawn section of a party (a row under its header), or of a client or a tenant domain (an icon in it). */
export interface PartytectureBadgeBox extends PartytectureBox {
    readonly badge: PartytectureBadge;
}

/** A client or a tenant domain, with the icons of its drawn sections. */
export interface PartytectureTenantBox extends PartytectureBox {
    readonly badges: ReadonlyArray<PartytectureBadgeBox>;
}

/** The party of an App: its header, the rows of its badges, then the ones of its tenant domains. */
export interface PartytecturePartyBox extends PartytectureBox {
    readonly party: PartytectureParty;
    readonly tenants: ReadonlyArray<PartytectureTenantBox>;
    readonly badges: ReadonlyArray<PartytectureBadgeBox>;
}

/** An item of the drawing of a real object: its shape (a square) with its text below. */
export interface PartytectureItemBox extends PartytectureBox {
    readonly shape: string;
    readonly detail?: string;
    /** The size of the shape. */
    readonly glyph: number;
}

/** A configured real object: the drawing of its CKonf plugin, or a simple box. */
export interface PartytectureRealObjectBox extends PartytectureBox {
    /** The shape in its title: undefined when its items (or the simple box) are enough. */
    readonly shape?: string;
    /** Whether its text is a title, above its items. */
    readonly hasItems: boolean;
    readonly items: ReadonlyArray<PartytectureItemBox>;
    /** The links to the Apps that have it: only when its AppContext has several Apps. */
    readonly links: ReadonlyArray<string>;
}

/** What a frontier belongs to: the remote or the client of an App. */
export interface PartytectureFrontierOwner {
    readonly frontier: PartytectureFrontier;
    readonly appPath: string;
    /** The path of the remote or of the client. */
    readonly path: string;
    readonly isClient: boolean;
}

/** The end of a line at a node: the arrow points to the node. */
export interface PartytectureLineEnd {
    readonly x: number;
    readonly y: number;
    /** The side of the node: -1 on its left, 1 on its right. */
    readonly side: -1 | 1;
    readonly owner?: PartytectureFrontierOwner;
}

/** A connection between two parties. */
export interface PartytectureLine {
    /** The paths of its remotes: a click selects the first one. */
    readonly paths: ReadonlyArray<string>;
    readonly d: string;
    readonly isOneSided: boolean;
    readonly from: PartytectureLineEnd;
    readonly to: PartytectureLineEnd;
}

/** A client, linked to its party. */
export interface PartytectureClientBox extends PartytectureBox {
    readonly d: string;
    /** The end of its link at its party. */
    readonly end: PartytectureLineEnd;
    /** Whether it is below its party (the center column). */
    readonly isBelow: boolean;
    /** The position of the label of its frontier: at the arrow, as the ones of the connections (at the client when it is below: the arrow is shared). */
    readonly labelX: number;
    readonly labelY: number;
    readonly badges: ReadonlyArray<PartytectureBadgeBox>;
}

/** The drawing: the position of everything. */
export interface PartytectureLayout {
    readonly width: number;
    readonly height: number;
    /** The AppContexts that are drawn: more than one App, or a configured real object. */
    readonly appContexts: ReadonlyArray<PartytectureBox>;
    readonly realObjects: ReadonlyArray<PartytectureRealObjectBox>;
    readonly parties: ReadonlyArray<PartytecturePartyBox>;
    readonly externals: ReadonlyArray<PartytectureBox>;
    readonly clients: ReadonlyArray<PartytectureClientBox>;
    readonly lines: ReadonlyArray<PartytectureLine>;
}

const partyWidth = 190;
const headerHeight = 42;
const rowHeight = 24;
/** The distance between two lines on the side of a node: their labels don't overlap. */
const lineHeight = 24;
const clientWidth = 104;
const clientHeight = 22;
const clientStep = 28;
const clientGap = 130;
const columnGap = 270;
const pad = 10;
const titleHeight = 20;
const unitGap = 18;
const badgeHeight = 18;
/** The icon of a badge. */
const iconSize = 13;
/** The size of the shapes of a real object, by CKonfSize. */
const glyphSizes: Readonly<Record<string, number>> = { Small: 20, Medium: 32, Big: 48 };
const itemsPerRow = 3;
const itemTextHeight = 16;
const realObjectTitle = 22;

/**
 * The shapes of the drawings (CKonfShape), as strokes in a 24x24 square. The plugins only name them.
 */
const shapes: Readonly<Record<string, string>> = {
    Generic: 'M4 6h16v12H4z',
    Database: 'M4 6a8 3 0 1 0 16 0a8 3 0 1 0 -16 0 M4 6v12a8 3 0 0 0 16 0V6 M4 12a8 3 0 0 0 16 0',
    Cloud: 'M7 18.5h10.2a4 4 0 0 0 .5 -7.95a6 6 0 0 0 -11.6 -1.1a4.6 4.6 0 0 0 .9 9.05z',
    Process: 'M3 5h18v14H3z M3 9h18 M6.5 12l2.5 2l-2.5 2 M11.5 16.2h4.5',
    MailServer: 'M3 6h18v12H3z M3 7l9 6.5l9 -6.5',
    Lightning: 'M13.5 2.5L5 13.5h6l-1.5 8L19 10h-6.5z',
    Queue: 'M3 7h4.5v10H3z M9.75 7h4.5v10h-4.5z M16.5 7H21v10h-4.5z',
    Storage: 'M3 5.5h6.5l2 2.5H21v11H3z M3 10.5h18',
    Key: 'M11 12a4 4 0 1 1 -8 0a4 4 0 1 1 8 0z M11 12h10v4 M17 12v3',
    Clock: 'M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0 -18z M12 7v5.2l3.5 2',
    Web: 'M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0 -18z M3 12h18 M12 3c4 5 4 13 0 18 M12 3c-4 5 -4 13 0 18'
};

/** The path of a shape: an unknown one (a more recent profile) is the generic one. */
export function shapePath( shape: string ): string {
    return Object.hasOwn( shapes, shape ) ? shapes[shape] : shapes['Generic'];
}

/** Whether a shape says something: a generic badge is its text only. */
export function hasIcon( shape: string ): boolean {
    return shape !== 'Generic' && Object.hasOwn( shapes, shape );
}

/** The items of a drawing: a drawing without items is its own single one, a generic one has none. */
function itemsOf( d: PartytectureDrawing | undefined ): ReadonlyArray<{ readonly shape: string, readonly text: string, readonly detail?: string, readonly path?: string }> {
    if( !d ) return [];
    return d.items.length > 0 ? d.items : hasIcon( d.shape ) ? [{ shape: d.shape, text: '' }] : [];
}

function glyphOf( d: PartytectureDrawing ): number {
    return glyphSizes[d.size] ?? glyphSizes['Medium'];
}

function realObjectHeight( r: PartytectureRealObject ): number {
    const count = itemsOf( r.drawing ).length;
    if( count === 0 ) return clientStep - 4;
    const text = r.drawing!.items.length > 0 ? itemTextHeight : 4;
    return realObjectTitle + Math.ceil( count / itemsPerRow ) * ( glyphOf( r.drawing! ) + text ) + 6;
}

/** The icons at the right of a small box, the generic ones have none. */
function iconsIn( badges: ReadonlyArray<PartytectureBadge>, right: number, middle: number ): PartytectureBadgeBox[] {
    const visible = badges.filter( b => hasIcon( b.drawing.shape ) );
    return visible.map( ( badge, i ) => ( {
        badge, path: badge.path, name: badge.drawing.text,
        x: right - ( visible.length - i ) * ( iconSize + 3 ), y: middle - iconSize / 2, width: iconSize, height: iconSize
    } ) );
}

type Column = -1 | 0 | 1;

/** What a column stacks: an AppContext with its parties, or a party outside the solution. */
interface Unit {
    readonly appContext?: PartytectureAppContext;
    readonly external?: { readonly path: string, readonly name: string };
    column: Column;
}

/** A client with the App that serves it. */
interface OwnedClient {
    readonly client: PartytectureClient;
    readonly name: string;
}

function clientsOf( p: PartytectureParty ): ReadonlyArray<OwnedClient> {
    return [...p.clients.map( client => ( { client, name: client.name } ) ),
            ...p.tenants.flatMap( t => t.clients.map( client => ( { client, name: `${t.name}/${client.name}` } ) ) )];
}

function isBoxed( c: PartytectureAppContext ): boolean {
    return c.parties.length > 1 || c.realObjects.length > 0;
}

/**
 * Computes the layout: the most connected party is in the center column, the other AppContexts on its left then on its
 * right, in document order; the clients are on the outer side of their party (below it in the center). It depends on the
 * parties and their connections only: another edit moves nothing.
 */
export function layoutPartytecture( a: Partytecture ): PartytectureLayout {
    // The App of a party or of a tenant domain.
    const appOf = new Map<string, string>();
    for( const p of a.appContexts.flatMap( c => c.parties ) ) {
        appOf.set( p.appPath, p.appPath );
        for( const t of p.tenants ) appOf.set( t.path, p.appPath );
    }
    const degrees = new Map<string, number>();
    for( const c of a.connections ) {
        for( const e of [c.from, c.to] ) {
            const app = e.partyPath && appOf.get( e.partyPath );
            if( app ) degrees.set( app, ( degrees.get( app ) ?? 0 ) + 1 );
        }
    }

    // The columns.
    const units: Unit[] = a.appContexts.map( appContext => ( { appContext, column: 0 as Column } ) );
    const degreeOf = ( u: Unit ) => Math.max( 0, ...u.appContext!.parties.map( p => degrees.get( p.appPath ) ?? 0 ) );
    const center = units.reduce<Unit | undefined>( ( best, u ) => !best || degreeOf( u ) > degreeOf( best ) ? u : best, undefined );
    // An estimation is enough to balance the two sides.
    const estimate = ( u: Unit ) => unitGap + u.appContext!.parties.reduce( ( h, p ) => h + Math.max( headerHeight + p.tenants.length * rowHeight, clientsOf( p ).length * clientStep ), 0 );
    const others = units.filter( u => u !== center );
    const total = others.reduce( ( h, u ) => h + estimate( u ), 0 );
    let before = 0;
    for( const u of others ) {
        const h = estimate( u );
        u.column = before + h / 2 <= total / 2 ? -1 : 1;
        before += h;
    }
    // A party outside the solution follows its party, or goes to the emptier side when this one is in the center.
    const columns = new Map<Column, Unit[]>( [[-1, others.filter( u => u.column === -1 )], [0, center ? [center] : []], [1, others.filter( u => u.column === 1 )]] );
    const columnOf = new Map<string, Column>();
    for( const u of units ) for( const p of u.appContext!.parties ) columnOf.set( p.appPath, u.column );
    for( const c of a.connections ) {
        if( c.externalName == null || !c.from.remotePath ) continue;
        let column = columnOf.get( appOf.get( c.from.partyPath ?? '' ) ?? '' ) ?? 0;
        if( column === 0 ) column = columns.get( -1 )!.length < columns.get( 1 )!.length ? -1 : 1;
        columnOf.set( c.from.remotePath, column );
        columns.get( column )!.push( { external: { path: c.from.remotePath, name: c.externalName }, column } );
    }

    // The ends of the connections on each side of the nodes: a node is as high as its lines.
    const ends = a.connections.map( c => {
        const from = c.from.partyPath!;
        const to = c.externalName != null ? c.from.remotePath! : c.to.partyPath!;
        const cf = columnOf.get( appOf.get( from ) ?? from ) ?? 0;
        const ct = columnOf.get( appOf.get( to ) ?? to ) ?? 0;
        // In the same column, the line goes round by the inner side.
        const inner: -1 | 1 = cf === 1 ? -1 : 1;
        return { c, from, to, fromSide: cf === ct ? inner : cf < ct ? 1 as const : -1 as const, toSide: cf === ct ? inner : cf < ct ? -1 as const : 1 as const };
    } );
    const lineCount = ( node: string ) => {
        const count = ( side: number ) => ends.filter( e => e.from === node && e.fromSide === side ).length + ends.filter( e => e.to === node && e.toSide === side ).length;
        return Math.max( count( -1 ), count( 1 ) );
    };
    const rowOf = ( path: string ) => Math.max( rowHeight, lineCount( path ) * lineHeight );
    // A party is as high as its clients beside it: each one has its arrow, with its label.
    const headerOf = ( p: PartytectureParty ) => Math.max( headerHeight + ( p.badges.length > 0 ? p.badges.length * badgeHeight + 4 : 0 ),
                                                           lineCount( p.appPath ) * lineHeight + 8,
                                                           columnOf.get( p.appPath ) === 0 ? 0 : clientsOf( p ).length * clientStep - p.tenants.reduce( ( h, t ) => h + rowOf( t.path ), 0 ) );
    const partyHeight = ( p: PartytectureParty ) => headerOf( p ) + p.tenants.reduce( ( h, t ) => h + rowOf( t.path ), 0 );
    const blockHeight = ( p: PartytectureParty, column: Column ) => {
        const h = partyHeight( p );
        const clients = clientsOf( p ).length * clientStep;
        return column === 0 && clients ? h + clients + 8 : h;
    };
    const unitHeight = ( u: Unit ) => {
        const c = u.appContext;
        if( !c ) return headerHeight;
        const h = c.parties.reduce( ( s, p ) => s + blockHeight( p, u.column ), 0 ) + ( c.parties.length - 1 ) * unitGap;
        return isBoxed( c ) ? titleHeight + h + c.realObjects.reduce( ( s, r ) => s + realObjectHeight( r ) + 8, 0 ) + 2 * pad : h;
    };
    const columnHeight = ( units: Unit[] ) => units.reduce( ( h, u ) => h + unitHeight( u ), 0 ) + Math.max( 0, units.length - 1 ) * unitGap;
    const height = Math.max( 0, ...[...columns.values()].map( columnHeight ) ) + 2 * pad;

    const hasClients = ( column: Column ) => columns.get( column )!.some( u => u.appContext?.parties.some( p => clientsOf( p ).length > 0 ) );
    const outer = ( column: Column ) => hasClients( column ) ? clientWidth + clientGap : 0;
    let x = 2 * pad;
    const xOf = new Map<Column, number>();
    if( columns.get( -1 )!.length > 0 ) {
        xOf.set( -1, x + outer( -1 ) );
        x += outer( -1 ) + partyWidth + columnGap;
    }
    xOf.set( 0, x );
    x += partyWidth;
    if( columns.get( 1 )!.length > 0 ) {
        xOf.set( 1, x + columnGap );
        x += columnGap + partyWidth + outer( 1 );
    }
    const width = x + 2 * pad;

    // The boxes.
    const appContexts: PartytectureBox[] = [];
    const realObjects: PartytectureRealObjectBox[] = [];
    const parties: PartytecturePartyBox[] = [];
    const externals: PartytectureBox[] = [];
    const clients: PartytectureClientBox[] = [];
    const nodes = new Map<string, { x: number, y: number, height: number }>();
    for( const [column, stack] of columns ) {
        const left = xOf.get( column )!;
        let y = ( height - columnHeight( stack ) ) / 2;
        for( const u of stack ) {
            const top = y;
            if( u.external ) {
                externals.push( { ...u.external, x: left, y, width: partyWidth, height: headerHeight } );
                nodes.set( u.external.path, { x: left, y, height: headerHeight } );
            } else if( u.appContext ) {
                const c = u.appContext;
                const boxed = isBoxed( c );
                if( boxed ) y += titleHeight + pad;
                for( const p of c.parties ) {
                    const h = partyHeight( p );
                    const partyTop = y;
                    const header = headerOf( p );
                    nodes.set( p.appPath, { x: left, y: partyTop, height: header } );
                    let row = partyTop + header;
                    const tenants = p.tenants.map( t => {
                        const box = { path: t.path, name: t.name, x: left, y: row, width: partyWidth, height: rowOf( t.path ), badges: iconsIn( t.badges, left + partyWidth - 10, row + 10 ) };
                        nodes.set( t.path, box );
                        row += box.height;
                        return box;
                    } );
                    const badges = p.badges.map( ( badge, i ) => ( {
                        badge, path: badge.path, name: badge.drawing.text, x: left + 10, y: partyTop + headerHeight - 2 + i * badgeHeight, width: partyWidth - 20, height: badgeHeight
                    } ) );
                    parties.push( { path: p.appPath, name: p.name, party: p, tenants, badges, x: left, y: partyTop, width: partyWidth, height: h } );
                    layoutClients( p, column, left, partyTop, h );
                    y += blockHeight( p, column ) + unitGap;
                }
                y -= unitGap;
                if( boxed ) {
                    c.realObjects.forEach( ( r, i ) => {
                        const box = layoutRealObject( r, left, y + 8 );
                        // The links are on the side without clients, in the padding of the AppContext.
                        const side = column === -1 ? 1 : -1;
                        const edge = side === 1 ? left + partyWidth : left;
                        const lane = edge + side * ( 3 + 3 * ( i % 3 ) );
                        const links = c.parties.length < 2 ? [] : r.appPaths.flatMap( path => {
                            const n = nodes.get( path );
                            return n ? [`M ${edge} ${n.y + 12} H ${lane} V ${box.y + 12} H ${edge}`] : [];
                        } );
                        realObjects.push( { ...box, links } );
                        y += box.height + 8;
                    } );
                    y += pad;
                    const extra = c.parties.some( p => clientsOf( p ).length > 0 ) && column !== 0 ? clientWidth + clientGap : 0;
                    appContexts.push( { path: c.path, name: c.name, x: left - pad - ( column === -1 ? extra : 0 ), y: top, width: partyWidth + 2 * pad + extra, height: y - top } );
                }
            }
            y = top + unitHeight( u ) + unitGap;
        }
    }

    // The lines: the ends of a side of a node are ordered as the nodes that they reach, they cross less.
    const middle = ( node: string ) => { const n = nodes.get( node ); return n ? n.y + n.height / 2 : 0; };
    const anchors = new Map<string, number>();
    for( const [path, n] of nodes ) {
        for( const side of [-1, 1] ) {
            const atSide = ends.flatMap( ( e, i ) => [
                ...( e.from === path && e.fromSide === side ? [{ key: `${i}|from`, other: middle( e.to ) }] : [] ),
                ...( e.to === path && e.toSide === side ? [{ key: `${i}|to`, other: middle( e.from ) }] : [] )] );
            atSide.sort( ( l, r ) => l.other - r.other );
            const first = n.y + n.height / 2 - ( atSide.length - 1 ) * lineHeight / 2;
            atSide.forEach( ( e, i ) => anchors.set( e.key, first + i * lineHeight ) );
        }
    }
    const lines = ends.flatMap( ( e, i ): PartytectureLine[] => {
        const f = nodes.get( e.from );
        const t = nodes.get( e.to );
        if( !f || !t ) return [];
        const from = { x: f.x + ( e.fromSide === 1 ? partyWidth : 0 ), y: anchors.get( `${i}|from` )!, side: e.fromSide, owner: ownerOf( e.c.from ) };
        const to = { x: t.x + ( e.toSide === 1 ? partyWidth : 0 ), y: anchors.get( `${i}|to` )!, side: e.toSide, owner: ownerOf( e.c.to ) };
        const bend = Math.max( 90, Math.abs( to.x - from.x ) * 0.5 );
        return [{
            paths: [e.c.from.remotePath, e.c.to.remotePath].filter( ( p ): p is string => !!p ),
            d: `M ${from.x} ${from.y} C ${from.x + from.side * bend} ${from.y}, ${to.x + to.side * bend} ${to.y}, ${to.x} ${to.y}`,
            isOneSided: e.c.isOneSided,
            from,
            to
        }];
    } );
    return { width, height, appContexts, realObjects, parties, externals, clients, lines };

    function ownerOf( e: PartytectureEnd ): PartytectureFrontierOwner | undefined {
        const appPath = e.partyPath && appOf.get( e.partyPath );
        return e.frontier && e.remotePath && appPath ? { frontier: e.frontier, appPath, path: e.remotePath, isClient: false } : undefined;
    }

    function layoutRealObject( r: PartytectureRealObject, left: number, top: number ): Omit<PartytectureRealObjectBox, 'links'> {
        const all = itemsOf( r.drawing );
        const glyph = r.drawing ? glyphOf( r.drawing ) : 0;
        const hasText = !!r.drawing && r.drawing.items.length > 0;
        const step = glyph + ( hasText ? itemTextHeight : 4 );
        const items = all.map( ( o, i ): PartytectureItemBox => {
            const row = Math.floor( i / itemsPerRow );
            const width = partyWidth / Math.min( itemsPerRow, all.length - row * itemsPerRow );
            return { path: o.path ?? r.path, name: o.text, shape: o.shape, detail: o.detail, glyph, x: left + ( i % itemsPerRow ) * width, y: top + realObjectTitle + row * step, width, height: step };
        } );
        // The shape of the container is in the title when an item has another one.
        const shape = r.drawing && hasIcon( r.drawing.shape ) && all.some( o => o.shape !== r.drawing!.shape ) ? r.drawing.shape : undefined;
        return { path: r.path, name: r.drawing?.text ?? r.name, shape, hasItems: items.length > 0, items, x: left, y: top, width: partyWidth, height: realObjectHeight( r ) };
    }

    function layoutClients( p: PartytectureParty, column: Column, left: number, partyTop: number, h: number ): void {
        const all = clientsOf( p );
        const first = column === 0 ? partyTop + h + 14 : partyTop + ( h - all.length * clientStep ) / 2 + ( clientStep - clientHeight ) / 2;
        all.forEach( ( { client, name }, i ) => {
            const y = first + i * clientStep;
            const my = y + clientHeight / 2;
            const box = { path: client.path, name, y, width: clientWidth, height: clientHeight };
            const owner = client.frontier ? { frontier: client.frontier, appPath: p.appPath, path: client.path, isClient: true } : undefined;
            if( column === 0 ) {
                // Below its party: linked to the bottom of the party.
                const trunk = left + 12;
                const cx = left + partyWidth - clientWidth;
                clients.push( { ...box, x: cx, badges: iconsIn( client.badges, cx + clientWidth - 5, my ), d: `M ${trunk} ${partyTop + h} V ${my} H ${cx}`, end: { x: trunk, y: partyTop + h, side: 1, owner }, isBelow: true, labelX: trunk + 6, labelY: my - 4 } );
            } else {
                const cx = column === -1 ? left - clientGap - clientWidth : left + partyWidth + clientGap;
                const px = column === -1 ? left : left + partyWidth;
                const from = column === -1 ? cx + clientWidth : cx;
                clients.push( { ...box, x: cx, badges: iconsIn( client.badges, cx + clientWidth - 5, my ), d: `M ${from} ${my} H ${px}`, end: { x: px, y: my, side: column, owner }, isBelow: false, labelX: px + column * 14, labelY: my - 5 } );
            }
        } );
    }
}

/** The path of the drawing that a selected property belongs to: the longest one that contains it. */
export function drawnPathOf( layout: PartytectureLayout, selected: string | undefined ): string | undefined {
    if( !selected ) return undefined;
    const s = selected.toLowerCase();
    const paths = [
        ...layout.appContexts, ...layout.realObjects, ...layout.clients, ...layout.parties.flatMap( p => [p, ...p.tenants] )
    ].map( b => b.path ).concat( layout.lines.flatMap( l => l.paths ) );
    let best: string | undefined;
    for( const p of paths ) {
        const lower = p.toLowerCase();
        if( ( s === lower || s.startsWith( lower + ':' ) ) && p.length > ( best?.length ?? 0 ) ) best = p;
    }
    return best;
}

/**
 * The Apps that an App can be connected to: the other ones, without the ones that it is connected to. The value is the path
 * of the remote whose other side is missing when they have a one-sided connection: it is repaired rather than added.
 */
export function connectionTargets( a: Partytecture, appPath: string ): ReadonlyMap<string, string | undefined> {
    const targets = new Map<string, string | undefined>();
    for( const p of a.appContexts.flatMap( c => c.parties ) ) {
        if( p.appPath === appPath ) continue;
        const c = a.connections.find( c => ( c.from.partyPath === appPath && c.to.partyPath === p.appPath )
                                           || ( c.from.partyPath === p.appPath && c.to.partyPath === appPath ) );
        if( !c ) targets.set( p.appPath, undefined );
        else if( c.isOneSided ) targets.set( p.appPath, c.from.remotePath ?? c.to.remotePath );
    }
    return targets;
}

/** The party of the drawing at a point. */
export function partyAt( layout: PartytectureLayout, x: number, y: number ): PartytecturePartyBox | undefined {
    return layout.parties.find( p => x >= p.x && x <= p.x + p.width && y >= p.y && y <= p.y + p.height );
}

/** A new connection between two Apps (their paths). */
export interface PartytectureConnect {
    readonly from: string;
    readonly to: string;
}

/** The contextual menu to open: of something (an App, a client, a remote...), or of the background without a path. */
export interface PartytectureMenu {
    readonly event: MouseEvent;
    readonly path?: string;
}

/** The connection that is being drawn, from the handle of a party to the pointer. */
interface DrawnConnection {
    readonly from: string;
    readonly startX: number;
    readonly startY: number;
    readonly x: number;
    readonly y: number;
    readonly targets: ReadonlyMap<string, string | undefined>;
    /** The target under the pointer. */
    readonly over?: string;
}

/** The commands of a package that a frontier lets through. */
export interface PartytecturePackage {
    /** Undefined for the commands that the App doesn't describe (its host relays them) or that the catalog doesn't know. */
    readonly name?: string;
    readonly commands: ReadonlyArray<string>;
}

/** The commands that a frontier lets through in the last build of its App, by package. */
export function commandsByPackage( commands: AppCommands, owner: PartytectureFrontierOwner ): ReadonlyArray<PartytecturePackage> {
    const relative = owner.path.substring( owner.appPath.length + 1 ).toLowerCase();
    const names = owner.isClient
                    ? commands.clients.find( c => relative.endsWith( ':' + c.name.toLowerCase() ) )?.commands
                    : commands.remotes.find( r => r.path.toLowerCase() === relative )?.commands;
    const packages = new Map( commands.commands.map( c => [c.name, c.package] ) );
    const groups = new Map<string, string[]>();
    for( const n of names ?? [] ) {
        const key = packages.get( n ) ?? '';
        let g = groups.get( key );
        if( !g ) groups.set( key, g = [] );
        g.push( n );
    }
    return [...groups].sort( ( [l], [r] ) => !l ? 1 : !r ? -1 : l.localeCompare( r ) ).map( ( [name, commands] ) => ( { name: name || undefined, commands } ) );
}

/** The frontier whose commands are shown over the drawing. */
interface OpenedFrontier {
    readonly owner: PartytectureFrontierOwner;
    readonly left: number;
    readonly packages?: ReadonlyArray<PartytecturePackage>;
}

const popoverWidth = 380;
/** The handles are at the bottom of the sides of a party: the lines end around the middle. */
const handleOffset = 9;

/**
 * The "Partytecture": the architecture of the System in the view of the editor. It is read when it is shown and each time
 * the state of the editor changes. A click selects what the pages of the editor edit. A connection is drawn from the handle
 * of a party to another party; this component edits nothing: it emits what to do.
 */
@Component( {
    selector: 'ck-partytecture-view',
    imports: [NgTemplateOutlet, FontAwesomeModule, NzAlertModule, TranslatePipe],
    templateUrl: './partytecture-view.html'
} )
export class PartytectureView {
    readonly #cris = inject( HttpCrisEndpoint );

    /** The deployment of the view, undefined for the central configuration. */
    readonly deployment = input<string>();
    /** The state of the editor: the architecture is read again when it changes. */
    readonly state = input<unknown>();
    /** The path of the selected property: what it belongs to is highlighted. */
    readonly selectedPath = input<string>();
    /** The problems of the view: the ones of a party are counted on it. */
    readonly problems = input<ReadonlyArray<EditorProblem>>( [] );
    /** Whether the structure can be edited: not in the view of a deployment (only a missing side can be added there). */
    readonly editable = input( false );
    /** Whether parties and clients can be added: they need the catalog. */
    readonly canAdd = input( false );
    /** Whether a command is running: no connection is drawn or repaired. */
    readonly busy = input( false );
    /** Emits the path of a property to select. */
    readonly selectPath = output<string>();
    /** Emits the path of an App whose "Cris Handling" page must be shown. */
    readonly selectCrisHandling = output<string>();
    /** Emits the two Apps to connect. */
    readonly connect = output<PartytectureConnect>();
    /** Emits the name of the AppContext that must have a new party, undefined for any one. */
    readonly addParty = output<string | undefined>();
    /** Emits the path of the App that must have a new client. */
    readonly addClient = output<string>();
    /** Emits the path of the remote whose other side must be added. */
    readonly repair = output<string>();
    /** Emits the contextual menu to open. */
    readonly menu = output<PartytectureMenu>();
    /** Emits the path of the remote or of the client to remove (the Delete key). */
    readonly remove = output<string>();

    readonly architecture = signal<Partytecture | undefined>( undefined );
    readonly error = signal<string | undefined>( undefined );
    readonly layout = computed( () => { const a = this.architecture(); return a && a.appContexts.length > 0 ? layoutPartytecture( a ) : undefined; } );
    readonly drawnPath = computed( () => { const l = this.layout(); return l && drawnPathOf( l, this.selectedPath() ); } );
    readonly opened = signal<OpenedFrontier | undefined>( undefined );
    readonly closeIcon = faXmark;
    /** The connection that is being drawn. */
    readonly drawn = signal<DrawnConnection | undefined>( undefined );
    readonly popoverWidth = popoverWidth;

    readonly #size = signal<{ width: number, height: number } | undefined>( undefined );
    /** The drawing fits the panel as long as its text is readable (the panel scrolls below), and is never enlarged. */
    readonly scale = computed( () => {
        const l = this.layout();
        const s = this.#size();
        return l && s ? Math.min( 1, Math.max( 0.65, Math.min( s.width / l.width, s.height / l.height ) ) ) : 1;
    } );
    #request = 0;
    #commandsRequest = 0;

    constructor() {
        const host = inject<ElementRef<HTMLElement>>( ElementRef );
        const destroyRef = inject( DestroyRef );
        afterNextRender( () => {
            if( typeof ResizeObserver === 'undefined' ) return;
            const o = new ResizeObserver( () => {
                // Without its scroll bars: they would make the size oscillate.
                const { offsetWidth: width, offsetHeight: height } = host.nativeElement;
                if( width > 0 && height > 0 ) this.#size.set( { width: width - 2, height: height - 2 } );
            } );
            o.observe( host.nativeElement );
            destroyRef.onDestroy( () => o.disconnect() );
        } );
        effect( () => {
            const deployment = this.deployment();
            this.state();
            untracked( () => void this.#readAsync( deployment ) );
        } );
        // What becomes highlighted is made visible: a new party, or what is selected in the tree.
        let visible: string | undefined;
        effect( () => {
            const path = this.drawnPath();
            if( path === visible ) return;
            visible = path;
            if( path ) setTimeout( () => host.nativeElement.querySelector( '.ck-pty-selected' )?.scrollIntoView?.( { block: 'nearest', inline: 'nearest' } ) );
        } );
        effect( () => {
            this.deployment();
            untracked( () => {
                this.opened.set( undefined );
                this.drawn.set( undefined );
            } );
        } );
    }

    async #readAsync( deployment: string | undefined ): Promise<void> {
        const request = ++this.#request;
        const c = new GetPartytectureQCommand();
        c.deployment = deployment;
        try {
            const r = await this.#cris.sendOrThrowAsync( c ) as Partytecture;
            if( request !== this.#request ) return;
            this.architecture.set( r );
            this.error.set( undefined );
        } catch( e ) {
            if( request === this.#request ) this.error.set( String( e ) );
        }
    }

    /** Whether something is what the selected property belongs to. */
    isSelected( ...paths: ReadonlyArray<string> ): boolean {
        const d = this.drawnPath();
        return !!d && paths.includes( d );
    }

    errorCount( path: string ): number {
        const p = path.toLowerCase();
        return this.problems().filter( x => x.severity === 'Error' && ( x.path.toLowerCase() === p || x.path.toLowerCase().startsWith( p + ':' ) ) ).length;
    }

    /** The label of a frontier: its name ("All" for AllExchangeable), cut to its place, then its number of commands. */
    label( f: PartytectureFrontier, max: number ): string {
        const name = f.isAll ? 'All' : f.name;
        const count = f.count?.toString();
        if( !name ) return count ?? '…';
        const cut = name.length > max ? name.substring( 0, max - 1 ) + '…' : name;
        return count ? `${cut} ${count}` : cut;
    }

    /** The configured instances of a fleet and its bound: "2", "2..4". */
    instances( p: PartytectureParty ): string {
        const count = p.instanceCount ?? 0;
        return p.maxInstanceCount != null && p.maxInstanceCount !== count ? `${count}..${p.maxInstanceCount}` : `${count}`;
    }

    readonly shapePath = shapePath;
    readonly hasIcon = hasIcon;
    readonly iconSize = iconSize;
    readonly handleOffset = handleOffset;
    readonly sides = [-1, 1] as const;

    /** The transformation that draws a shape in a square. */
    place( x: number, y: number, size: number ): string {
        return `translate(${x} ${y}) scale(${size / 24})`;
    }

    /** The text of a badge, its items and the "Defaults" that gives it, for a tooltip. */
    describe( b: PartytectureBadge ): string {
        const lines = [b.drawing.text, ...b.drawing.items.map( i => i.detail ? `- ${i.text} (${i.detail})` : `- ${i.text}` )];
        if( b.inheritedFrom ) lines.push( `From '${b.inheritedFrom}'` );
        return lines.join( '\n' );
    }

    cut( text: string, max: number ): string {
        return text.length > max ? text.substring( 0, max - 1 ) + '…' : text;
    }

    /** Selects something that is inside a node that a click selects too. */
    select( path: string, event: Event ): void {
        event.stopPropagation();
        this.selectPath.emit( path );
    }

    /** The (+) of an AppContext (a party) or of a party (a client). */
    add( to: OutputEmitterRef<string | undefined> | OutputEmitterRef<string>, target: string, event: Event ): void {
        event.stopPropagation();
        if( !this.busy() ) to.emit( target );
    }

    /** Starts to draw a connection from the handle of a party. */
    startConnection( p: PartytecturePartyBox, side: -1 | 1, event: PointerEvent ): void {
        const a = this.architecture();
        if( event.button !== 0 || !a || this.busy() ) return;
        event.stopPropagation();
        this.closeFrontier();
        // The moves are received outside the handle too.
        const handle = event.currentTarget as Element;
        handle.setPointerCapture?.( event.pointerId );
        const x = side === 1 ? p.x + p.width : p.x;
        const y = p.y + p.height - handleOffset;
        this.drawn.set( { from: p.path, startX: x, startY: y, x, y, targets: connectionTargets( a, p.path ) } );
    }

    moveConnection( event: PointerEvent ): void {
        const d = this.drawn();
        const l = this.layout();
        const svg = ( event.currentTarget as SVGElement ).ownerSVGElement;
        if( !d || !l || !svg ) return;
        const r = svg.getBoundingClientRect();
        const x = ( event.clientX - r.left ) / this.scale();
        const y = ( event.clientY - r.top ) / this.scale();
        const over = partyAt( l, x, y )?.path;
        this.drawn.set( { ...d, x, y, over: over && d.targets.has( over ) ? over : undefined } );
    }

    /** The drop: on a target it adds the connection, or the missing side of a one-sided one. Elsewhere it does nothing. */
    endConnection( event: PointerEvent ): void {
        this.moveConnection( event );
        const d = this.drawn();
        this.drawn.set( undefined );
        if( !d?.over || !this.editable() || this.busy() ) return;
        const oneSided = d.targets.get( d.over );
        if( oneSided ) this.repair.emit( oneSided );
        else this.connect.emit( { from: d.from, to: d.over } );
    }

    /** The path of the connection that is being drawn. */
    drawnLine( d: DrawnConnection ): string {
        return `M ${d.startX} ${d.startY} L ${d.x} ${d.y}`;
    }

    /** Escape: no more connection being drawn, or no more commands shown. */
    escape(): void {
        if( this.drawn() ) this.drawn.set( undefined );
        else this.closeFrontier();
    }

    /** The missing side of a one-sided connection is added. */
    addMissingSide( line: PartytectureLine, event: Event ): void {
        event.stopPropagation();
        if( !this.busy() ) this.repair.emit( line.paths[0] );
    }

    /** The contextual menu of something, or of the background without a path. In a deployment, there is none. */
    openMenu( event: MouseEvent, path?: string ): void {
        if( !this.editable() ) return;
        event.preventDefault();
        event.stopPropagation();
        this.closeFrontier();
        this.menu.emit( { event, path } );
    }

    /** The Delete key removes the highlighted connection, party outside the solution or client, never an App. */
    removeSelected( event: Event ): void {
        const path = this.drawnPath();
        const l = this.layout();
        if( !path || !l || !this.editable() || this.busy() ) return;
        if( !l.clients.some( c => c.path === path ) && !l.lines.some( e => e.paths.includes( path ) ) ) return;
        event.preventDefault();
        this.remove.emit( path );
    }

    /** Selects the frontier whose commands are shown. */
    selectFrontier( owner: PartytectureFrontierOwner ): void {
        this.closeFrontier();
        this.selectPath.emit( owner.frontier.path );
    }

    /** An arrow that enters a node: from the side of a line, or from below for a client of the center column. */
    arrow( e: PartytectureLineEnd ): string {
        return `M ${e.x} ${e.y} l ${e.side * 9} -4.5 v 9 z`;
    }

    arrowUp( e: PartytectureLineEnd ): string {
        return `M ${e.x} ${e.y} l -4.5 9 h 9 z`;
    }

    /** Shows the commands of a frontier over the drawing, near the click. */
    async openFrontierAsync( owner: PartytectureFrontierOwner, event: MouseEvent, host: HTMLElement ): Promise<void> {
        event.stopPropagation();
        const request = ++this.#commandsRequest;
        const r = host.getBoundingClientRect();
        const left = Math.max( 0, Math.min( event.clientX - r.left + 12, r.width - popoverWidth - 8 ) );
        this.opened.set( { owner, left } );
        const c = new GetAppCommandsQCommand();
        c.appPath = owner.appPath;
        c.deployment = this.deployment();
        try {
            const commands = await this.#cris.sendOrThrowAsync( c ) as AppCommands;
            if( request === this.#commandsRequest && this.opened() ) this.opened.set( { owner, left, packages: commandsByPackage( commands, owner ) } );
        } catch( e ) {
            if( request === this.#commandsRequest ) this.error.set( String( e ) );
        }
    }

    closeFrontier(): void {
        ++this.#commandsRequest;
        this.opened.set( undefined );
    }
}
