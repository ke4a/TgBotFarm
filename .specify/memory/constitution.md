<!--
Sync Impact Report
Version change: 1.3.0 → 1.4.0
Modified principles: none
Added sections:
  VI. Simplest Design That Meets the Spec (new principle)
Modified sections:
  Development Workflow (plans state why a design exceeds the simplest one; reviewers check for
  over-engineering)
Removed sections: none
Follow-up TODOs: none
-->

# BotFarm Constitution

## Core Principles

### I. Preserve Layered Ownership

Keep host, reusable core services, shared UI, and bot responsibilities distinct. Register
bot-specific services through the established named/keyed service patterns so one bot's runtime
state and dependencies cannot leak into another's. New project references or cross-layer
responsibilities MUST have a documented reason.

### II. Secure Configuration and Access

Load settings through the established .NET configuration and options pipeline. Settings MAY reach
readers as options filled from a store-backed service; credentials stored that way MUST be
encrypted at rest. Keep credentials out of tracked files, logs, documentation, and test fixtures.
Development-only authentication shortcuts MUST NOT be enabled in production; production endpoints
MUST retain their configured access controls. This protects bot tokens, API keys, and operator
accounts across environments.

### III. Behavior-Focused Automated Tests

Changes MUST add or update focused tests for their observable behavior in the existing test
projects. Tests MUST use substitutes for Telegram, MongoDB, and other deployed services rather
than requiring live external resources. Add integration coverage when a shared contract or
service boundary changes; keep routine tests deterministic and independently runnable.

### IV. Isolate and Protect Persistent Data

Keep each bot's persisted data isolated in its own MongoDB database. Two shared databases are
explicit exceptions: the Identity database for operator accounts, and the BotFarmControl database
for platform control data about each bot, such as its enabled state and settings, and for
platform-wide data, such as the status of backup copies. Control data
MUST NOT include bot business data and is not part of per-bot backups or restores. Data changes
and cache invalidation MUST preserve these ownership boundaries. Backup and restore behavior MUST
remain recoverable: restore operations pause affected webhooks and process collections in a
controlled manner.

### V. Operable and Recoverable Services

Services MUST provide useful health signals and actionable operational logs without exposing
secrets. Background work and shutdown MUST respect the host lifecycle. Changes to backup, health,
or deployment behavior MUST preserve a documented recovery path and be validated against the
operator workflow.

### VI. Simplest Design That Meets the Spec

Specs MUST state outcomes, not mechanisms. Designs MUST be the simplest that meet the spec; a plan
whose design exceeds the simplest one MUST state why in its constitution check. Code MUST NOT be
added for states reachable only by editing data by hand, tampering, or misuse. Every type, layer,
and abstraction is a maintenance cost, and defensive code for states that cannot happen in normal
operation grows that cost without protecting users.

## Additional Constraints

- Preserve the established .NET solution structure and service-registration conventions. Add a
  runtime dependency only when it solves a demonstrated need and its operational cost is understood.
- Production containers run as non-root. Persistent backup archives require durable mounted storage.
- Provide a scheduled daily backup that is on by default and that administrators may turn off, and
  a configurable per-bot retention that defaults to seven archives on the server. While the daily
  backup is off, the dashboard MUST show that no automatic backups are made. A change to the
  defaults documents the recovery and storage impact.
- Do not test against live Telegram, MongoDB, or webhook endpoints as part of the routine automated
  test suite; validate deployed integrations through their separate operational procedures.

## Development Workflow

- Before implementation, identify the owning project and relevant behavior tests. Keep changes at
  the narrowest layer that owns the behavior.
- Before review, run the narrowest relevant tests and build checks. Reviewers MUST check that the
  change respects these principles and that failures or skipped validation are reported. For
  each edge case, a reviewer names how it happens in normal operation; cases only reachable by
  hand-edited data, tampering, or misuse are noted without code. Reviewers flag over-engineering
  and suggest removals as well as additions.
- Changes affecting persisted data, external contracts, authentication, or deployment MUST include
  compatibility, migration, or rollback considerations appropriate to the risk.

## Governance

This constitution governs new and changed work. Amendments MUST be proposed as a reviewed change
to this file with rationale and impact. Changes to data, protocol, or deployment requirements MUST
include a compatibility or migration plan. During normal review, authors and reviewers MUST verify
compliance with the principles relevant to the change; any exception requires explicit rationale,
scope, mitigation, and approval in the change review.

Version this constitution using Semantic Versioning: MAJOR for incompatible principle changes or
removals, MINOR for new principles or materially expanded requirements, and PATCH for clarifying
or non-semantic edits. Update the last-amended date for every amendment; the ratification date is
the original adoption date and remains unchanged.

**Version**: 1.4.0 | **Ratified**: 2026-10-05 | **Last Amended**: 2026-12-10
