---
type: workflow
title: Spec-Kit Feature Workflow
description: Explains how the Claude-integrated Spec-Kit skills turn a feature request into reviewed specification, design, tasks, and implementation artifacts under repository-specific engineering constraints.
tags: [workflow, specification, planning, claude]
sources:
  - id: openwiki-source-055c2765f56cfbd359b77b16
    resource: repo://.claude/skills/speckit-clarify/SKILL.md
  - id: openwiki-source-2546a72bd7964eff7cce5081
    resource: repo://.claude/skills/speckit-implement/SKILL.md
  - id: openwiki-source-1b1cc38f65e78d0b3262a526
    resource: repo://.claude/skills/speckit-plan/SKILL.md
  - id: openwiki-source-f6feb7d8087fa06f5d574539
    resource: repo://.claude/skills/speckit-specify/SKILL.md
  - id: openwiki-source-8ee29793696eec3732fc827c
    resource: repo://.claude/skills/speckit-tasks/SKILL.md
  - id: openwiki-source-bf611f55bb46fd5596ad3bd2
    resource: repo://.specify/init-options.json
  - id: openwiki-source-d03cb7fff8a1d49113a3f2f8
    resource: repo://.specify/integration.json
  - id: openwiki-source-f17089be3159d4bbeef23285
    resource: repo://.specify/integrations/claude.manifest.json
  - id: openwiki-source-bff475d8fa855e3592cfedc2
    resource: repo://.specify/memory/constitution.md
  - id: openwiki-source-252e64dce506a922093c3e99
    resource: repo://.specify/scripts/bash/setup-plan.sh
  - id: openwiki-source-fdc84969879f97f5bd6fd061
    resource: repo://.specify/scripts/bash/setup-tasks.sh
  - id: openwiki-source-07a9298853095c847d0d8df0
    resource: repo://.specify/workflows/speckit/workflow.yml
  - id: openwiki-source-08bf245a62cea488b6187f5f
    resource: repo://specs/001-bot-lifecycle-controls/spec.md
  - id: openwiki-source-91da2af118227b9d02f83165
    resource: repo://specs/002-gif-data-single-collection/spec.md
  - id: openwiki-source-5a92a94c147ccfe1c8ecc8e6
    resource: repo://specs/003-admin-ui-language/spec.md
  - id: openwiki-source-a4df8b1fc95dc0cc231fa0a3
    resource: repo://specs/004-metrics-history-charts/contracts/metrics-contracts.md
  - id: openwiki-source-d94c932707b03630226f6f49
    resource: repo://specs/004-metrics-history-charts/plan.md
  - id: openwiki-source-ccff575050ff18b87e915443
    resource: repo://specs/004-metrics-history-charts/spec.md
  - id: openwiki-source-ea6f49f36bc2463e0587d91d
    resource: repo://specs/005-admin-bot-settings/contracts/bot-settings.md
  - id: openwiki-source-8a2a9f0b6bea351caf4e45af
    resource: repo://specs/005-admin-bot-settings/spec.md
  - id: openwiki-source-7b823663860a30d0ae2bc9b7
    resource: repo://specs/006-sftp-backup-copies/contracts/sftp-backup-copies.md
  - id: openwiki-source-ce94ad8c1f00c61842403d30
    resource: repo://specs/006-sftp-backup-copies/plan.md
  - id: openwiki-source-289baa52f07737669066b619
    resource: repo://specs/007-bot-profile-editing/spec.md
  - id: openwiki-source-f177f542f8b57dd19d07c8ee
    resource: repo://specs/008-admin-app-settings/spec.md
  - id: openwiki-source-cffdf9f5d3e199d7470744d8
    resource: repo://specs/009-star-donations/spec.md
  - id: openwiki-source-fe89420c2d016125886a2d4a
    resource: repo://specs/010-config-dialog/decisions.md
  - id: openwiki-source-b3583b80b5463a04102c470e
    resource: repo://specs/011-config-toggles/decisions.md
  - id: openwiki-source-43e69bc175fe2d08e29d1367
    resource: repo://specs/012-admin-action-history/decisions.md
generated: { by: "claude-code", at: "2026-12-23T15:45:10.934Z" }
verified:
  - by: openwiki/0.7.0
    at: 2026-12-25T10:08:50.044Z
---

# Spec-Kit Feature Workflow

## Integration and entrypoints

This repository initializes Spec-Kit for Claude Code. `.specify/init-options.json` and `.specify/integration.json` select the Claude integration (the only installed one) with POSIX shell scripts, enable AI skills, and use sequential feature numbering. The skills live under `.claude/skills/speckit-*/SKILL.md`; `.specify/integrations/claude.manifest.json` records those skill files, and `speckit.manifest.json` tracks the shared Spec-Kit scripts and templates.

The installed `/speckit-*` skills cover specification, clarification, planning, task generation, implementation, and supporting reviews such as checklist, analysis, and convergence. The declarative `.specify/workflows/speckit/workflow.yml` defines the full cycle as:

