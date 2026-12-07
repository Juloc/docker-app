# Phone pictures after the fixes, 2026-12-07 (0.2.0-dev.2)

Made with `dev/demo.sh` (fake Docker, made-up seed data, full page) from `origin/dev` baa2358, 375 px light and dark, two wide pictures. Looked at by eye.

## The ten points of the first round

| # | Point | Fixed |
|---|---|---|
| 1 | List rows cut their second line | yes |
| 2 | Versions: number over its text | yes |
| 3 | Bottom bar changes per page | yes: always Overview, Stacks, Containers, Updates, More |
| 4 | Take over: no visible way in | yes: rows have a chevron, the detail shows the Take over button first |
| 5 | Filter chips cut at the edge | yes: they wrap |
| 6 | Overview load boxes empty | yes: values, min, avg, max |
| 7 | Search fields too short | yes |
| 8 | Two big buttons on Stacks | yes: side by side, smaller |
| 9 | Wrong words ("1 are", "no word") | yes |
| 10 | Cancel without icon | yes (the base catalog page was not walked this time) |

## New or left over (small)

- The bar marks no place on pages reached through More (History, Settings, People, Databases), and on Take over it marks Overview instead of More.
- The bar has icons only, no labels.
- More on a wide screen says "the places that are not in the bar below", but the wide layout has no bottom bar.
- Terminal: "The terminal could not be opened" (409); the fake Docker cannot run a shell, so this is not judged.
- Stack page: "Remove the app" stands alone on the right under the buttons.

## Not checked

- Taps with script (menus, sheets, the multi-select bar, swipes); the walkthrough only opens pages.
- Real data with long names.
