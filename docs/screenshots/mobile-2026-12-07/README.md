# Phone pictures, 2026-12-07 (375 px, light and dark)

Made with `dev/demo.sh` (fake Docker, made-up seed data, full page) from `origin/dev` 1f1f63a. Looked at by eye; nothing in the code was changed.

## Faults, most severe first

1. **Every list row cuts its second line** (stacks, containers, images, volumes, take over, history, versions, the overview's stacks): the sub-line ("Family · 2 containers · RAM …", "demo · postgres:18", the size and id) shows only its upper half. Pictures: `stacks`, `containers`, `images`, `volumes`, `adopt`, `history`, `home`.
2. **Versions list: the number overlaps its own text** ("3" written over "3 yesterday · 8 lines"), the header text is cut ("Every change is a version. Putting one b…"). Picture: `stackversions`.
3. **The bottom bar changes from page to page and hides places**: it scrolls sideways and shows a different set each time (on Volumes, Settings, People, History, Databases there is no Home; on Updates the first item is cut). No labels, so the icons alone must say where they lead. Pictures: `volumes`, `settings`, `people`, `history`, `updates`.
4. **Take over: a row shows no way to take it over.** The rows look like plain status rows; that a tap opens the file with the take-over button is not visible (no chevron, no button). The owner did not find the click. Picture: `adopt`.
5. **Filter chips cut at the edge** ("Needs…" on Containers) with no hint that the strip scrolls. Picture: `containers`.
6. **Overview: CPU, Memory, Disk, Network are empty boxes** (no value, no chart) in the demo. Picture: `home`.
7. **Search fields stop short of the card's width** (Stacks, Containers, Images, Volumes). Small.
8. **Stacks: "Install an app" and "Add a foreign program" stand right-aligned on two lines**, large, above the search; heavy for a phone. Picture: `stacks`.
9. **Words**: "1 are stopped and started again", "1 are left out" (plural for one); "no word: counts as in use" on Updates is not understandable. Pictures: `bulk`, `updates`.
10. Measured by the walkthrough: the Cancel button on the edit pages has no icon at its start (KIT-03); `/base/catalog` is 456 px wide (base page).

## Not checked

- Taps with script: the menus, the sheets, the multi-select bar, sideways swipes. The walkthrough only opens pages.
- The terminal page (the address in the list was wrong: 404).
- The real machine's data (long names, 19 stacks); the demo has few and short ones.
