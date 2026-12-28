// The pure part of the choice lists (PickField.js, CheckTree.js): what a search shows, and what the box of a row that holds others says. No page is touched here.
import { fold } from './dom.js';

/**
 * Which rows a search shows. `nodes` is the tree flat, each parent before its rows: {name, parent} with the parent's index or -1. A row is shown when its own name holds the text, when a row above it does (the name of
 * one that holds others shows all of them) or when a row under it is shown. An empty text shows everything.
 */
export function shown(nodes, text) {
  const q = fold(text.trim());
  const whole = nodes.map(() => false);
  nodes.forEach((n, i) => { whole[i] = (n.parent >= 0 && whole[n.parent]) || fold(n.name).includes(q); });
  const seen = [...whole];
  for (let i = nodes.length - 1; i >= 0; i--) if (seen[i] && nodes[i].parent >= 0) seen[nodes[i].parent] = true;
  return seen;
}

/** The box over some boxes, each {checked, partly}: all of them ticked, none, or in between (ticked and dashed, so it is sent). */
export function headState(boxes) {
  const all = boxes.length > 0 && boxes.every((b) => b.checked && !b.partly);
  const some = boxes.some((b) => b.checked);
  return { checked: some, indeterminate: some && !all };
}
