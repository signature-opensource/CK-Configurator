/** What a mark predicate receives: a folder, its name and its files that match the marker patterns. */
export interface MarkedFolderInfo {
    readonly path: string;
    readonly name: string;
    readonly matches: ReadonlyArray<string>;
}

/** What decides the mark of a folder of the browser. */
export type FolderMarkPredicate = ( f: MarkedFolderInfo ) => boolean;

/** The default mark: a file of the folder matches a marker pattern. */
export const markedWhenMatched: FolderMarkPredicate = f => f.matches.length > 0;
