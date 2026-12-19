import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { handleModelRequest } from './model-proxy.mjs';

const listen = server => new Promise(resolve => server.listen(0, '127.0.0.1', () => resolve(server.address().port)));
const close = server => new Promise(resolve => server.close(resolve));
let calls = 0;
const fixture = createServer(async (request, response) => {
  calls++;
  assert.equal(request.url, '/v1/chat/completions');
  const chunks = [];
  for await (const chunk of request) chunks.push(chunk);
  const payload = JSON.parse(Buffer.concat(chunks));
  assert.equal(payload.model, 'fixture');
  assert.equal(payload.messages.at(-1).content, '你好');
  assert.equal(payload.stream, false);
  assert.equal(request.headers.authorization, 'Bearer test-fixture');
  response.writeHead(200, { 'Content-Type': 'application/json' }).end(JSON.stringify({ choices: [{ message: { content: '网页模型回复' } }] }));
});
const modelPort = await listen(fixture);
let origin;
const proxy = createServer((request, response) => void handleModelRequest(request, response, {}, origin, proxy.address().port));
const proxyPort = await listen(proxy);
origin = `http://127.0.0.1:${proxyPort}`;
try {
  const input = { url: `http://127.0.0.1:${modelPort}/v1`, model: 'fixture', key: 'test-fixture',
    messages: [{ role: 'system', content: '桌宠' }, { role: 'user', content: '你好' }] };
  const send = (body, requestOrigin = origin) => fetch(origin, { method: 'POST', headers: { Origin: requestOrigin, 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
  assert.equal((await send(input, 'https://example.invalid')).status, 403);
  assert.equal(calls, 0);
  const result = await send(input);
  assert.equal(result.status, 200);
  assert.deepEqual(await result.json(), { reply: '网页模型回复' });
  assert.equal(calls, 1);
  assert.equal((await send({ ...input, url: 'http://example.invalid/' })).status, 400);
  assert.equal((await send({ ...input, url: `${origin}/v1` })).status, 400);
  assert.equal((await send({ ...input, messages: [{ role: 'system', content: 'a' }, { role: 'system', content: 'b' }, { role: 'user', content: 'c' }] })).status, 400);
  assert.equal(calls, 1);
  console.log('PASS web model loopback reply, same-origin check, endpoint restrictions and input validation');
} finally { await close(proxy); await close(fixture); }
