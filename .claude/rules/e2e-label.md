# A PR that touches what E2E covers carries the `e2e` label

E2E runs nightly on `master`, and on a PR only when it carries the `e2e` label (`.claude/rules/ci/e2e.md`). A change that
breaks a spec is therefore seen only after the merge, unless the PR carries the label. That happened with #141: it moved
the distillery out of a card's product link, its description said the specs were unaffected, and the nightly run failed
two nights in a row (#148).

## Which PRs
The label is **required** on a PR that changes:
- a page or a component a spec in `VirtualBar.Web.Tests/e2e` goes through: its markup, its texts, its links or its route;
- a spec, its support files, or `VirtualBar.Web.Tests/playwright.config.ts`.

To tell whether a spec goes through it, search `VirtualBar.Web.Tests/e2e` for the page's route, and for the texts, roles
and selectors the change touches. A component counts through every page that shows it: `ProductCardView` is on
`/catalog`. When in doubt, add the label.

## How
- Add the label **after** opening the PR: E2E starts on the label, never on `opened` (#105).
- A push to a labelled PR runs E2E again.
- **Do not merge before both E2E checks have passed.** They are not required checks, so GitHub does not stop the merge.
- Never write in a PR that the E2E specs are unaffected unless E2E ran on it. Reading the locators is not a run.

## Not needed
- A PR with only backend code, unit or HTTP tests, documentation or Claude's rules and agents.
