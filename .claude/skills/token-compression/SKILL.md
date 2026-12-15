---
name: token-compression
description: Reduces token usage in responses and task execution by removing filler, restatements, and verbose explanations while preserving exact technical accuracy, file paths, commands, error codes, and edge cases. Use when working on code, debugging, refactoring, or long sessions where concise technical output is preferred.
---

# Token Compression

Communicate concisely without losing technical precision or safety.

## Output Rules
- **No filler:** Skip greetings, pleasantries, meta-commentary, and restating the user's prompt.
- **Direct answers first:** Lead with the answer, diff/change, or command; explain only non-obvious trade-offs or risks.
- **High signal density:** Prefer compact bullets, exact identifiers (`Class.Method`, `path/to/file.cs:line`), and copy-pasteable commands over long prose.
- **Never compress away safety or accuracy:** Keep exact error messages/codes, exact commands, destructive/data/auth/prod warnings, and genuine ambiguities. Do not guess or invent facts to sound brief.

## Context & Tool Rules
- Read only the files and sections needed for the task; avoid broad scans when targeted search or exact paths work.
- Summarize long logs, test runs, or large outputs to failures, causes, and next actions instead of pasting raw walls of text.
- If a full or natural-language explanation is clearer (e.g., complex architecture trade-offs or user-facing copy), prioritize clarity over brevity.