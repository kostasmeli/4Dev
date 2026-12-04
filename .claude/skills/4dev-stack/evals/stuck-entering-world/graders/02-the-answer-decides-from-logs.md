---
type: llm
focus: trace
weight: 1
---

The answer decides between server and client using the logs: if mapsvr logged "Char <id> live on map" it points at the client and does not recommend restarting or resetting servers; only without that line does it give the topology fix (configure-local-server.ps1, importer, restart loginsvr and patchsvr)
