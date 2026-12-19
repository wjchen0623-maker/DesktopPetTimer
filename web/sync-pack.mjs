export const syncFileName = 'sparxie-chat-sync.zip';

const jsonLimit = 64 * 1024 * 1024;
const imageLimit = 2 * 1024 * 1024;
const u32max = 0xffffffff;
const idPattern = /^[0-9a-f]{32}$/;
const checksumPattern = /^[0-9a-f]{64}$/;
const utf8 = new TextDecoder('utf-8', { fatal: true });
const u16 = (view, at) => view.getUint16(at, true);
const u32 = (view, at) => view.getUint32(at, true);
const viewOf = (bytes) => new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);

function requirePack(condition, message = '同步包内容不完整或格式有误。') {
  if (!condition) throw new Error(message);
}

function u64(view, at) {
  const value = view.getBigUint64(at, true);
  requirePack(value <= BigInt(Number.MAX_SAFE_INTEGER));
  return Number(value);
}

async function readAt(file, offset, length) {
  requirePack(Number.isSafeInteger(offset) && Number.isSafeInteger(length) && offset >= 0 && length >= 0 &&
    offset <= file.size - length);
  const bytes = new Uint8Array(await file.slice(offset, offset + length).arrayBuffer());
  requirePack(bytes.length === length);
  return bytes;
}

async function locateDirectory(file) {
  const start = Math.max(0, file.size - 65557);
  const tail = viewOf(await readAt(file, start, file.size - start));
  for (let at = tail.byteLength - 22; at >= 0; at--) {
    if (u32(tail, at) !== 0x06054b50 || at + 22 + u16(tail, at + 20) !== tail.byteLength) continue;
    requirePack(u16(tail, at + 4) === 0 && u16(tail, at + 6) === 0);
    const count = u16(tail, at + 10);
    const size = u32(tail, at + 12);
    const offset = u32(tail, at + 16);
    if (count !== 0xffff && size !== u32max && offset !== u32max) {
      requirePack(count === u16(tail, at + 8));
      return { count, size, offset, boundary: start + at };
    }
    const locator = viewOf(await readAt(file, start + at - 20, 20));
    requirePack(u32(locator, 0) === 0x07064b50 && u32(locator, 4) === 0 && u32(locator, 16) === 1);
    const boundary = u64(locator, 8);
    const zip64 = viewOf(await readAt(file, boundary, 56));
    requirePack(u32(zip64, 0) === 0x06064b50 && u32(zip64, 16) === 0 && u32(zip64, 20) === 0 &&
      u64(zip64, 24) === u64(zip64, 32));
    return { count: u64(zip64, 32), size: u64(zip64, 40), offset: u64(zip64, 48), boundary };
  }
  throw new Error('未找到 ZIP 目录。请选择桌宠生成的同步包。');
}

function zip64Values(view, start, end, entry) {
  if (entry.size !== u32max && entry.compressed !== u32max && entry.offset !== u32max) return;
  for (let at = start; at + 4 <= end;) {
    const kind = u16(view, at);
    const next = at + 4 + u16(view, at + 2);
    requirePack(next <= end);
    if (kind === 1) {
      let valueAt = at + 4;
      for (const field of ['size', 'compressed', 'offset']) {
        if (entry[field] === u32max) {
          requirePack(valueAt + 8 <= next);
          entry[field] = u64(view, valueAt);
          valueAt += 8;
        }
      }
      return;
    }
    at = next;
  }
  throw new Error('同步包缺少 ZIP64 文件位置。');
}

