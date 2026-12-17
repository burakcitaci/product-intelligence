# Repository instructions

<!-- agent-home -->
## Shared agent home

For coding tasks, read the shared working agreements at C:/Users/burak/source/repos/agent-home/steering/working-agreements.md.
For work involving multiple repositories, also read C:/Users/burak/source/repos/agent-home/AGENTS.md and its repository registry.
Read each target repository's applicable agent instructions before editing its files.
<!-- /agent-home -->

## Graphify

- Before implementing code changes, query the repository's Graphify graph for the affected symbols or dependencies and verify the relevant results in source. Refresh the graph first when the results are stale or the symbols are missing.
- After editing code, run `graphify update .` from the repository root and query the changed symbols again to verify that the graph reflects the implementation.
