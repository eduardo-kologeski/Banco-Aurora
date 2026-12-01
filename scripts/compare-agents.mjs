import assert from 'node:assert/strict';

const single = process.env.AURORA_URL ?? 'http://localhost:8080';
const multi = process.env.AURORA_MULTI_URL ?? 'http://localhost:8081';
async function request(base, path, cookie, body) {
  const res = await fetch(new URL(path, base), {
    method: body ? 'POST' : 'GET',
    headers: { ...(cookie && { Cookie: cookie }), ...(body && { 'Content-Type': 'application/json' }) },
    body: body && JSON.stringify(body),
    signal: AbortSignal.timeout(30_000),
  });
  assert.equal(res.status, path === '/api/session' ? 204 : 200);
  return res;
}
async function query(base, account, terminalId) {
  const login = await request(base, '/api/session', null, { account });
  const cookie = login.headers.get('set-cookie').split(';')[0];
  const results = [];
  for (const message of [
    'Quanto recebi hoje?',
    'Quanto ainda tenho a receber até o fim do mês?',
    'Exporte um CSV do que recebi hoje',
    'Gere um PDF do que tenho a receber até o fim do mês',
  ]) {
    const reply = await request(base, '/api/chat', cookie, { message, terminalId });
    const result = await reply.json();
    results.push(result);
    if (result.report) {
      results.push(await (await request(base, result.report.url, cookie)).text());
      const pdf = await request(base, result.report.pdfUrl, cookie);
      assert.match(pdf.headers.get('content-type'), /application\/pdf/);
      assert.equal(Buffer.from(await pdf.arrayBuffer()).subarray(0, 5).toString(), '%PDF-');
    }
  }
  return results;
}

for (const [account, terminalId] of [['cafe', 11], ['papelaria', 21]]) {
  for (const filter of [terminalId, null]) {
    const [singleResult, multiResult] = await Promise.all([query(single, account, filter), query(multi, account, filter)]);
    assert.deepEqual(singleResult, multiResult);
  }
}
console.log('Filtros, totais, links e conteúdo CSV equivalentes nos dois modos. PDFs válidos nos dois modos.');
