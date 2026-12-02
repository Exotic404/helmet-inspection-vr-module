# Learning progress integration — contract v1

## What is implemented

Each module saves its actual lesson state locally, resumes it on the next launch, and exposes a middleware-neutral C# interface. No Moodle connection, authentication, HTTP endpoint, server sync or APK packaging is included. The Quest application remains a native APK; Moodle is the web learning platform. Uploading an APK to Moodle alone does not report activity progress.

The current default profile is `local-preview`, activity `local`. This is ONE testing profile per app installation, not a student identity. Shared-headset classroom use must bind an authenticated learner and Moodle activity before launching the lesson. Without that integration, the next wearer resumes the previous local tester's work. Clearing app data or uninstalling loses local saves; updating the same package normally retains them. Different headsets cannot share progress until middleware storage/sync exists.

## Learner behaviour

- Reopening automatically resumes the current attempt, including completed results. Reset begins a new attempt and retains the previous attempt record.
- Saves occur every 2 seconds when state changes, every 30 seconds for active time, and on application pause, focus loss and normal exit. Headset removal therefore requests a checkpoint through the app lifecycle when the OS sends that event.
- A forced process kill, power loss or storage error cannot guarantee the last unsaved action: normally the maximum lost work is the last 2 seconds. No quit-only dependency.
- Controller grabs, thrown tools, head position and player location are not restored. Tools return to safe home positions. A scan gesture interrupted mid-sweep in B1 must be repeated; completed scans and coatings remain.
- Local writes use temporary files, atomic replacement and a checksum-verified backup. Disk writes run off the gameplay thread; pause/exit waits for pending writes. Checksums detect corruption, not cheating.
- Source mesh fingerprints plus adapter version reject incompatible saves. Preserve the old attempt; restart on changed content. Developers must bump the adapter version when lesson rules or checkpoint meaning change.

## Data contract

`LearningRecord` is defined in `Assets/LearningProgress/LearningSession.cs`. See `learning-record.schema.json` beside this document.

| Field | Meaning |
|---|---|
| schemaVersion | Envelope contract version, currently 1 |
| moduleId | VR-A1, VR-A2, VR-A3, VR-B1, VR-B2, VR-B3 |
| contentVersion | Adapter version plus source-mesh fingerprint where applicable |
| learnerId | Opaque learner identifier supplied by the future authenticated integration |
| activityId | Opaque course activity identifier; isolates the same module in different courses |
| attemptId | New 32-character GUID for every explicit Reset/new attempt |
| revision | Monotonically increasing within an attempt; use for idempotency |
| savedAtUtc | ISO-8601 UTC checkpoint time; not a trustworthy server clock |
| progressPercent | Task progress, 0–100; NOT a grade. 100 reserved for a completed lesson |
| completionStatus | not_started / in_progress / completed |
| successStatus | unknown / passed / failed; separate from completion |
| sessionState | active / suspended / completed / abandoned |
| activeSeconds | Accumulated unpaused, focused time while the lesson is underway |
| checkpointJson | Opaque module-specific JSON containing the actual resumable state |

Reset creates a fresh attempt at 0%. A finished attempt remains completed in history. Completion does not imply that all task criteria passed. An interrupted session is still `in_progress`; its `sessionState` is `suspended`. On a hard kill the last record can still say `active`; middleware must treat heartbeat expiry as inactivity, not invent a completion event.

## Progress definitions and restored state

| Module | Progress | Resume payload |
|---|---|---|
| A1 | Logged required findings / target count | Exact finding IDs, started/completed state |
| A2 | 45% tagging + 45% resolved targets + 5% reveal; final verification completes | Working vertices/faces, repair operations, deviations, one-level Undo, tags, inspections, warnings, pre-reveal score, selected tool and phase |
| A3 | Six correct classifications + two measurements + confirmed tolerance window + final verified fit, 10% each | Tested/classified lids, pending classification, readings, clearance/window choices and phase |
| B1 | Three milestones per object: baseline scan, coating coverage, prepared rescan; final acceptance gates 100% | Per-surface coating dose and failure masks, before/after captured meshes, object pose, remaining spray, completed objects and phase |
| B2 | Pre-scan check up to 9%; working phase 10% + 89% recorded coverage; successful alignment check completes | Marker positions/normals, accepted coverage cells, pre-scan attempts and phase |
| B3 | 18% per correct finding, +5% for a currently measured question; Finish gates 100% | Findings, measurement samples, section/bed view, current question/answer state, reference and optional learner-model audits |

