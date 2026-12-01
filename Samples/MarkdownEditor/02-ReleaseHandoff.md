# Release handoff

Use this checklist to prepare a release package and record who approved it.

| Step | Owner | Evidence |
| --- | --- | --- |
| Build | Developer | Release package and checksum |
| Review | Reviewer | Test results and approval |
| Publish | Maintainer | Release notes and artifact location |

## Review path

```mermaid
flowchart LR
    A[Build package] --> B[Run checks]
    B --> C{Approved?}
    C -->|Yes| D[Publish release]
    C -->|No| E[Update package]
    E --> B
```

## Approval exchange

```mermaid
sequenceDiagram
    participant Developer
    participant Reviewer
    participant Maintainer
    Developer->>Reviewer: Share package and test results
    Reviewer-->>Developer: Approve the release
    Developer->>Maintainer: Hand off signed artifacts
    Maintainer-->>Developer: Confirm publication
```
