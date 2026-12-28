// How a row moves to its new place (SortableList.js, NeedsList.js): one time and one curve, and none for a person who asked for no motion; still() is that question for every script.
export const SLIDE = { duration: 180, easing: 'ease-out' };
export const still = () => matchMedia('(prefers-reduced-motion: reduce)').matches;
