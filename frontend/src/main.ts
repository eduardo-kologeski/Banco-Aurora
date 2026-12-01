import { Component, signal } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';

interface Session { merchant: string; terminals: { id: number; name: string }[] }
interface ReceiptRow { saleId: string; installment: number; date: string; terminal: string; net: number }
interface Receipts { start: string; end: string; terminal: string | null; total: number; sold: number; rows: ReceiptRow[] }
type Agenda = Omit<Receipts, 'sold'> & { overdueTotal: number; overdue: ReceiptRow[] };
type ReportKind = 'credits' | 'forecast';
interface ReportDraft { kind: ReportKind | null; start: string | null; end: string | null }
interface ReportLink { kind: ReportKind; start: string; end: string; terminal: string | null; total: number; url: string; pdfUrl: string }
interface Selection { tool: string; start: string; end: string; terminalId: number | null; kind: ReportKind | null }
interface Reply { message: string; receipts?: Receipts; agenda?: Agenda; report?: ReportLink; draft?: ReportDraft; selection?: Selection }

class ApiError extends Error {
  constructor(message: string, readonly status: number) { super(message); }
}

async function request<T>(path: string, method = 'GET', body?: object): Promise<T> {
  const response = await fetch('/api/' + path, {
    method,
    headers: body ? { 'Content-Type': 'application/json' } : undefined,
    body: body ? JSON.stringify(body) : undefined,
  });
  if (!response.ok) {
    const problem = await response.json().catch(() => ({}));
    throw new ApiError(problem.detail || 'Não foi possível concluir. Tente novamente.', response.status);
  }
  return response.status === 204 ? undefined as T : response.json();
}

@Component({
  selector: 'aurora-app',
  templateUrl: './portal.html',
})
class Portal {
  readonly session = signal<Session | null>(null);
  readonly receipts = signal<Receipts | null>(null);
  readonly agenda = signal<Agenda | null>(null);
  readonly reply = signal<Reply | null>(null);
  readonly error = signal('');
  readonly chatError = signal('');
  readonly reportError = signal('');
  readonly reportBusy = signal(false);
  readonly busy = signal(true);
  readonly chatting = signal(false);
  readonly terminal = signal<number | null>(null);
  readonly money = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' });
  readonly date = new Intl.DateTimeFormat('pt-BR', { dateStyle: 'short', timeZone: 'UTC' });

  constructor() { void this.restore(); }

  async restore() {
    try {
      this.session.set(await request<Session>('session'));
      await this.refresh();
    } catch (error) {
      if (!(error instanceof ApiError && error.status === 401)) this.report(error);
    } finally { this.busy.set(false); }
  }

  async login(account: string) {
    this.busy.set(true);
    this.error.set('');
    try {
      await request('session', 'POST', { account });
      await this.restore();
    } catch (error) { this.report(error); }
    finally { this.busy.set(false); }
  }

  async logout() {
    this.busy.set(true);
    try {
      await request('session', 'DELETE');
      this.session.set(null);
      this.receipts.set(null);
      this.agenda.set(null);
      this.reply.set(null);
      this.terminal.set(null);
      this.error.set('');
      this.chatError.set('');
      this.reportError.set('');
    } catch (error) { this.report(error); }
    finally { this.busy.set(false); }
  }

  async filter(value: string) {
    this.terminal.set(value ? Number(value) : null);
    this.busy.set(true);
    try { await this.refresh(); }
    finally { this.busy.set(false); }
  }

  async refresh() {
    this.error.set('');
    this.receipts.set(null);
    this.agenda.set(null);
    const terminal = this.terminal();
    const suffix = terminal ? '?terminalId=' + terminal : '';
    try {
      const [receipts, agenda] = await Promise.all([
        request<Receipts>('receipts/today' + suffix), request<Agenda>('agenda' + suffix),
      ]);
      this.receipts.set(receipts);
      this.agenda.set(agenda);
    } catch (error) { this.report(error); }
  }

  async chat(message: string) {
    const { draft, selection: previous } = this.reply() ?? {};
    this.chatting.set(true);
    this.chatError.set('');
    this.reply.set(null);
    try { this.reply.set(await request<Reply>('chat', 'POST', { message, terminalId: this.terminal(), draft, previous })); }
    catch (error) { this.chatError.set(this.errorMessage(error)); }
    finally { this.chatting.set(false); }
  }

  async download(kind: ReportKind, start: string, end: string, format: 'csv' | 'pdf' = 'csv', reportUrl?: string) {
    this.reportError.set('');
    this.reportBusy.set(true);
    const query = new URLSearchParams({ start, end });
    const terminal = this.terminal();
    if (terminal !== null) query.set('terminalId', String(terminal));
    try {
      const response = await fetch(reportUrl ?? ('/api/reports/' + format + '/' + kind + '?' + query));
      if (!response.ok) {
        const error = await response.json().catch(() => ({}));
        throw new ApiError(error.detail || 'Não foi possível baixar o relatório.', response.status);
      }
      const url = URL.createObjectURL(await response.blob());
      const link = document.createElement('a');
      link.href = url;
      link.download = 'aurora-' + kind + '-' + start + '.' + format;
      link.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch (error) { this.reportError.set(this.errorMessage(error)); }
    finally { this.reportBusy.set(false); }
  }

  period(result: { start: string; end: string }) {
    const start = this.date.format(new Date(result.start));
    return result.start === result.end ? start : start + ' a ' + this.date.format(new Date(result.end));
  }

  report(error: unknown) { this.error.set(this.errorMessage(error)); }
  errorMessage(error: unknown) { return error instanceof ApiError ? error.message : 'Conexão indisponível. Tente novamente.'; }
}

bootstrapApplication(Portal).catch(console.error);
