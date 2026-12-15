# OT_SHOP

Order & Inventory Management Platform. Overview and roadmap: `README.md`.

## Layout
- `OrderManagementPlatform/`: .NET solution (services, gateway, shared contracts)
- `docs/`: Obsidian vault with architecture notes, ADRs and API docs

## Instructions
@OrderManagementPlatform/CLAUDE.md
@docs/CLAUDE.md

## Knowledge graph: project notes
Usage rules are in the `## graphify` section below (written by `graphify claude install`; leave it as is).
- `graphify-out/` is git-ignored and built locally. If it is missing, build it with `graphify extract . --code-only` then `graphify cluster-only .` (both local, no API cost).
- The graph covers code only. Do not run doc extraction (it sends files to an AI provider) unless the user asks.
- The graph shows how the code *is*; `docs/` records how it is *meant* to be. When they disagree, point it out.

## graphify

This project has a knowledge graph at graphify-out/ with god nodes, community structure, and cross-file relationships.

Rules:
- When graphify-out/graph.json exists, use the graph before your first grep, search or source-file read for a codebase question, and put this rule in every subagent prompt that explores code. For a precise structural lookup, run a terse `file:line` command — `graphify def NAME`, `graphify callers NAME` / `graphify callees NAME` (add `--depth 3` for callers of callers), `graphify chain FROM TO`, `graphify importers FILE`, `graphify tests NAME`, or `graphify outline FILE`; `callers` already cross-checks with rg, so do not grep again to confirm. Use `graphify query "<question>"` for a broad question about how a feature spans files. Read raw files only for the lines these commands point to. Use `graphify path "<A>" "<B>"` for relationships and `graphify explain "<concept>"` for focused concepts. When the answer is under a Markdown heading, `graphify section "<heading>"` prints that section's text, so the .md need not be opened. These return a scoped subgraph, usually much smaller than GRAPH_REPORT.md or raw grep output.
- If graphify-out/wiki/index.md exists, use it for broad navigation instead of raw source browsing.
- Read graphify-out/GRAPH_REPORT.md only for broad architecture review or when query/path/explain do not surface enough context.
- After modifying code, run `graphify update .` to keep the graph current (AST-only, no API cost).
- A committed graphify-out/graph.json is rewritten whole on every build, so a large diff to it in a pull request is expected. Do not flag it as churn or suggest skipping the graph rebuild or its hooks.
