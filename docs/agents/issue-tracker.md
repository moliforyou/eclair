# Issue tracker: GitHub

Issues and specs live in [moliforyou/eclair](https://github.com/moliforyou/eclair/issues). Use the `gh` CLI. For writes, target `--repo moliforyou/eclair` explicitly so `gh` cannot select a fork or upstream.

## Conventions

- **Publish to the issue tracker**: `gh issue create --title "..." --body "..."`. Use a heredoc for multi-line bodies.
- **Fetch a ticket**: `gh issue view <number> --json number,title,body,labels,comments`.
- **List issues**: `gh issue list --json number,title,body,labels,comments` with the appropriate `--state` and `--label` filters.
- **Link a sub-issue**: `gh issue create --parent <parent> ...` or `gh issue edit <parent> --add-sub-issue <child>`. If sub-issues are unavailable, put `Part of #<parent>` at the top of the child body.
- **Record a blocker**: `gh issue create --blocked-by <n>,<n> ...` or `gh issue edit <child> --add-blocked-by <blocker>`. If GitHub dependencies are unavailable, put `Blocked by: #<n>, #<n>` at the top of the child body. A ticket is unblocked when every blocker is closed.
- **Count open blockers**: `gh issue view <number> --json blockedBy --jq '[.blockedBy.nodes[] | select(.state == "OPEN")] | length'`.
- **Comment**: `gh issue comment <number> --body "..."`.
- **Change labels**: `gh issue edit <number> --add-label "..."` or `--remove-label "..."`.
- **Close**: post the explanation with `gh issue comment`, then run `gh issue close <number>`. This also preserves the comment when the issue was already closed.

## Pull requests as a triage surface

**PRs as a request surface: no.**

If enabled, use `gh pr view <number>`, `gh pr view <number> --comments`, and `gh pr diff <number>` to read a PR. For discovery, list open PRs and exclude authors whose association is `OWNER`, `MEMBER`, or `COLLABORATOR`. Use `gh pr comment`, `gh pr edit`, and `gh pr close` to apply triage outcomes. GitHub shares issue and PR numbers: resolve a bare `#<number>` with `gh pr view` first, then `gh issue view`.

## Wayfinding operations

- **Map**: one issue labeled `wayfinder:map`, with Notes, Decisions-so-far, and Fog sections.
- **Child ticket**: a sub-issue labeled `wayfinder:<type>` (`research`, `prototype`, `grilling`, or `task`). If sub-issues are unavailable, add the child to a task list on the map and link back with `Part of #<map>`.
- **Frontier**: list the map's sub-issues with `gh api --paginate repos/moliforyou/eclair/issues/<map>/sub_issues`; pick the first open, unassigned child in map order with no open blockers. When using a task list, read the children in task-list order and check their `Blocked by` lines.
- **Claim**: `gh issue edit <number> --add-assignee @me` as the session's first write.
- **Resolve**: comment with the answer, close the child issue, then append the decision and a link to the map's Decisions-so-far.
