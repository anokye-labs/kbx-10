// Stands in for Node's path and fs/promises, which the Engine's file source imports and the app never calls.
const none = () => { throw new Error('There are no files here'); };
export { none as readFile, none as readdir, none as stat, none as resolve, none as basename, none as isAbsolute, none as join, none as relative };
export const sep = '/';
