# GoldenMile — agent instructions

## Shared project context

- These are the shared instructions for Claude Code and Codex. Start navigation at [Project map](Docs/ProjectMap.md); read only the documents and code relevant to the task.
- Keep this file focused on rules. System details belong in the linked architecture, system documents and reference catalogs.
- Read the relevant sections of [Docs/Architecture.md](Docs/Architecture.md), relevant [Docs/Decisions/](Docs/Decisions/) documents and the affected code before changing a system. Verify documentation against the current implementation.
- When making significant architecture or pipeline changes, update the shared documentation.

## User preferences

- Respond in Russian. Write code, identifiers, comments and commit messages in English.
- Never commit or push unless the user explicitly requests it. When requested, use `main` and `git push origin main` unless the user specifies another branch. Leave other changes in the working tree untouched.

## Project rules

- Unity project: use the editor version in [ProjectSettings/ProjectVersion.txt](ProjectSettings/ProjectVersion.txt). Do not hand-edit generated `.sln` or `.csproj` files.
- Preserve asset GUIDs: move assets together with their `.meta` files, preferably through Unity.
- Use the new Input System. Buttons use Input Action callbacks; only continuous values such as movement, look and held sprint may be read each frame. See [Docs/Decisions/0002-event-driven-input.md](Docs/Decisions/0002-event-driven-input.md).
- Use client-server networking, not distributed authority (it only works through Unity's hosted service). Gameplay state is server-authoritative; retain the documented owner authority for player movement and animation. Access connection backends through [IConnectionService](Assets/Scripts/Networking/IConnectionService.cs) / `Connection.Service`.
- Keep systems modular and reuse existing interfaces and utilities. Read [.claude/skills/game-architect/SKILL.md](.claude/skills/game-architect/SKILL.md) for architecture work.
- Town content must support future generation: use the town plan, module kit and assembler, with deterministic seeds. Keep planning and assembly runtime-compatible and free of `UnityEngine.Random`. Do not manually edit the generated town scene; use its builder.

## Blender and character work

- Blender executable: `D:\Distr\Blender\blender.exe`; use background mode for scripts. Reuse the import, rigging and export scripts in [Art/Blender/](Art/Blender/) listed in [Blender scripts](Docs/Reference/Blender.md).
- Clean every imported or generated model before use: merge duplicate vertices, remove loose geometry and degenerate faces, fill holes, recalculate normals and save the cleaned result. Reuse [Art/Blender/mesh_cleanup.py](Art/Blender/mesh_cleanup.py) and report cleanup results.
- Before rigging, changing weights, importing animations or fixing retargeting, read [.claude/skills/character-pipeline/SKILL.md](.claude/skills/character-pipeline/SKILL.md). Preserve X Bot as the source avatar for Mixamo clips and rebuild character avatar T-poses from the model on import.
- Export the town through [Art/Blender/export_town_fbx.py](Art/Blender/export_town_fbx.py); its axis and hierarchy fixes are required.

## Verification and tools

- Prefer the installed `unity` CLI pipeline for interacting with an open editor, recompiling, evaluating scripts and capturing the game view. Inspect command availability before relying on it.
- Check for unsaved scene changes before invoking scene builders. Do not discard the user's editor changes.
- Run relevant compilation and gameplay checks for the change. Character changes also require the retargeting check and visual inspection. State clearly what was verified and what still needs a manual check.
- Use Unity batch mode only when the project is not locked by an open editor. Do not close the user's editor without permission.
- Treat Claude-specific browser tooling and remembered automation limitations as historical context: verify tools available in the current session.

## Existing Claude memory

Project memory was reviewed at `C:\Users\maxan\.claude\projects\D--Projects-GoldenMile\memory\MEMORY.md`. Its durable user preferences and project constraints are captured above; consult the linked files there for historical context when needed. This file and shared repository documentation are the portable source of instructions for future Codex sessions.

## Documentation maintenance

- When a change alters behavior, configuration, authority, assets, commands or verification, update the affected documentation in the same change. Fix stale descriptions you find along the way.
- One home per fact, no copies: system behavior in Docs/Systems, boundaries and dependencies in Architecture, files and builders in Docs/Reference, workflows in Development, significant decisions in a new ADR. Keep ProjectMap a short router; touch it only when navigation or the system list changes.
- A new, moved or removed script, scene, Blender helper, prefab folder or GoldenMile menu item gets its catalog entry. Use relative Markdown links with file extensions. Keep historical ADRs; mark superseded ones with a link to the replacement.
- After adding files or changing the docs' structure, run GoldenMile > Check Project Map (or [Tools/VerifyProjectDocs.cs](Tools/VerifyProjectDocs.cs)).
- The Obsidian vault is [Docs](Docs/); do not copy source files into it.