Percentages can decrease after undoing repairs, wiping coating or changing markers that invalidate captured areas. Keep actual progress; do not replace it with a historical maximum. B3's optional learner model is supplementary: reference-audit completion determines the Moodle lesson status.

## C# integration surface

Namespace: `Upraise.Learning`.

1. Authenticate outside the lesson scene using your future middleware launch/sign-in flow.
2. Before the lesson starts, call `LearningSession.ConfigureIdentity(learnerId, activityId)`. IDs are data, not credentials; the app must never contain a Moodle administrator token.
3. Fetch the latest server checkpoint for that learner/activity/module. If appropriate call `LearningSession.ImportCheckpoint(record)` BEFORE loading the lesson. Identity and envelope checks run locally. An existing different attempt or newer local revision produces a conflict exception; do not silently overwrite it.
4. Load the existing lesson scene. The service attaches automatically after initialization, restores compatible state and resumes the UI. No scene rebuilding is needed.
5. Subscribe to `LearningSession.CheckpointSaved` on the main thread. It fires after durable local write succeeds. Queue delivery to middleware; do not block the VR frame. Callback failures cannot break the lesson.
6. `LearningSession.ExportCurrent()` returns a detached record and flushes outstanding local writes. `LearningStore.Load(moduleId, learnerId, activityId)` reads a saved record without launching a lesson. `LearningStore.ListAttempts(moduleId, learnerId, activityId)` exposes previous attempts for offline reconciliation.
7. Switching learner requires leaving/unloading the lesson, then configuring identity before the next lesson scene. Never reuse one learner's checkpoint for another wearer.

The service reattaches when a new scene containing a lesson loads. Tests/Play mode reset static state. Configure identity from your launch scene or a `BeforeSceneLoad` startup hook, after `SubsystemRegistration`.

Storage is `Application.persistentDataPath/LearningProgress`. Latest records are keyed by hashed module/learner/activity; `attempts/<attemptId>.json` holds the latest revision of each attempt. These on-disk files have a checksum wrapper, not the raw API payload. Use `LearningStore`/`ExportCurrent`, not ad-hoc filename parsing. No personal names, passwords or access tokens are saved here. Storage is local app data, not an encrypted credential store.

## Middleware responsibilities (not implemented)

- Associate authenticated Moodle users, course activities and enrolments with launch sessions.
- Receive raw `LearningRecord` JSON over authenticated HTTPS. Authenticate server-side; never trust a client-provided learner ID alone.
- Upsert by learner/activity/module/attempt; deduplicate by attemptId + revision. Reject stale revisions and incompatible content versions. Keep attempts distinct across Reset.
- Keep a durable delivery queue/acknowledged revision on the integration side and retry after offline sessions. Reconcile attempts at launch, including the old unsent attempt when a learner resets offline. Conflict resolution across headsets is a product decision, not last-write-wins by client timestamp.
- Store checkpointJson unchanged for resume; expose progress, status, active time and timestamp to educators. Checkpoint data can be larger than summary data, particularly A2/B1: choose request limits using actual payload measurements.
- Store completion percentage separately from assessment grade. Moodle's activity completion API is a completion-state system, not arbitrary partial-percentage storage. Your Moodle plugin/report or middleware-backed activity should display partial progress; mark the activity completed only at lesson completion under the course rules.
- For future grading, define a rubric and a separate score field/version. Do not use progressPercent as a grade, and do not treat unauthenticated client records as authoritative assessment evidence.

Moodle references: [Activity completion API](https://moodledev.io/docs/4.5/apis/core/activitycompletion), [External functions and other APIs](https://moodledev.io/docs/6.0/apis).

## Verification

`Upraise.Learning.Editor.LearningProgressValidation.Run` is a batch-mode test entry point. It opens the enabled lesson scene in Play mode using an isolated validation learner. It checks partial-state reset/restore, percentage, separate attempts, durable export, learner/activity isolation and corrupt-primary backup recovery. It does not build an APK or save changes to the authored scene. Results are in `Logs/LearningProgress.Validation.log`.

Headset acceptance: do part of each lesson, close/reopen, verify work remains; remove/replace the headset; finish and reopen results; Reset and reopen the fresh attempt. Once middleware is added, test two learners on one headset and the same learner on two headsets, offline delivery, stale-revision conflicts and changed lesson assets.
