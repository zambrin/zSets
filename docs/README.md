# zSets documentation

| Section | What is there |
| --- | --- |
| [context/](context/README.md) | Short digests: project state, lab findings, lab and GitHub workflow (start here) |
| [architecture.md](architecture.md) | Modules, the life of a game session, data flow and the topology model, with diagrams |
| [policies.md](policies.md) | Policies, core layouts on the i7-14700K, profile format, never-touch list |
| [power.md](power.md) | The session power plan: modes, settings, `zsets power`, crash and reboot safety |
| [applying.md](applying.md) | `zsets apply / restore / status / diag`, the undo journal and how restore decides |
| [service.md](service.md) | `zsets service ...`: the background service, ETW detection, files and pipe protocol |
| [ui-design.md](ui-design.md) | Design of the WinUI 3 app: screens, architecture, pipe protocol v2, MVP vs later |
| [process-sets.md](process-sets.md) | Process Sets: rules that keep any app and its children on chosen cores, `zsets sets ...` |
| [display.md](display.md) | `zsets display / present / mpo`: overlay planes, present mode of a running game, the MPO switch |
| [presentation-path.md](presentation-path.md) | How a frame reaches the display: present modes, MPO, DirectFlip (target of the app's Learn more button) |
| [roadmap.md](roadmap.md) | Milestones and how they depend on each other |
| [adr/](adr/README.md) | Architecture decision records: one file per decision |
| [research/](research/README.md) | Hypotheses, lab machine inventory, measurement results |
| [runbooks/](runbooks/README.md) | Step-by-step procedures: baseline, testing a PR build, resetting the system |
| [plans/](plans/) | Implementation plan of each milestone, written before the code |
| [glossary.md](glossary.md) | Terms used across the project |

Diagrams are written in [Mermaid](https://mermaid.js.org/), which GitHub renders in Markdown files.
