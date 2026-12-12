# `.Agent` folder — project memory

> **Status**: up to date · **Last updated**: 2026-12-08

## What the project builds

An automatic loop that improves a CodinGame bot for **one game**: Mad Pod Racing.

| File | Content |
| :--- | :--- |
| [PIPELINE_SPEC.md](PIPELINE_SPEC.md) | **What is built and deployed**, the decisions, the history and what remains to be checked. |

The first design (40 pipelines, 5 agent roles, a local arena) was set aside on 2026-11-10. Its
documents were removed on 2026-12-08; git history keeps them, and the rules from them that still
apply are in §13 of the spec.

## Conventions of this folder

1. **One source per value.** Settings live in the pipeline's `pipeline.json`, described in §5 of
   the spec. No other document copies them.
2. **Relative links only.**
3. **Every file carries a date and a status** at its top.
4. **No LaTeX.** Formulas are plain text or code blocks.
5. **A decision not taken is declared as such**, with its origin.
6. **English only**, like everything pushed to this public repository.
