# GitHub workflow

## Board, issues, milestones

- Project board: [zambrin/projects/2](https://github.com/users/zambrin/projects/2), Status Todo / In Progress / Done.
  Workflows add new issues and PRs (Todo) and move closed or merged items to Done. **In Progress is manual**: set it
  when work starts.
- Every piece of work has an issue with labels (`type:`, `area:`, `risk:`) and a milestone; every new idea becomes an
  issue too. Close hypotheses with a comment that states the result.
- Milestones: 1 Foundation, 2 Lab, 3 Policy engine, 4 Power, 5 Applier and CLI, 6 Service and detection, 7 Tray app,
  8 Distribution, 9 Experimental (post-MVP, opt-in). 1, 3, 5 and 6 are closed.

## Pull requests

- Draft first, `Closes #n`, fill the template, assign the maintainer. The `main` ruleset needs a PR and a green
  `build` check, no force push, no bypass.
- The maintainer approves merges; squash only.
- After the merge: tick the boxes that were done in the PR body (and the issue), and delete the branch.

## What agent tooling can and cannot do

- `gh api` REST works for issues, labels, milestones, PR bodies and assignees once the repo is attached with push
  access. GraphQL is refused, so Project fields (Status) are changed in the browser: issue or PR page, sidebar
  Projects, Status. Do not save view changes on the board.
- Deleting a branch through the API or `git push --delete` is refused by the agent proxy: use the PR's "Delete branch"
  button in the browser.
- Requesting the maintainer's review fails when the PR author is the maintainer's token (422); assigning is enough.
