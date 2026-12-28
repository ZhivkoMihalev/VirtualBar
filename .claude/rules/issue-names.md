# Names of issues and pull requests

GitHub numbers issues and pull requests with one counter, so an issue and its PR never have the same number. The PR's
title therefore starts with the number of its issue (the owner's decision, 2026-12-28).

| Kind | Label | Issue | Pull request |
|---|---|---|---|
| Bug | `bug` | `BUG-288: On a phone the price…` | `PR-BUG-288: Keep the price…` |
| Feature or improvement | `enhancement` | `FEAT-287: Name a catalog bottle…` | `PR-FEAT-287: Name a catalog bottle…` |
| Documentation, rules, agents | `documentation` | `DOCS-258: Write seven recurring…` | `PR-DOCS-258: Write seven recurring…` |

## Rules
- The number is always the **issue's**, never the PR's own.
- After the number, or the numbers, always comes a short description in English: the problem for a bug, what changes for
  a PR. Never the prefix alone, also when naming a PR to the user.
- An issue with both `bug` and `documentation` is a `BUG`.
- GitHub gives an issue its number only when it is created. So create it with the plain title and add the prefix right
  after: `gh api -X PATCH repos/{owner}/{repo}/issues/{number} -f title='BUG-{number}: …'`.
- A PR for several issues names each number, and its description covers them all: `PR-BUG-292-294: Check the login limit
  at startup, and add a rule for issue names`. If their kinds differ, it takes the kind of the main one.
- The prefix is no link in GitHub. The PR's description still says `Part of #N` (`issue-status.md`), and a commit's title
  still ends with `(#N)`.

## Not renamed
- Issues closed and PRs merged before the rule.
- Dependabot's PRs: it writes their titles itself.
