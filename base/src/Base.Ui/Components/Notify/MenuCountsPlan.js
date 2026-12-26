// When the badges of the menu are asked for after the live event "menu" (decision 1040), without the page: a burst of events is one ask, spread by a random wait of up to a second so that the pages of many people do not all ask in the
// same moment; nothing is asked while the page is hidden, once when it is shown again; an event during an ask brings one more ask after it.
export const SPREAD_MS = 1000;

export function gathered({ run, hidden, later, cancel, random }) {
  let timer = null, running = false, again = false, owed = false, stopped = false;

  const signal = () => {
    if (stopped || timer !== null) return;
    if (running) { again = true; return; }
    if (hidden()) { owed = true; return; }
    timer = later(fire, Math.floor(random() * SPREAD_MS));
  };

  const fire = async () => {
    timer = null;
    if (hidden()) { owed = true; return; }
    running = true;
    try {
      await run();
    } finally {
      running = false;
      if (again) { again = false; signal(); }
    }
  };

  return {
    signal,
    shown: () => {
      if (hidden() || !owed) return;
      owed = false;
      signal();
    },
    stop: () => {
      stopped = true;
      if (timer !== null) cancel(timer);
      timer = null;
    },
  };
}
