# docs/ vault conventions

This folder is an Obsidian vault. Notes are plain Markdown; keep them readable outside Obsidian too.

- Links: use `[[wikilinks]]` by note name (not path). Note names must stay unique across the vault.
- Every note has YAML frontmatter with `tags`; service and ADR notes also have `status`.
- Layout: `architecture/` (overview, workflows, one note per service), `api/`, `decisions/` (ADRs, `ADR-NNNN Title.md`, numbered in order), `templates/`, `attachments/` (images).
- New notes start from `templates/`. Replace `{{date}}` / `{{title}}` when creating files directly.
- Add every new top-level note to [[Home]].
- When code changes a service's API, events or data ownership, update its service note in the same change.
- Diagrams: Mermaid code blocks.
- Do not edit `.obsidian/` except `app.json`, `templates.json`, `core-plugins.json`.
