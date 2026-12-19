import { readSyncFolder, readSyncPack, syncFileName, listSyncRoles } from './sync-pack.mjs';
import { loadRememberedFolder, saveRememberedFolder } from './folder-connection.mjs';
import { queueMessage, makeCompletedRequest, queueCompleted, completedTurn, includeCompleted } from './web-outbox.mjs';

const $ = (id) => document.getElementById(id);
const ui = {
  folder: $('choose-folder'), open: $('choose-file'), file: $('pack-file'), refresh: $('refresh'), disconnect: $('disconnect-folder'), role: $('role-select'), roleName: $('role-name'),
  status: $('status'), source: $('source'),
  search: $('search'), count: $('count'), list: $('conversations'), listEmpty: $('list-empty'), intro: $('intro'), introTitle: $('empty-title'),
  guide: $('guide'), conversation: $('conversation'), title: $('conversation-title'), turnCount: $('turn-count'), transcript: $('transcript'),
  earlier: $('load-earlier'), messages: $('message-list'), composer: $('web-composer'), webMessage: $('web-message'), webSend: $('web-send'),
  modelUrl: $('web-model-url'), modelName: $('web-model-name'), modelKey: $('web-model-key'), modelPersona: $('web-model-persona'),
  webDirect: $('web-direct'), webDiscard: $('web-discard')
};
const chunkSize = 100;
const canChooseFolder = typeof window.showDirectoryPicker === 'function';
const readOnly = { mode: 'read' };
const state = {
  folder: null, needsFolderAccess: false, snapshot: null, snapshotFromFolder: false,
  activeId: null, visibleTurns: chunkSize, busy: false, imageUrls: new Map(), unsaved: null
};
const dateFormat = new Intl.DateTimeFormat('zh-CN', { year: 'numeric', month: 'short', day: 'numeric' });
const clockFormat = new Intl.DateTimeFormat('zh-CN', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' });
const stampFormat = new Intl.DateTimeFormat('zh-CN', { dateStyle: 'short', timeStyle: 'short' });
const builtIn = new Map([['happy', '开心'], ['grumpy', '气呼呼'], ['uneasy', '有点不安'], ['hello', '打招呼']]);
const roleNames = new Map([['sparxie', '火花'], ['sparkle', '花火'], ['firefly', '流萤'], ['archivist', '青栞'], ['keqing', '刻晴'], ['shigurekira', '时雨绮罗']]);
const roleName = (id) => roleNames.get(id) ?? id ?? '桌宠';
let folderSelection = 0;

function element(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

function asDate(value) {
  if (typeof value !== 'string' || !value) return null;
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? null : date;
}

function feedback(message, error = false) {
  ui.status.textContent = message;
  ui.status.dataset.error = String(error);
}

function updateButtons() {
  ui.folder.disabled = state.busy || !canChooseFolder;
  ui.open.disabled = state.busy;
  ui.refresh.disabled = state.busy || !state.folder;
  ui.refresh.textContent = state.needsFolderAccess ? '重新授权读取' : '刷新记录';
  ui.disconnect.hidden = !state.folder;
  ui.disconnect.disabled = state.busy;
  ui.role.disabled = state.busy;
  ui.webSend.disabled = state.busy || Boolean(state.unsaved);
  ui.webDirect.disabled = state.busy;
  ui.webMessage.disabled = state.busy;
  ui.webDirect.textContent = state.unsaved ? '重试保存网页回复' : '网页直接回复';
  ui.webDiscard.hidden = !state.unsaved;
  ui.webDiscard.disabled = state.busy;
}

function setBusy(busy) {
  state.busy = busy;
  ui.list.setAttribute('aria-busy', String(busy));
  updateButtons();
}

function select(id) {
  if (state.busy) return;
  const previous = ui.list.querySelector('[aria-current="true"]');
  previous?.removeAttribute('aria-current');
  const current = [...ui.list.querySelectorAll('button')].find((button) => button.dataset.conversation === id);
  current?.setAttribute('aria-current', 'true');
  state.activeId = id;
  state.visibleTurns = chunkSize;
  renderTranscript('bottom');
  if (window.matchMedia('(max-width: 700px)').matches) ui.title.focus();
}

function renderList() {
  const all = state.snapshot?.conversations ?? [];
  const query = ui.search.value.trim().toLocaleLowerCase();
  const filtered = all.filter((item) => item.title.toLocaleLowerCase().includes(query));
  ui.search.disabled = all.length === 0;
  ui.count.textContent = String(all.length);
  ui.list.replaceChildren();
  ui.listEmpty.hidden = filtered.length > 0;
  ui.listEmpty.textContent = !state.snapshot ? '连接后显示桌宠的对话' : all.length ? '没有匹配的对话' : '同步包中还没有对话';
  for (const item of filtered) {
    const row = element('li');
    const button = element('button');
    button.type = 'button';
    button.dataset.conversation = item.id;
    if (item.id === state.activeId) button.setAttribute('aria-current', 'true');
    const last = item.turns[item.turns.length - 1];
    const date = asDate(last?.TimeUtc) ?? asDate(last?.UserTimeUtc);
    button.append(element('span', 'list-title', item.title), element('span', 'list-meta',
      `${item.turns.length} 条记录${date ? ' · ' + dateFormat.format(date) : ''}`));
    button.addEventListener('click', () => select(item.id));
    row.append(button);
    ui.list.append(row);
  }
}

function makeSticker(id) {
  if (typeof id !== 'string' || !id) return null;
  const attachment = state.snapshot.attachments.get(id);
  let label;
  let path;
  if (attachment) {
    label = attachment.name;
    if (!state.imageUrls.has(id)) state.imageUrls.set(id, URL.createObjectURL(attachment.blob));
    path = state.imageUrls.get(id);
  } else if (builtIn.has(id)) {
    label = builtIn.get(id);
    if (state.snapshot.characterId !== 'sparxie') return element('p', 'metadata', `表情 · ${label}`);
    path = `./assets/${id}.png`;
  } else {
    return element('p', 'metadata', '表情图片不可用');
  }
  const image = element('img');
  image.alt = label;
  image.width = 88;
  image.height = 88;
  image.loading = 'lazy';
  image.addEventListener('error', () => image.replaceWith(element('p', 'metadata', `${label} · 图片不可用`)), { once: true });
  image.src = path;
  return image;
}

function appendMessage(parent, { speaker, text, sticker, date, me = false }) {
  if (!text && !sticker) return;
  const record = element('section', me ? 'message me' : 'message');
  const heading = element('div', 'message-heading');
  heading.append(element('strong', '', speaker));
  if (date) {
    const time = element('time', '', clockFormat.format(date));
    time.dateTime = date.toISOString();
    heading.append(time);
  }
  const content = element('div', 'message-content');
  if (text) content.append(element('p', '', text));
  const image = makeSticker(sticker);
  if (image) content.append(image);
  record.append(heading, content);
  parent.append(record);
}

function renderTranscript(scroll = 'keep') {
  const item = state.snapshot?.conversations.find(({ id }) => id === state.activeId);
  ui.intro.hidden = Boolean(item);
  ui.conversation.hidden = !item;
  ui.composer.hidden = !item || !state.folder || !state.snapshotFromFolder;
  if (!item) {
    ui.guide.hidden = Boolean(state.snapshot);
    ui.introTitle.textContent = state.snapshot ? '同步包中还没有对话' : '在网页里查看桌宠的聊天记录';
    return;
  }

  const previousTop = ui.transcript.scrollTop;
  const previousHeight = ui.transcript.scrollHeight;
  const followedLatest = previousHeight - ui.transcript.clientHeight - previousTop <= 8;
  ui.title.textContent = item.title;
  ui.turnCount.textContent = `${item.turns.length} 条记录`;
  ui.messages.replaceChildren();
  ui.earlier.hidden = item.turns.length <= state.visibleTurns;
  if (!item.turns.length) ui.messages.append(element('p', 'metadata', '这个对话还没有已完成的消息。'));
  let day = '';
  for (const turn of item.turns.slice(-state.visibleTurns)) {
    const sent = asDate(turn.UserTimeUtc);
    const replied = asDate(turn.TimeUtc);
    const date = (turn.IsOpening ? replied : sent) ?? replied;
    const label = date ? dateFormat.format(date) : '时间未记录';
    if (label !== day) ui.messages.append(element('div', 'day', label));
    day = label;
    const article = element('article', 'turn');
    if (turn.ConflictedFromId) article.append(element('p', 'conflict', '同步冲突副本'));
    if (turn.PendingWeb) article.append(element('p', 'metadata', '网页回复 · 等待桌宠合并'));
    if (!turn.IsOpening) appendMessage(article, { speaker: '我', text: turn.User, sticker: turn.UserStickerId, date: sent, me: true });
    const name = roleName(state.snapshot.characterId);
    appendMessage(article, { speaker: turn.IsOpening ? `${name} · 主动搭话` : name, text: turn.Assistant, sticker: turn.AssistantStickerId, date: replied });
    ui.messages.append(article);
  }
  if (scroll === 'bottom' || (scroll === 'keep' && followedLatest)) ui.transcript.scrollTop = ui.transcript.scrollHeight;
  else if (scroll === 'earlier') ui.transcript.scrollTop = previousTop + ui.transcript.scrollHeight - previousHeight;
  else ui.transcript.scrollTop = previousTop;
}

function releaseStickerImages() {
  for (const url of state.imageUrls.values()) URL.revokeObjectURL(url);
  state.imageUrls.clear();
}

function clearSnapshot() {
  releaseStickerImages();
  state.snapshot = null;
  ui.roleName.textContent = '桌宠';
  state.snapshotFromFolder = false;
  state.activeId = null;
  state.visibleTurns = chunkSize;
  ui.search.value = '';
  ui.source.hidden = true;
  ui.source.textContent = '';
  ui.title.textContent = '';
  ui.turnCount.textContent = '';
  ui.messages.replaceChildren();
  renderList();
  renderTranscript();
}

function showSnapshot(snapshot, sourceName, fromFolder = false) {
  releaseStickerImages();
  if (state.snapshot?.characterId !== snapshot.characterId) state.activeId = null;
  state.snapshot = snapshot;
  ui.roleName.textContent = roleName(snapshot.characterId);
  state.snapshotFromFolder = fromFolder;
  const wasSelected = snapshot.conversations.some((item) => item.id === state.activeId);
  if (!wasSelected) {
    state.activeId = snapshot.conversations[0]?.id ?? null;
    state.visibleTurns = chunkSize;
  }
  renderList();
  renderTranscript(wasSelected ? 'keep' : 'bottom');
  const created = asDate(snapshot.savedAt);
  ui.source.hidden = false;
  ui.source.textContent = `${sourceName}${created ? ' · 桌宠生成于 ' + stampFormat.format(created) : ''}`;
  feedback(`已读取 ${snapshot.conversations.length} 个对话`);
}

function readError(error) {
  let message;
  if (error.name === 'NotFoundError') message = `文件夹里还没有 ${syncFileName}。请先在桌宠同步到这个文件夹。`;
  else if (error.name === 'NotAllowedError' || error.name === 'SecurityError') message = '浏览器暂时无法读取该文件夹。请重新连接，或手动打开同步 ZIP。';
  else if (error.name === 'SyntaxError' || error.name === 'TypeError' || error.name === 'RangeError') message = '同步包格式无法读取。请检查文件或让桌宠重新生成。';
  else message = error.message || '同步包暂时无法读取。';
  feedback(state.snapshot ? `${message}仍显示上次读取成功的记录。` : message, true);
}

async function refreshFolder({ askForAccess = false, remember = false } = {}) {
  const folder = state.folder;
  if (!folder || state.busy) return;
  setBusy(true);
  feedback('正在检查同步文件夹…');
  let saved = true;
  try {
    if (remember) {
      try { await saveRememberedFolder(folder); }
      catch { saved = false; }
    }
    const permission = askForAccess ? await folder.requestPermission(readOnly) : await folder.queryPermission(readOnly);
    state.needsFolderAccess = permission !== 'granted';
    if (state.needsFolderAccess) {
      feedback(`点击「重新授权读取」，允许浏览器读取「${folder.name}」。也可以重新选择文件夹。`);
      return;
    }
    feedback('正在读取桌宠同步包…');
    const roles = await listSyncRoles(folder);
    if (!roles.length) throw new Error('文件夹里还没有任何角色的聊天同步包。');
    const previous = ui.role.value;
    ui.role.replaceChildren(...roles.map(id => { const option = element('option', '', roleName(id)); option.value = id; return option; }));
    ui.role.value = roles.includes(previous) ? previous : roles.includes('sparxie') ? 'sparxie' : roles[0];
    ui.role.hidden = false;
    const snapshot = await readSyncFolder(folder, ui.role.value);
    showSnapshot(await includeCompleted(folder, snapshot), folder.name, true);
  } catch (error) {
    if (error.name === 'NotAllowedError' || error.name === 'SecurityError') state.needsFolderAccess = true;
    readError(error);
  } finally {
    if (!saved) feedback(`${ui.status.textContent} 下次打开网页时需要重新选择文件夹。`, ui.status.dataset.error === 'true');
    setBusy(false);
  }
}

async function restoreFolder() {
  const selection = folderSelection;
  try {
    const folder = await loadRememberedFolder();
    if (selection !== folderSelection || folder?.kind !== 'directory') return;
    state.folder = folder;
    await refreshFolder();
  } catch {
    if (selection === folderSelection) feedback('暂时无法恢复已保存的连接，可以重新选择同步文件夹。');
  }
}

ui.folder.addEventListener('click', async () => {
  const selection = ++folderSelection;
  feedback('请在浏览器弹窗中选中同步文件夹本身，并确认读取权限。也可以点「打开同步包」。');
  try {
    const folder = await window.showDirectoryPicker(readOnly);
    if (selection !== folderSelection) return;
    state.folder = folder;
    state.needsFolderAccess = false;
    await refreshFolder({ remember: true });
  } catch (error) {
    if (selection !== folderSelection) return;
    if (error.name === 'AbortError') feedback('这次没有连接到文件夹。可以重新选择，或点「打开同步包」直接选 ZIP。');
    else readError(error);
  }
});
ui.disconnect.addEventListener('click', async () => {
  folderSelection++;
  setBusy(true);
  state.folder = null;
  ui.role.hidden = true;
  state.needsFolderAccess = false;
  if (state.snapshotFromFolder) clearSnapshot();
  try {
    await saveRememberedFolder(null);
    feedback('已断开同步文件夹。');
  } catch {
    feedback('当前页面已断开，清除本站点数据可以移除浏览器保存的连接。', true);
  } finally {
    setBusy(false);
    ui.folder.focus();
  }
});
ui.open.addEventListener('click', () => ui.file.click());
ui.file.addEventListener('change', async () => {
  const file = ui.file.files[0];
  ui.file.value = '';
  if (!file || state.busy) return;
  folderSelection++;
  setBusy(true);
  feedback('正在校验同步包…');
  try {
    showSnapshot(await readSyncPack(file), file.name);
  } catch (error) { readError(error); }
  finally { setBusy(false); }
});
ui.refresh.addEventListener('click', () => {
  folderSelection++;
  refreshFolder({ askForAccess: true });
});
ui.role.addEventListener('change', () => refreshFolder());
ui.webSend.addEventListener('click', async () => {
  if (!state.folder || !state.snapshotFromFolder || !state.activeId || state.busy) return;
  const text = ui.webMessage.value.trim();
  if (!text) return;
  setBusy(true);
  try {
    if (await state.folder.requestPermission({ mode: 'readwrite' }) !== 'granted') throw new Error('提交消息需要该文件夹的写入授权。');
    await queueMessage(state.folder, state.snapshot.characterId, state.activeId, text);
    ui.webMessage.value = '';
    feedback('待发消息已写入文件夹。请在桌宠对应会话处理网页消息。');
  } catch (error) { feedback(error.message || '待发消息暂未保存。', true); }
  finally { setBusy(false); }
});

ui.webDirect.addEventListener('click', async () => {
  if (!state.folder || !state.snapshotFromFolder || !state.activeId || state.busy) return;
  const item = state.snapshot.conversations.find(({ id }) => id === state.activeId);
  const text = ui.webMessage.value.trim();
  if (!item || (!text && !state.unsaved)) return;
  setBusy(true);
  try {
    if (state.unsaved && (state.unsaved.folder !== state.folder || state.unsaved.request.ConversationId !== item.id || state.unsaved.request.CharacterId !== state.snapshot.characterId))
      throw new Error('请返回原文件夹及原会话保存这条回复，或选择舍弃未保存回复。');
    if (await state.folder.requestPermission({ mode: 'readwrite' }) !== 'granted') throw new Error('网页回复需要该文件夹的写入授权。');
    if (!state.unsaved) {
      const request = makeCompletedRequest(state.snapshot.characterId, item.id, text);
      const messages = [{ role: 'system', content: `你是桌宠${roleName(state.snapshot.characterId)}。自然、清楚地回应用户。${ui.modelPersona.value.trim()}` }];
      const history = [];
      let budget = 15000;
      // Independent browser requests cannot verify the desktop's public-memory grants.
      for (const turn of item.turns.filter(turn =>
          (turn.PublicMemoryKeys == null || Array.isArray(turn.PublicMemoryKeys) && turn.PublicMemoryKeys.length === 0) &&
          (turn.ProfileMemoryKeys == null || Array.isArray(turn.ProfileMemoryKeys) && turn.ProfileMemoryKeys.length === 0)).slice(-6).reverse()) {
        const user = turn.User.slice(-2000), assistant = turn.Assistant.slice(-2000);
        if (user.length + assistant.length > budget) break;
        if (assistant) history.unshift({ role: 'assistant', content: assistant });
        if (user) history.unshift({ role: 'user', content: user });
        budget -= user.length + assistant.length;
      }
      messages.push(...history, { role: 'user', content: text });
      feedback('网页模型正在回复…');
      const response = await fetch('/api/model-reply', { method: 'POST', headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ url: ui.modelUrl.value.trim(), model: ui.modelName.value, key: ui.modelKey.value, messages }) });
      const result = await response.json();
      if (!response.ok) throw new Error(result.error || '模型请求未完成。');
      request.Assistant = result.reply;
      request.RepliedUtc = new Date().toISOString();
      state.unsaved = { folder: state.folder, request };
    }
    const request = state.unsaved.request;
    await queueCompleted(state.folder, request);
    if (!item.turns.some(turn => turn.Id === request.Id)) item.turns.push(completedTurn(request));
    state.unsaved = null;
    if (ui.webMessage.value.trim() === request.Text) ui.webMessage.value = '';
    renderList(); renderTranscript('bottom');
    feedback('网页回复已保存，桌宠可在对应会话合并。');
  } catch (error) { feedback(state.unsaved ? `${error.message} 回复仍在当前页面，可以重试保存。` : error.message, true); }
  finally { setBusy(false); }
});
ui.webDiscard.addEventListener('click', () => {
  if (state.busy || !state.unsaved || !window.confirm('舍弃当前未成功保存的网页回复？')) return;
  state.unsaved = null;
  updateButtons();
  feedback('未保存的网页回复已舍弃。');
});
ui.search.addEventListener('input', renderList);
ui.earlier.addEventListener('click', () => {
  state.visibleTurns += chunkSize;
  renderTranscript('earlier');
});

updateButtons();
if (!canChooseFolder) {
  ui.folder.title = '此浏览器可通过「打开同步包」读取 ZIP。';
  feedback('此浏览器支持通过「打开同步包」读取记录');
} else restoreFolder();

window.addEventListener('pagehide', (event) => {
  if (event.persisted) return;
  releaseStickerImages();
});
