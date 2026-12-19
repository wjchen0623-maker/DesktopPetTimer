export async function queueMessage(directory, characterId, conversationId, text) {
  const body = text.trim();
  if (!/^[a-z0-9][a-z0-9-]{0,63}$/.test(characterId) || !/^[a-f0-9]{32}$/i.test(conversationId) || !body || body.length > 4000)
    throw new Error('请选择对话并输入 1–4000 字。');
  const id = crypto.randomUUID().replaceAll('-', '');
  const folder = await directory.getDirectoryHandle('web-outbox', { create: true });
  const file = await folder.getFileHandle(`${id}.json`, { create: true });
  const stream = await file.createWritable();
  try {
    await stream.write(JSON.stringify({ Version: 1, Id: id, CharacterId: characterId, ConversationId: conversationId, Text: body, CreatedUtc: new Date().toISOString() }));
    await stream.close();
  } catch (error) {
    try { await stream.abort(); } catch { /* original error remains */ }
    throw error;
  }
  return id;
}