1. `/speckit-specify` creates or updates the feature specification.
2. A review gate requires approval of the specification.
3. `/speckit-plan` produces the technical plan and design artifacts.
4. A second review gate requires approval of the plan.
5. `/speckit-tasks` creates the ordered implementation task list.
6. `/speckit-implement` executes the tasks.

The workflow's gates explicitly stop when a review is rejected. `/speckit-clarify` is a separate skill intended to resolve ambiguity before planning; it is not an automatic step in the four-command workflow definition. Use it when the specification needs decisions clarified.

## Feature artifacts and helper scripts

Feature work is organized under `specs/<number>-<short-name>/`. Sequential numbering is configured in `.specify/init-options.json`; `/speckit-specify` creates `spec.md` from the active template and records the selected feature directory in `.specify/feature.json` for later steps.

The Bash helpers share path and template resolution logic in `.specify/scripts/bash/common.sh`. `check-prerequisites.sh` reports the active feature directory and available artifacts; `setup-plan.sh` resolves the specification, feature directory, and plan template; `setup-tasks.sh` requires both `spec.md` and `plan.md` and supplies the available design documents to task generation.

The expected progression is a user-oriented `spec.md`, then `plan.md` with supporting research, data model, contracts, and a feature validation `quickstart.md`, followed by dependency-ordered `tasks.md`. Implementation reads the spec and plan, checks any requirements checklists, respects task dependencies, and validates against the feature design. The existing [Bot Lifecycle Controls](../../specs/001-bot-lifecycle-controls/spec.md), [GIF Data Single Collection](../../specs/002-gif-data-single-collection/spec.md), [Admin UI Language](../../specs/003-admin-ui-language/spec.md), [Metrics History and Charts](../../specs/004-metrics-history-charts/spec.md), [Admin-Managed Bot Settings](../../specs/005-admin-bot-settings/spec.md), [SFTP Backup Copies](../../specs/006-sftp-backup-copies/spec.md), [Bot Profile Editing](../../specs/007-bot-profile-editing/spec.md), [Admin-Managed App Settings](../../specs/008-admin-app-settings/spec.md), [Star Donations and Payment Support](../../specs/009-star-donations/spec.md), [Config Dialog](../../specs/010-config-dialog/spec.md), [Config Toggles](../../specs/011-config-toggles/spec.md), and [Admin Action History](../../specs/012-admin-action-history/spec.md) features illustrate the specification, requirements checklist, design, contract, validation, and task artifacts. The metrics feature's design is implemented as described in [Metrics and Observability](../operations/observability.md); its `contracts/metrics-contracts.md` records the interfaces, instruments, registration, links and monitoring-service contract the code and dashboard share. The bot settings feature is implemented as described in [Bot Settings](../architecture/bot-settings.md); its `contracts/bot-settings.md` records the settings service, dashboard, incoming update endpoint, logging and configuration contracts. The SFTP backup copies feature is implemented as described in [SFTP Backup Copies](../integrations/sftp-backup-copies.md); its `contracts/sftp-backup-copies.md` records the core services (status, store, copy status, copy queue, catalog and backup services), configuration, dashboard, and log and alert contracts. The config dialog and toggles are implemented as described in [Bot Runtime Lifecycle](../architecture/bot-runtime.md#config-dialog), and the action history as described in [Admin Action History](../architecture/admin-history.md); its contracts cover recording and the History page. A feature's `decisions.md` records, per phase, implementation decisions the plan did not cover and how review findings were resolved.

## Repository engineering constraints

The project constitution in `.specify/memory/constitution.md` (version 1.4.0) governs generated plans and implementation decisions. It requires preserving the host/core/shared-UI/bot ownership boundaries; loading settings through the .NET configuration and options pipeline, which may fill options from a store-backed service as long as stored credentials are encrypted at rest; protecting credentials and production access; adding behavior-focused tests that substitute for MongoDB and Telegram, keeping each bot's persistence in its own database, with only two shared exceptions (the Identity database for operator accounts and `BotFarmControl` for per-bot control data such as enabled state and settings and for platform-wide data such as the status of backup copies; it holds no bot business data and is outside per-bot backups), providing a scheduled daily backup that is on by default and may be turned off (the dashboard must then say no automatic backups are made) with a configurable per-bot server retention that defaults to seven archives, and maintaining operational recovery paths. Principle VI asks for the simplest design that meets the spec: specs state outcomes rather than mechanisms, a plan that goes beyond the simplest design says why in its constitution check, no code is added for states reachable only by hand-edited data, tampering or misuse, and reviewers name how each edge case happens in normal operation and flag over-engineering. It explicitly excludes live Telegram, MongoDB, and webhook endpoints from routine automated tests. See [Testing Strategy](../testing/strategy.md) for the existing test projects and [System Overview](../architecture/system-overview.md) for project boundaries.

Templates under `.specify/templates/` provide the structure for specifications, plans, tasks, checklists, and the constitution. The planning skills also load the constitution and evaluate its constraints as part of the design process.
