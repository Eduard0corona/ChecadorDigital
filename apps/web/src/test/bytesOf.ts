/**
 * The bytes of a Blob in the tests. The Blob that `Response.blob()` gives depends on Node: Node 22 builds it with the Blob of Node, Node 24 (CI, `.nvmrc`)
 * with the global Blob, which jsdom replaces with its own, without `arrayBuffer()`. A `FileReader` of jsdom reads the second.
 */
export async function bytesOf(blob: Blob): Promise<number[]> {
  if ('arrayBuffer' in blob) {
    return [...new Uint8Array(await blob.arrayBuffer())];
  }
  const buffer = await new Promise<ArrayBuffer>((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => {
      resolve(reader.result as ArrayBuffer);
    };
    reader.onerror = () => {
      reject(reader.error ?? new Error('The Blob could not be read.'));
    };
    reader.readAsArrayBuffer(blob);
  });
  return [...new Uint8Array(buffer)];
}
