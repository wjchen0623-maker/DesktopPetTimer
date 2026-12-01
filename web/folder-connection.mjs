const storeName = 'folder-connection';
const folderKey = 'sync-folder';

async function useFolderStore(mode, operation) {
  const database = await new Promise((resolve, reject) => {
    const request = indexedDB.open('sparxie-web-chat', 1);
    request.onupgradeneeded = () => request.result.createObjectStore(storeName);
    request.onerror = () => reject(request.error);
    request.onsuccess = () => resolve(request.result);
  });
  try {
    return await new Promise((resolve, reject) => {
      const transaction = database.transaction(storeName, mode);
      const request = operation(transaction.objectStore(storeName));
      transaction.oncomplete = () => resolve(request.result);
      transaction.onabort = () => reject(transaction.error ?? request.error);
    });
  } finally {
    database.close();
  }
}

export function loadRememberedFolder() {
  return useFolderStore('readonly', (store) => store.get(folderKey));
}

export function saveRememberedFolder(folder) {
  return useFolderStore('readwrite', (store) => folder ? store.put(folder, folderKey) : store.delete(folderKey));
}