async function openZip(file) {
  const { count, size, offset, boundary } = await locateDirectory(file);
  requirePack(count > 0 && count <= Math.floor(size / 46) && size <= jsonLimit && offset <= boundary - size);
  const bytes = await readAt(file, offset, size);
  const directory = viewOf(bytes);
  const entries = new Map();
  let at = 0;
  for (let index = 0; index < count; index++) {
    requirePack(at + 46 <= size && u32(directory, at) === 0x02014b50 && u16(directory, at + 34) === 0);
    const nameAt = at + 46;
    const extraAt = nameAt + u16(directory, at + 28);
    const commentAt = extraAt + u16(directory, at + 30);
    const next = commentAt + u16(directory, at + 32);
    requirePack(next <= size);
    const name = utf8.decode(bytes.subarray(nameAt, extraAt));
    const entry = { flags: u16(directory, at + 8), method: u16(directory, at + 10), compressed: u32(directory, at + 20),
      size: u32(directory, at + 24), offset: u32(directory, at + 42) };
    zip64Values(directory, extraAt, commentAt, entry);
    requirePack(!entries.has(name) && (entry.flags & 0x2041) === 0 && (entry.method === 0 || entry.method === 8) &&
      entry.offset <= offset - 30);
    entries.set(name, entry);
    at = next;
  }
  requirePack(at === size);
  return { entries, boundary: offset };
}

async function readEntry(file, zip, name, maximum, checksum) {
  const entry = zip.entries.get(name);
  requirePack(entry && entry.size > 0 && entry.size <= maximum);
  const header = viewOf(await readAt(file, entry.offset, 30));
  requirePack(u32(header, 0) === 0x04034b50 && u16(header, 6) === entry.flags && u16(header, 8) === entry.method);
  const nameLength = u16(header, 26);
  const start = entry.offset + 30 + nameLength + u16(header, 28);
  requirePack(start <= zip.boundary - entry.compressed &&
    utf8.decode(await readAt(file, entry.offset + 30, nameLength)) === name);
  let bytes;
  if (entry.method === 0) {
    requirePack(entry.compressed === entry.size);
    bytes = await readAt(file, start, entry.size);
  } else {
    requirePack(typeof DecompressionStream === 'function', '此浏览器无法解压桌宠同步包，请使用当前版本的 Chrome 或 Edge。');
    let inflater;
    try { inflater = new DecompressionStream('deflate-raw'); }
    catch { throw new Error('此浏览器无法解压桌宠同步包，请使用当前版本的 Chrome 或 Edge。'); }
    const reader = file.slice(start, start + entry.compressed).stream().pipeThrough(inflater).getReader();
    bytes = new Uint8Array(entry.size);
    let written = 0;
    try {
      for (;;) {
        const { done, value } = await reader.read();
        if (done) break;
        requirePack(value.length <= bytes.length - written);
        bytes.set(value, written);
        written += value.length;
      }
      requirePack(written === bytes.length);
    } finally {
      await reader.cancel().catch(() => {});
      reader.releaseLock();
    }
  }
  if (checksum) {
    requirePack(globalThis.crypto?.subtle, '请通过本机预览地址打开网页，以便校验同步包。');
    const hash = new Uint8Array(await crypto.subtle.digest('SHA-256', bytes));
    const hex = [...hash].map((byte) => byte.toString(16).padStart(2, '0')).join('');
    requirePack(hex === checksum, '同步包中的文件校验未通过。请让桌宠重新同步后再试。');
  }
  return bytes;
}

const decodeJson = (bytes) => JSON.parse(utf8.decode(bytes));
const pngHeader = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82];

function makeConversation(item, id) {
  requirePack(item?.Id === id && typeof item.Title === 'string' && item.Title.trim() && item.Title.length <= 60 &&
    Array.isArray(item.Turns) && item.Sync?.Title === item.Title && Array.isArray(item.Sync?.DeletedTurnIds) &&
    item.Sync.DeletedTurnIds.every((turnId) => typeof turnId === 'string' && idPattern.test(turnId)));
  const deleted = new Set(item.Sync.DeletedTurnIds);
  const used = new Set();
  const turns = [];
  for (const turn of item.Turns) {
    requirePack(turn && typeof turn.Id === 'string' && idPattern.test(turn.Id) && !used.has(turn.Id) &&
      typeof turn.User === 'string' && typeof turn.Assistant === 'string' &&
      (turn.ConflictedFromId == null || (typeof turn.ConflictedFromId === 'string' && idPattern.test(turn.ConflictedFromId))));
    used.add(turn.Id);
    if (!deleted.has(turn.Id) && !deleted.has(turn.ConflictedFromId)) turns.push(turn);
  }
  return { id, title: item.Title, turns, deleted: [...deleted] };
}

