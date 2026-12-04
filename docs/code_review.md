# Code reviews

A running log of code reviews for this repo, newest first. Every review gets an entry, including ones that found nothing. When a finding is fixed or dismissed later, update its status here rather than adding a new entry.

Don't put personal calendar data (event titles, calendar names or IDs, emails) in findings. Describe the case generically.

## Entry format

```markdown
## YYYY-MM-DD: <short scope>

- **Scope:** <commit range, branch, PR, or files reviewed>
- **Reviewer:** <who or what ran the review, e.g. /code-review medium>
- **Summary:** <one or two sentences>

| # | Severity | Location | Finding | Status |
| --- | --- | --- | --- | --- |
| 1 | important / pre-existing / nit | `path/File.cs:123` | What's wrong and when it happens | open / fixed in `abc1234` / won't fix: <reason> |

<Optional notes: follow-ups, things checked and found fine.>
```

Severity:
- **important**: a bug the change introduces or makes worse.
- **pre-existing**: a bug that was already there.
- **nit**: minor or stylistic.

## Reviews

No reviews recorded yet.
