// A byte preference and a binary document per name. Each API can fail
// independently, e.g. on an opaque origin or when storage is disabled.
export async function openStore(name, bytes, status) {
  const key = 'zero:' + name;
  let preference = 0, db, revision = 0;
  try {
    const saved = Number(localStorage.getItem(key));
    if (Number.isInteger(saved) && saved >= 0 && saved <= 255) preference = saved;
  } catch {}

  function setPreference(value) {
    try { localStorage.setItem(key, value); } catch {}
  }

  // Resolve on commit, not request success. put() takes a structured clone
  // before returning, so the next frame can safely change the document.
  function transaction(write) {
    return new Promise((resolve, reject) => {
      const tx = db.transaction('documents', write ? 'readwrite' : 'readonly');
      const store = tx.objectStore('documents');
      const request = write ? store.put(bytes.slice(), name) : store.get(name);
      tx.oncomplete = () => resolve(request.result);
      tx.onabort = () => reject(tx.error);
    });
  }

  if (bytes.length) {
    try {
      db = await new Promise((resolve, reject) => {
        const request = indexedDB.open('zero-canvas', 1);
        request.onupgradeneeded = () => request.result.createObjectStore('documents');
        request.onerror = request.onblocked = () => {
          request.onsuccess = () => request.result.close();
          reject();
        };
        request.onsuccess = () => resolve(request.result);
      });
      db.onversionchange = () => db.close();
      const saved = await transaction(false);
      if (saved instanceof Uint8Array && saved.length === bytes.length) {
        bytes.set(saved);
        status('Restored');
      } else status('Ready');
    } catch {
      db?.close();
      db = null;
      status('Session only');
    }
  }

  async function save() {
    if (!db) return;
    const id = ++revision;
    status('Saving…');
    try {
      await transaction(true);
      if (id === revision) status('Saved');
    } catch {
      if (id === revision) status('Save failed');
    }
  }
  return { preference, setPreference, save };
}
