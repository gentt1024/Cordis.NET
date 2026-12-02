// The upstream web build externalizes the Node filesystem resolver. Browser boot
// supplies loader.internal before importing entries, so no Node methods are needed.
export default {}
