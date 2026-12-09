---
description: Code review of this branch (or of uncommitted work) by DeepSeek, then check its findings
argument-hint: "[-Uncommitted] [-Base <ref>] [-Model deepseek-reasoner]"
---
Run `pwsh scripts/deepseek-review.ps1 $ARGUMENTS` (needs the DEEPSEEK_API_KEY environment variable; if it is missing, tell the developer how to set it and stop).

Then read the saved review file (path printed at the end) and check every finding against the real code: open the file and line, decide whether it is a real problem, and report in Serbian a short table: finding, DeepSeek's severity, your verdict (tačno / netačno / delimično) with one line why. Do not change code unless the developer asks for it.
