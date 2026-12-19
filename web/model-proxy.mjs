const maxRequest = 96 * 1024;
const maxResponse = 1024 * 1024;

async function boundedText(stream, maximum) {
  const chunks = [];
  let length = 0;
  for await (const chunk of stream) {
    length += chunk.length;
    if (length > maximum) throw new Error('请求或回复超过容量上限。');
    chunks.push(Buffer.from(chunk));
  }
  return Buffer.concat(chunks).toString('utf8');
}

export function modelEndpoint(value) {
  const uri = new URL(value);
  const local = ['127.0.0.1', 'localhost', '[::1]'].includes(uri.hostname);
  if ((uri.protocol !== 'https:' && !(uri.protocol === 'http:' && local)) || uri.username || uri.password || uri.hash)
    throw new Error('请使用 HTTPS 模型地址，或本机 HTTP 模型地址。');
  uri.pathname = uri.pathname.replace(/\/$/, '').replace(/\/chat\/completions$/i, '') + '/chat/completions';
  return uri;
}

export async function requestModel(input, signal, fetcher = fetch) {
  const endpoint = modelEndpoint(input.url);
  const model = typeof input.model === 'string' ? input.model.trim() : '';
  const key = typeof input.key === 'string' ? input.key.trim() : '';
  const messages = input.messages;
  if (!model || model.length > 256 || key.length > 4096 || /[\r\n]/.test(key) || !Array.isArray(messages) || messages.length < 2 || messages.length > 22 ||
      messages[0]?.role !== 'system' || messages.at(-1)?.role !== 'user' ||
      messages.some((m, i) => !m || !['user', 'assistant', ...(i === 0 ? ['system'] : [])].includes(m.role) || typeof m.content !== 'string' || m.content.length > 16000) ||
      messages.reduce((sum, m) => sum + m.content.length, 0) > 24000)
    throw new Error('模型名称或网页对话内容不符合要求。');
  const headers = { 'Content-Type': 'application/json', Accept: 'application/json' };
  if (key) headers.Authorization = `Bearer ${key}`;
  let response;
  try {
    response = await fetcher(endpoint, { method: 'POST', headers, body: JSON.stringify({ model, messages, stream: false }), redirect: 'error', signal });
  } catch { throw new Error('模型连接失败或请求超时。'); }
  if (!response.ok) { await response.body?.cancel(); throw new Error(`模型接口返回 HTTP ${response.status}。`); }
  if (!response.body) throw new Error('模型接口未返回内容。');
  const data = JSON.parse(await boundedText(response.body, maxResponse));
  const reply = data?.choices?.[0]?.message?.content;
  if (typeof reply !== 'string' || !reply.trim() || reply.length > 16000) throw new Error('模型未返回有效文字回复，或回复过长。');
  return reply.trim();
}

export async function handleModelRequest(request, response, headers, origin, selfPort) {
  function finish(status, body) {
    if (!response.destroyed) response.writeHead(status, { ...headers, 'Content-Type': 'application/json; charset=utf-8' }).end(JSON.stringify(body));
  }
  if (request.headers.origin !== origin || !/^application\/json(?:;|$)/i.test(request.headers['content-type'] ?? '')) {
    finish(403, { error: '网页模型请求需要本站授权。' }); return;
  }
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), 60000);
  response.on('close', () => controller.abort());
  try {
    const input = JSON.parse(await boundedText(request, maxRequest));
    const endpoint = modelEndpoint(input.url);
    if (['localhost', '127.0.0.1', '[::1]'].includes(endpoint.hostname) && Number(endpoint.port) === selfPort)
      throw new Error('请选择模型服务地址。');
    finish(200, { reply: await requestModel(input, controller.signal) });
  } catch (error) {
    finish(400, { error: error instanceof SyntaxError || error instanceof TypeError ? '模型地址或回复格式无效。' : '模型请求未完成。' + (error.message ?? '') });
  } finally { clearTimeout(timer); }
}
