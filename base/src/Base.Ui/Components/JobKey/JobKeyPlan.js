// What <b-jobkey> decides without touching the page (decision 995). Pure: run in node by JobKeyTests.
export const POLL_MS = 1000;
export const HIDDEN_MS = 10000;
export const RETRY_MAX_MS = 15000;
export const GONE_AFTER_MS = 5 * 60 * 1000;      // the server may be away for minutes (a restart): only after this a quiet word says so
export const GONE_RETRY_MS = 30000;

export const active = (state) => state === 'starting' || state === 'running' || state === 'waiting';
export const pressable = (state) => state === 'ready' || state === 'failed';

/** Whether a key asks by itself now: only an unfinished job with a source, and only while there is no stream or it is lost. */
export const asks = ({ state, source, stream, lost }) => !!source && active(state) && (!stream || lost);

/** The wait after <failures> asks in a row that got no answer: 1, 2, 4, 8, 15 s; slower when the page is hidden or the server has been away long. */
export function retryMs(failures, { hidden = false, awayMs = 0 } = {}) {
  if (awayMs >= GONE_AFTER_MS) return GONE_RETRY_MS;
  const ms = Math.min(RETRY_MAX_MS, POLL_MS * 2 ** Math.max(0, failures - 1));
  return hidden ? Math.max(ms, HIDDEN_MS) : ms;
}

/** Whether a change of state is told to a screen reader: the start, the end and a fault, never a percent. */
export function announces(was, now) {
  if (was === now) return false;
  if (now === 'starting' || now === 'running') return was !== 'starting' && was !== 'running';
  return now === 'done' || now === 'failed' || now === 'back';
}

/** Whether the job ended with this change. */
export const ended = (was, now) => active(was) && !active(now);
