# WF04 supervised Web control

The WaterBench Web workspace can submit typed operator requests through the backend to its assigned Kiosk. The Kiosk still executes the existing supervised firmware workflow and records its original command journal. A cloud request, accepted operation or firmware ACK is not evidence of physical completion; the existing batch and media receipts remain the analytical evidence.

## Access and configuration

- Farm routes require the active `FarmAdministrator` assigned to the area. An actor's current access is checked again before delivery.
- Edge synchronization uses the existing `X-Kiosk-Key`, resolves the authenticated Kiosk, and accepts only its active station.
- The existing `EdgeSync:ControlDisabled` deployment lock is honored. The Kiosk must explicitly enable its remote operator capability and existing supervised control. Local operator secrets are never sent to Web clients.
- Apply `20261207010000_WaterBenchOperatorControl`, the additive migration for `WaterBenchControlSnapshots` and `WaterBenchOperatorCommands`, before deploying the endpoint. Existing calibration, AI, media and review tables are unchanged.

## Routes

`GET /api/areas/{areaId}/water-bench/control` returns the latest observed Kiosk `status`, `schedule`, configuration version, freshness and 30 recent requests. Both observation and receipt must be within 15 seconds to allow a new request. The snapshot is an authenticated observation, not an authoritative physical-state guarantee.

`POST /api/areas/{areaId}/water-bench/commands` accepts:

```text
requestId: UUID
stationId: UUID
expectedConfigurationVersion: integer
expectedConnectionId: UUID
expectedBootId: string or null
expectedBatchId: string or null
expectedPromptId: UUID or null
action: allowlisted string
reason: nonempty single-line text, at most 200 characters
id: channel 1..3 when applicable; otherwise 0
mask: selected channels 1..7 when applicable; otherwise 0
captureId: 1..65536 for image; otherwise 0
slotId: UUID for scheduleApprove; otherwise null
inspectionConfirmed: required for recovery; may attest an inspected batchReset/cleanReset
values: bounded unsigned integer array for profiles only
```

Actions are `manual`, `scheduled`, `scheduleApprove`, `route`, `confirm`, `optical`, `image`, `batchReset`, `batchStatus`, `cleanStatus`, `cleanStart`, `cleanRoute`, `cleanVerify`, `cleanReset`, `assayProfile`, `cleanProfile`, `recovery`, and `stop`. A synchronized schedule is approved by its actual slot ID; the Kiosk preserves its existing policy for direct scheduled commands.

For `assayProfile`, the array has 6 values for channels 1/3 or 7 for channel 2. The first two and final two are 1..10000; reagent values between them are 1..65535. `cleanProfile` has six values, with bounds `[1..10000, 1..10000, 0..60000, 1..10000, 1..10000, 1..5]`. These are transport bounds matching the existing Kiosk contract, not recommended operating settings. Enter the physically calibrated values; the server does not supply example dosing defaults.

Prompt confirmations bind to the exact prompt, action, channel and active batch; an image confirmation also binds its capture ID. The Kiosk checks these conditions again atomically when executing the request.

`POST /api/edge/water-bench/control-sync` receives `{stationId, configurationVersion, connectionId, bootId, observedAt, status, schedule, outcomes}`. Each outcome is `{requestId, status, message}`. The response envelope contains `{stationId, configurationVersion, receivedAt, commands, reconcileRequestIds}`. `commands` contains at most one newly claimed request; reconciliation IDs are read-only journal lookups and must never be executed.

## Delivery and recovery

Enqueue returns HTTP 202 with `pending`. The original request ID and exact body are idempotent within the station and actor. Reposting them returns the existing record; a different body or actor conflicts.

A request expires after 30 seconds if it has not been claimed. Synchronization locks the area and station, records `dispatched`, commits, and only then returns the command. A lost HTTP response does **not** put it back in the queue. The Kiosk journals before acting and reconciles recorded outcomes without replaying physical operations.

Outcomes distinguish `awaiting_ack`, `acknowledged`, `accepted`, `rejected`, `unknown_no_replay` and `expired`. `accepted` is local operation acceptance such as recovery or schedule approval; `acknowledged` requires the recorded firmware ACK. An unresolved delivery becomes `unknown_no_replay` after two minutes. A later genuine journal outcome may resolve that uncertainty, but never creates another delivery. STOP can supersede requests that have not been delivered; it remains a best-effort command, not a replacement for the physical stop.

Continue AI assessment, independent review and publication using the existing WaterBench results endpoints after the firmware/media evidence is complete.
