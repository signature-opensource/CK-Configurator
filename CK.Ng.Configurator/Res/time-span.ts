/** The ticks (100 ns, as the .NET TimeSpan) of a second, a minute, an hour and a day. */
const second = 10_000_000n;
const minute = 60n * second;
const hour = 60n * minute;
const day = 24n * hour;
/** TimeSpan.MaxValue. */
const maxTicks = 9_223_372_036_854_775_807n;

/** The units of the fields of a duration, with their ticks. */
export const timeSpanUnits = [{ name: 'Days', ticks: day }, { name: 'Hours', ticks: hour }, { name: 'Minutes', ticks: minute }, { name: 'Seconds', ticks: second }] as const;

/**
 * The ticks of the text of a .NET TimeSpan, read as TimeSpan.Parse reads it: "7" is 7 days and "24:00:00" is 24 days.
 * Undefined for an invalid or a negative one: the fields can't show it.
 */
export function parseTimeSpan( text: string ): bigint | undefined {
    const t = text.trim();
    if( /^\d{1,8}$/.test( t ) ) return checkedTicks( BigInt( t ) * day );
    const m = /^(?:(\d{1,8})[.:])??(\d{1,8}):(\d{1,2})(?::(\d{1,2})(?:\.(\d{1,7}))?)?$/.exec( t );
    if( !m ) return undefined;
    let [d, h, min, s] = [m[1], m[2], m[3], m[4]].map( x => BigInt( x ?? 0 ) );
    if( h > 23n && m[1] === undefined && m[4] !== undefined && m[5] === undefined ) {
        // Not hh:mm:ss: d:hh:mm.
        [d, h, min, s] = [h, min, s, 0n];
    }
    if( h > 23n || min > 59n || s > 59n ) return undefined;
    return checkedTicks( d * day + h * hour + min * minute + s * second + BigInt( ( m[5] ?? '' ).padEnd( 7, '0' ) ) );
}

/** The ticks, undefined when they are more than a TimeSpan can hold. */
export function checkedTicks( ticks: bigint ): bigint | undefined {
    return ticks <= maxTicks ? ticks : undefined;
}

/** The days, hours, minutes and seconds (with their decimals) of a duration. */
export function timeSpanParts( ticks: bigint ): [string, string, string, string] {
    const decimals = ( ticks % second ).toString().padStart( 7, '0' ).replace( /0+$/, '' );
    const seconds = ( ticks % minute / second ).toString();
    return [( ticks / day ).toString(), ( ticks % day / hour ).toString(), ( ticks % hour / minute ).toString(), decimals ? `${seconds}.${decimals}` : seconds];
}

/** The text of a duration in the configuration: "hh:mm:ss", "d.hh:mm:ss", with the decimals of the seconds if any. */
export function formatTimeSpan( ticks: bigint ): string {
    const [d, h, m, s] = timeSpanParts( ticks );
    const [seconds, decimals] = s.split( '.' );
    const time = [h, m, seconds].map( x => x.padStart( 2, '0' ) ).join( ':' ) + ( decimals ? '.' + decimals : '' );
    return d === '0' ? time : `${d}.${time}`;
}

/** The readable text of a duration ("1 d 12 h", "5 min", "0 s"): its parts that are not 0. */
export function describeTimeSpan( ticks: bigint, dayUnit = 'd' ): string {
    const names = [dayUnit, 'h', 'min', 's'];
    return timeSpanParts( ticks ).map( ( p, i ) => p === '0' ? '' : `${p} ${names[i]}` ).filter( p => p ).join( ' ' ) || '0 s';
}
