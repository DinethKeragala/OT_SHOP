# OT_SHOP

Order & Inventory Management Platform. Overview and roadmap: `README.md`.

## Layout
- `OrderManagementPlatform/`: .NET solution (services, gateway, shared contracts)
- `docs/`: Obsidian vault with architecture notes, ADRs and API docs

## Instructions
@OrderManagementPlatform/CLAUDE.md
@docs/CLAUDE.md

## Knowledge graph (graphify)
A code knowledge graph lives in `graphify-out/` (git-ignored, built locally). If it is missing, build it with `graphify extract . --code-only` then `graphify cluster-only .` (both local, no API cost).
- For structural code questions, try the graph before grepping: `graphify def NAME`, `graphify callers NAME`, `graphify callees NAME`, `graphify outline FILE`, `graphify query "<question>"`. Read raw files only for the lines these point to.
- Read `graphify-out/GRAPH_REPORT.md` for broad architecture review.
- After changing code, run `graphify update .` to keep the graph current.
- The graph shows how the code *is*; `docs/` records how it is *meant* to be. When they disagree, point it out.
