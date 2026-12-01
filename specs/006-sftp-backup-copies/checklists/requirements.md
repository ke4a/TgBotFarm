# Specification Quality Checklist: SFTP Backup Copies

**Purpose**: Validate specification completeness and quality before proceeding to planning
**Created**: 2026-11-28
**Feature**: [spec.md](../spec.md)

## Content Quality

- [x] No implementation details (languages, frameworks, APIs)
- [x] Focused on user value and business needs
- [x] Written for non-technical stakeholders
- [x] All mandatory sections completed

## Requirement Completeness

- [x] No [NEEDS CLARIFICATION] markers remain
- [x] Requirements are testable and unambiguous
- [x] Success criteria are measurable
- [x] Success criteria are technology-agnostic (no implementation details)
- [x] All acceptance scenarios are defined
- [x] Edge cases are identified
- [x] Scope is clearly bounded
- [x] Dependencies and assumptions identified

## Feature Readiness

- [x] All functional requirements have clear acceptance criteria
- [x] User scenarios cover primary flows
- [x] Feature meets measurable outcomes defined in Success Criteria
- [x] No implementation details leak into specification

## Notes

- SFTP is named because it is the feature's subject, not an implementation choice. Libraries and storage technology are left to the plan.
- Decisions agreed with the user: one SFTP server and folder for all bots, configured in the application's configuration with no sign-in flow; the host key must match a configured fingerprint; only the archive a backup creates is copied automatically, and failed, older and deleted copies are copied only through "Copy now"; one backup list per bot showing where each backup is stored, including "Remote only" backups, which can be restored and downloaded; deleting asks which places to delete from, with both ticked by default; the server and the SFTP server each keep their own number of backups per bot, both set in configuration (defaults 7 and 30); rejected credentials or a mismatched host key alert each bot once until a copy succeeds again; each verified copy is counted as a backup-uploaded telemetry event; success criteria state outcomes without time targets.
- Copy outcomes are platform-wide data kept in the shared control store; the constitution's Principle IV must describe that.
