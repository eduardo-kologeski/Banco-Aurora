import assert from 'node:assert/strict';

const base = process.env.AURORA_URL ?? 'http://localhost:8080';
async function call(path, { cookie, method = 'GET', body } = {}) {
  return fetch(new URL(path, base), {
    method,
    headers: { ...(cookie && { Cookie: cookie }), ...(body && { 'Content-Type': 'application/json' }) },
    body: body && JSON.stringify(body),
    redirect: 'manual',
    signal: AbortSignal.timeout(120_000),
  });
}

const health = await call('/api/health');
assert.equal(health.status, 200);
if (process.env.EXPECTED_COMMIT) assert.equal((await health.json()).commit, process.env.EXPECTED_COMMIT);
const home = await call('/');
assert.equal(home.status, 200);
const main = (await home.text()).match(/src="([^"]*main[^"]*\.js)"/)?.[1];
assert.ok(main, 'O HTML precisa carregar o Angular');
assert.equal((await call(main)).status, 200);

assert.equal((await call('/api/receipts/today')).status, 401);
assert.equal((await call('/api/chat', { method: 'POST', body: { message: 'Quanto recebi hoje?' } })).status, 401);
assert.equal((await call('/api/session', { method: 'POST', body: { account: 'inexistente' } })).status, 401);

for (const demo of [
  { account: 'cafe', merchant: 'Café Horizonte', ids: [11, 12], other: 21, total: 96, filtered: 57.6 },
  { account: 'papelaria', merchant: 'Papelaria Ipê', ids: [21, 22], other: 11, total: 177.6, filtered: 144 },
]) {
  const login = await call('/api/session', { method: 'POST', body: { account: demo.account } });
  assert.equal(login.status, 204);
  const cookie = login.headers.get('set-cookie').split(';')[0];
  const session = await (await call('/api/session', { cookie })).json();
  assert.equal(session.merchant, demo.merchant);
  assert.deepEqual(session.terminals.map(t => t.id), demo.ids);

  for (const terminalId of [null, demo.ids[0]]) {
    const suffix = terminalId ? '?terminalId=' + terminalId : '';
    const dashboard = await call('/api/receipts/today' + suffix, { cookie });
    assert.equal(dashboard.status, 200);
    const result = await dashboard.json();
    assert.equal(result.total, terminalId ? demo.filtered : demo.total);
    assert.match(result.start, /^\d{4}-\d{2}-\d{2}$/);
    assert.equal(result.end, result.start);
    const chat = await call('/api/chat', { cookie, method: 'POST', body: { message: 'Quanto recebi hoje?', terminalId } });
    assert.equal(chat.status, 200);
    assert.deepEqual((await chat.json()).receipts, result);
  }

  for (const terminalId of [null, demo.ids[0]]) {
    const suffix = terminalId ? '?terminalId=' + terminalId : '';
    const agenda = await call('/api/agenda' + suffix, { cookie });
    assert.equal(agenda.status, 200);
    const result = await agenda.json();
    const chat = await call('/api/chat', {
      cookie, method: 'POST', body: { message: 'Quanto ainda tenho a receber até o fim do mês?', terminalId },
    });
    assert.equal(chat.status, 200);
    assert.deepEqual((await chat.json()).agenda, result);
    assert.ok(result.overdueTotal >= (terminalId ? demo.filtered : demo.total));
    assert.ok(result.rows.every(row => row.date >= result.start && row.date <= result.end));
    assert.ok(result.overdue.every(row => row.date < result.start));
    const day = result.start.replaceAll('-', '');
    const daily = result.rows.filter(row => row.saleId.startsWith('demo-' + day + '-'));
    assert.ok(daily.every(row => row.installment === 2 && !row.saleId.endsWith('-anterior')));
    const daysLeft = Number(result.end.slice(-2)) - Number(result.start.slice(-2));
    assert.equal(daily.length, daysLeft < 2 ? 0 : terminalId ? 1 : 2);
  }

  for (const { kind, path, message, field } of [
    { kind: 'credits', path: '/api/receipts/today', message: 'Exporte um CSV do que recebi hoje', field: 'receipts' },
    { kind: 'forecast', path: '/api/agenda', message: 'Gere um CSV do que tenho a receber até o fim do mês', field: 'agenda' },
  ]) {
    const terminalId = demo.ids[0];
    const dashboard = await (await call(path + '?terminalId=' + terminalId, { cookie })).json();
    const response = await call('/api/chat', { cookie, method: 'POST', body: { message, terminalId } });
    assert.equal(response.status, 200);
    const { report } = await response.json();
    const queryChat = await call('/api/chat', {
      cookie, method: 'POST',
      body: { terminalId, message: kind === 'credits' ? 'Quanto recebi hoje?' : 'Quanto ainda tenho a receber até o fim do mês?' },
    });
    assert.equal((await queryChat.json())[field].total, dashboard.total);
    assert.equal(report.total, dashboard.total);
    assert.equal(report.kind, kind);
    const file = await call(report.url, { cookie });
    assert.equal(file.status, 200);
    assert.match(file.headers.get('content-type'), /text\/csv/);
    const csv = await file.text();
    assert.ok(csv.includes('"Maquininha";"' + dashboard.terminal + '"'));
    assert.ok(csv.includes('"Total";"";"";"";"' + report.total.toFixed(2).replace('.', ',') + '"'));
    assert.equal((await call(report.url.replace('terminalId=' + terminalId, 'terminalId=' + demo.other), { cookie })).status, 400);
    assert.equal((await call(report.url)).status, 401);
    const pdf = await call(report.pdfUrl, { cookie });
    assert.equal(pdf.status, 200);
    assert.equal(pdf.headers.get('content-type'), 'application/pdf');
    assert.equal(Buffer.from(await pdf.arrayBuffer()).subarray(0, 5).toString(), '%PDF-');
    assert.equal((await call(report.pdfUrl.replace('terminalId=' + terminalId, 'terminalId=' + demo.other), { cookie })).status, 400);
  }
  const clarification = await call('/api/chat', {
    cookie, method: 'POST', body: { message: 'Gere um CSV do que recebi' },
  });
  const { draft } = await clarification.json();
  assert.deepEqual(draft, { kind: 'credits', start: null, end: null });
  const followUp = await call('/api/chat', { cookie, method: 'POST', body: { message: 'hoje', draft } });
  assert.equal((await followUp.json()).report.total, demo.total);

  assert.equal((await call('/api/agenda?terminalId=' + demo.other, { cookie })).status, 400);
  assert.equal((await call('/api/receipts/today?terminalId=' + demo.other, { cookie })).status, 400);
  assert.equal((await call('/api/chat', {
    cookie, method: 'POST', body: { message: 'Quanto recebi hoje?', terminalId: demo.other },
  })).status, 400);
}
console.log('Portal, sessões, totais e isolamento verificados.');
