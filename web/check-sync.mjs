import assert from 'node:assert/strict';
import { copyFile, mkdtemp, readFile, rmdir, unlink } from 'node:fs/promises';
import { join } from 'node:path';
import { readSyncFolder, readSyncPack, syncFileName, roleSyncFileName, listSyncRoles } from './sync-pack.mjs';
import { queueMessage, queueCompleted, makeCompletedRequest, includeCompleted } from './web-outbox.mjs';

const directory = process.argv[2];
if (!directory) throw new Error('请指定 scripts/Test.ps1 -Checks ChatCheck -KeepArtifacts 输出的 Test artifacts 目录。');

async function readFixture(name) {
  const bytes = await readFile(fixturePath(name));
  return readSyncPack(new Blob([bytes]));
}

const fixturePath = (name) => join(directory, `web-sync-${name}.zip`);

const initial = await readFixture('initial');
const role = await readFixture('role');
assert.equal(role.characterId, 'test-imported');
assert.equal(initial.characterId, 'sparxie');
assert.equal(roleSyncFileName(role.characterId), 'sparxie-chat-sync-test-imported.zip');
assert.deepEqual(await listSyncRoles({ async *values() { yield { kind: 'file', name: syncFileName }; yield { kind: 'file', name: roleSyncFileName(role.characterId) }; } }), ['sparxie', 'test-imported']);
const first = initial.conversations.find(({ title }) => title === '双端实验');
assert.ok(first);
let payload;
const requestId = await queueMessage({ async getDirectoryHandle(name) {
  assert.equal(name, 'web-outbox');
  return { async getFileHandle(file) { assert.match(file, /^[0-9a-f]{32}\.json$/); return { async createWritable() { return { async write(value) { payload = JSON.parse(value); }, async close() {} }; } }; } };
} }, initial.characterId, first.id, '网页请求');
assert.equal(payload.Id, requestId);
assert.equal(payload.Text, '网页请求');
const complete = makeCompletedRequest(initial.characterId, first.id, '网页直接请求');
complete.Assistant = '网页直接回复';
complete.RepliedUtc = new Date().toISOString();
const entries = new Map();
const webFolder = { async getDirectoryHandle() { return {
  async getFileHandle(name) { return { async createWritable() { return { async write(value) { entries.set(name, value); }, async close() {} }; } }; },
  async *values() { for (const [name, content] of entries) yield { kind: 'file', name, async getFile() { return new Blob([content]); } }; }
}; } };
await queueCompleted(webFolder, complete);
const pending = await includeCompleted(webFolder, await readFixture('initial'));
assert.equal(pending.conversations.find(({ id }) => id === first.id).turns.at(-1).Assistant, '网页直接回复');
assert.equal(pending.conversations.find(({ id }) => id === first.id).turns.at(-1).PendingWeb, true);
await includeCompleted(webFolder, pending);
assert.equal(pending.conversations.find(({ id }) => id === first.id).turns.length, 2);
const deleted = await readFixture('initial');
deleted.conversations.find(({ id }) => id === first.id).deleted.push(complete.Id);
await includeCompleted(webFolder, deleted);
assert.equal(deleted.conversations.find(({ id }) => id === first.id).turns.length, 1);
assert.equal(first.turns.length, 1);
assert.equal(first.turns[0].User, '第一轮');
assert.equal(first.turns[0].Assistant, '开始');
assert.ok(Number.isFinite(Date.parse(initial.savedAt)));
const sticker = initial.attachments.get(first.turns[0].UserStickerId);
assert.equal(sticker.name, '同步表情');
assert.equal(sticker.blob.type, 'image/png');
assert.ok(sticker.blob.size > 33);

const updated = await readFixture('updated');
const latest = updated.conversations.find(({ id }) => id === first.id);
assert.equal(latest.title, '实验补充');
assert.deepEqual(latest.turns.map(({ User }) => User).sort(), ['乙端追加', '甲端追加', '第一轮'].sort());
assert.ok(latest.turns.some(({ Id }) => Id === first.turns[0].Id));

const conflict = await readFixture('conflict');
const variants = conflict.conversations.find(({ id }) => id === first.id).turns.filter(({ User }) => User === '甲端追加');
assert.deepEqual(variants.map(({ Assistant }) => Assistant).sort(), ['乙端改写的回答', '甲端回答'].sort());
assert.equal(variants.filter(({ ConflictedFromId }) => ConflictedFromId).length, 1);

const cleared = await readFixture('cleared');
assert.deepEqual(cleared.conversations.find(({ id }) => id === first.id).turns.map(({ User }) => User), ['离线新增']);
assert.equal(cleared.attachments.size, 0);
await assert.rejects(readFixture('corrupt'), /校验未通过/);

const exchange = await mkdtemp(join(directory, 'web-refresh-'));
const packageFile = join(exchange, syncFileName);
const folderHandle = {
  async getFileHandle(name) {
    assert.equal(name, syncFileName);
    return { async getFile() { return new Blob([await readFile(packageFile)]); } };
  }
};
try {
  await copyFile(fixturePath('initial'), packageFile);
  const before = await readSyncFolder(folderHandle);
  await copyFile(fixturePath('updated'), packageFile);
  const after = await readSyncFolder(folderHandle);
  assert.equal(before.conversations.find(({ id }) => id === first.id).turns.length, 1);
  assert.equal(after.conversations.find(({ id }) => id === first.id).turns.length, 3);
} finally {
  await unlink(packageFile).catch((error) => { if (error.code !== 'ENOENT') throw error; });
  await rmdir(exchange);
}
console.log('PASS 网页端读取桌宠同步包、刷新同名文件、显示表情与冲突数据，并处理清空和校验失败。');
