const idPattern = /^[a-f0-9]{32}$/i;
function makeRequest(characterId, conversationId, text) {
  const body = text.trim();
  if (!/^[a-z0-9][a-z0-9-]{0,63}$/.test(characterId) || !idPattern.test(conversationId) || !body || body.length > 4000)
    throw new Error('请选择对话并输入 1–4000 字。');
  return { Version: 1, Id: crypto.randomUUID().replaceAll('-', ''), CharacterId: characterId, ConversationId: conversationId, Text: body, CreatedUtc: new Date().toISOString() };
}

async function writeRequest(directory, request) {
  const folder = await directory.getDirectoryHandle('web-outbox', { create: true });
  const file = await folder.getFileHandle(`${request.Id}.json`, { create: true });
  const stream = await file.createWritable();
  try {
    await stream.write(JSON.stringify(request));
    await stream.close();
  } catch (error) {
    try { await stream.abort(); } catch { /* original error remains */ }
    throw error;
  }
  return request.Id;
}

export function queueMessage(directory, characterId, conversationId, text) {
  return writeRequest(directory, makeRequest(characterId, conversationId, text));
}

export function makeCompletedRequest(characterId, conversationId, text) {
  return { ...makeRequest(characterId, conversationId, text), Version: 2 };
}

export function validCompleted(request) {
  return request?.Version === 2 && idPattern.test(request.Id) && typeof request.Text === 'string' && request.Text.trim() && request.Text.length <= 4000 &&
    typeof request.Assistant === 'string' && request.Assistant.trim() && request.Assistant.length <= 16000 &&
    typeof request.CreatedUtc === 'string' && typeof request.RepliedUtc === 'string' && Number.isFinite(Date.parse(request.CreatedUtc)) &&
    Number.isFinite(Date.parse(request.RepliedUtc)) && Date.parse(request.RepliedUtc) >= Date.parse(request.CreatedUtc);
}

export function queueCompleted(directory, request) {
  if (!validCompleted(request)) throw new Error('网页回复内容无效。');
  return writeRequest(directory, request);
}

export function completedTurn(request) {
  return { Id: request.Id, User: request.Text, Assistant: request.Assistant, UserTimeUtc: request.CreatedUtc, TimeUtc: request.RepliedUtc, PendingWeb: true };
}

export async function includeCompleted(directory, snapshot) {
  let folder;
  try { folder = await directory.getDirectoryHandle('web-outbox'); }
  catch (error) { if (error.name === 'NotFoundError') return snapshot; throw error; }
  const conversations = new Map(snapshot.conversations.map(item => [item.id, item]));
  const existing = new Set(snapshot.conversations.flatMap(item => [...item.turns.map(turn => turn.Id), ...(item.deleted ?? [])]));
  const pending = new Map();
  for await (const handle of folder.values()) {
    const id = handle.name.replace(/\.json$/, '');
    if (handle.kind !== 'file' || !handle.name.endsWith('.json') || !idPattern.test(id) || existing.has(id)) continue;
    let file;
    try { file = await handle.getFile(); }
    catch (error) { if (error.name === 'NotFoundError') continue; throw error; }
    if (file.size > 128 * 1024) continue;
    let request;
    try { request = JSON.parse(await file.text()); } catch { continue; }
    if (!validCompleted(request) || request.Id !== id || request.CharacterId !== snapshot.characterId) continue;
    const item = conversations.get(request.ConversationId);
    if (item) {
      if (!pending.has(item.id)) pending.set(item.id, []);
      pending.get(item.id).push(completedTurn(request));
      existing.add(id);
    }
  }
  for (const [id, turns] of pending) {
    turns.sort((a, b) => Date.parse(a.TimeUtc) - Date.parse(b.TimeUtc) || a.Id.localeCompare(b.Id));
    conversations.get(id).turns.push(...turns);
  }
  return snapshot;
}