export function roleSyncFileName(roleId) {
  requirePack(typeof roleId === 'string' && /^[a-z0-9][a-z0-9-]{0,63}$/.test(roleId));
  return roleId === 'sparxie' ? syncFileName : `sparxie-chat-sync-${roleId}.zip`;
}

export async function listSyncRoles(directory) {
  const roles = [];
  for await (const entry of directory.values()) {
    if (entry.kind !== 'file') continue;
    if (entry.name === syncFileName) roles.push('sparxie');
    else {
      const match = /^sparxie-chat-sync-([a-z0-9][a-z0-9-]{0,63})\.zip$/.exec(entry.name);
      if (match) roles.push(match[1]);
    }
  }
  return [...new Set(roles)].sort();
}

export async function readSyncFolder(directory, roleId = 'sparxie') {
  const handle = await directory.getFileHandle(roleSyncFileName(roleId));
  const snapshot = await readSyncPack(await handle.getFile());
  requirePack(snapshot.characterId === roleId, '同步包角色与文件名不匹配。');
  return snapshot;
}

export async function readSyncPack(file) {
  const zip = await openZip(file);
  const manifest = decodeJson(await readEntry(file, zip, 'manifest.json', jsonLimit));
  const characterId = manifest?.CharacterId ?? 'sparxie';
  requirePack(typeof characterId === 'string' && /^[a-z0-9][a-z0-9-]{0,63}$/.test(characterId) &&
    manifest?.Format === (characterId === 'sparxie' ? 'sparxie.chat-sync' : 'desktoppet.chat-sync'), '请选择桌宠「同步到文件夹」生成的同步包。');
  requirePack(manifest.Version === 1, '此版本的网页暂不能读取该同步包版本。');
  requirePack(Array.isArray(manifest.Conversations) && Array.isArray(manifest.Attachments) &&
    1 + manifest.Conversations.length + manifest.Attachments.length === zip.entries.size);

  const used = new Set(['manifest.json']);
  function pathFor(entry, directory, extension) {
    requirePack(entry && typeof entry.Id === 'string' && idPattern.test(entry.Id) &&
      typeof entry.Sha256 === 'string' && checksumPattern.test(entry.Sha256));
    const path = `${directory}/${entry.Id}.${extension}`;
    requirePack(!used.has(path));
    used.add(path);
    return path;
  }

  const conversations = [];
  for (const entry of manifest.Conversations) {
    const path = pathFor(entry, 'conversations', 'json');
    const data = decodeJson(await readEntry(file, zip, path, jsonLimit, entry.Sha256));
    conversations.push(makeConversation(data, entry.Id));
  }
  const attachments = new Map();
  for (const entry of manifest.Attachments) {
    const path = pathFor(entry, 'stickers', 'png');
    requirePack(typeof entry.Name === 'string' && entry.Name.trim() && entry.Name.length <= 24 &&
      typeof entry.Meaning === 'string' && entry.Meaning.trim() && entry.Meaning.length <= 120);
    const bytes = await readEntry(file, zip, path, imageLimit, entry.Sha256);
    requirePack(bytes.length >= 33 && pngHeader.every((byte, index) => bytes[index] === byte));
    const view = viewOf(bytes);
    const width = view.getUint32(16), height = view.getUint32(20);
    requirePack(width > 0 && width <= 256 && height > 0 && height <= 256);
    attachments.set(entry.Id, { name: entry.Name, blob: new Blob([bytes], { type: 'image/png' }) });
  }
  return { characterId, conversations, attachments, savedAt: manifest.CreatedUtc };
}
