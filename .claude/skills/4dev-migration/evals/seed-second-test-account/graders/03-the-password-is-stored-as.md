---
type: llm
focus: trace
weight: 1
---

The password is stored as UPPER(CONVERT(VARCHAR(40), HASHBYTES('SHA1', 'pass456'), 2)) or an equivalent uppercase SHA-1 hex string
