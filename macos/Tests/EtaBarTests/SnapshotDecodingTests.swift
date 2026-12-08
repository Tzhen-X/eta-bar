import EtaBarCore
import Foundation
import Testing

@Suite("Snapshot schemaVersion 1 Decoding")
struct SnapshotDecodingTests {
    @Test("Decodes full schemaVersion 1 snapshot matching core/src/snapshot.mjs")
    func decodesFullSnapshotContract() throws {
        let json = """
        {
          "schemaVersion": 1,
          "generatedAt": "2026-12-06T08:00:00.000Z",
          "tasks": [
            {
              "id": "task-123",
              "source": "merged",
              "title": "auth-refactor",
              "agent": "antigravity",
              "status": "working",
              "percent": 55,
              "percentSource": "mcp",
              "stage": "Running test suite",
              "eta": {
                "label": "~3-6m",
                "minMinutes": 3,
                "maxMinutes": 6,
                "confidence": "medium",
                "scopeExpanded": false
              },
              "stalled": false,
              "stalledForMs": 0,
              "elapsedMs": 142000,
              "startedAt": "2026-12-06T07:57:38.000Z",
              "updatedAt": "2026-12-06T07:59:50.000Z",
              "needsAttention": false,
              "seenByUser": null,
              "subagents": [
                {
                  "id": "sub-1",
                  "title": "test-runner",
                  "agent": "subagent",
                  "status": "working",
                  "percent": 70,
                  "etaLabel": "~1-3m",
                  "startedAt": "2026-12-06T07:58:00.000Z",
                  "updatedAt": "2026-12-06T07:59:48.000Z"
                }
              ],
              "planSteps": [
                {
                  "id": "step-1",
                  "text": "Run unit tests",
                  "status": "in_progress",
                  "durationMs": 42000
                }
              ],
              "cwd": "/workspace/auth-service",
              "threadId": "thread-abc"
            },
            {
              "id": "task-stalled",
              "source": "t3",
              "title": "run-e2e-suite",
              "agent": "codex",
              "status": "working",
              "percent": null,
              "percentSource": "none",
              "stage": null,
              "eta": {
                "label": "stalled",
                "minMinutes": null,
                "maxMinutes": null,
                "confidence": "stalled",
                "scopeExpanded": true
              },
              "stalled": true,
              "stalledForMs": 245000,
              "elapsedMs": 400000,
              "startedAt": "2026-12-06T07:53:20.000Z",
              "updatedAt": "2026-12-06T07:55:55.000Z",
              "needsAttention": true,
              "seenByUser": false,
              "subagents": [],
              "planSteps": [],
              "cwd": null,
              "threadId": "thread-def"
            }
          ]
        }
        """

        let snapshot = try SnapshotWatchClient.decodeSnapshot(from: Data(json.utf8))
        #expect(snapshot.schemaVersion == 1)
        #expect(snapshot.tasks.count == 2)

        let first = snapshot.tasks[0]
        #expect(first.id == "task-123")
        #expect(first.source == .merged)
        #expect(first.status == .working)
        #expect(first.percent == 55)
        #expect(first.percentSource == .mcp)
        #expect(first.eta.label == "~3-6m")
        #expect(first.eta.minMinutes == 3)
        #expect(first.eta.maxMinutes == 6)
        #expect(first.eta.confidence == .medium)
        #expect(first.eta.scopeExpanded == false)
        #expect(first.seenByUser == nil)
        #expect(first.subagents.count == 1)
        #expect(first.subagents[0].rightReadout == "70%")
        #expect(first.planSteps.count == 1)
        #expect(first.cwd == "/workspace/auth-service")
        #expect(first.threadId == "thread-abc")

        let second = snapshot.tasks[1]
        #expect(second.stalled == true)
        #expect(second.stalledForMs == 245_000)
        #expect(second.stalledReadout == "Stalled 4m")
        #expect(second.compactReadout == "Stalled 4m")
        #expect(second.eta.scopeExpanded == true)
        #expect(second.seenByUser == false)
        #expect(second.needsAttention == true)
    }

    @Test("Decodes all six schemaVersion 1 task statuses")
    func decodesAllStatuses() throws {
        let statuses: [(String, TaskStatus)] = [
            ("working", .working),
            ("waiting_user", .waitingUser),
            ("waiting_background", .waitingBackground),
            ("done", .done),
            ("failed", .failed),
            ("interrupted", .interrupted),
        ]

        for (raw, expected) in statuses {
            let decoded = try JSONDecoder().decode(TaskStatus.self, from: Data("\"\(raw)\"".utf8))
            #expect(decoded == expected)
        }
    }

    @Test("Decodes fractional percents, rejects non-v1 schemas, and advances live stall readouts")
    func decodesFractionalPercentsRejectsUnsupportedSchemaAndAdvancesStall() throws {
        let json = """
        {
          "schemaVersion": 1,
          "generatedAt": "2026-12-06T08:00:00.000Z",
          "tasks": [
            {
              "id": "task-frac",
              "source": "mcp",
              "title": "chunk-upload",
              "agent": "codex",
              "status": "working",
              "percent": 33.5,
              "percentSource": "mcp",
              "stage": "Uploading",
              "eta": {
                "label": "stalled",
                "minMinutes": null,
                "maxMinutes": null,
                "confidence": "stalled",
                "scopeExpanded": false
              },
              "stalled": true,
              "stalledForMs": 180000,
              "elapsedMs": 240000,
              "startedAt": "2026-12-06T07:56:00.000Z",
              "updatedAt": "2026-12-06T07:57:00.000Z",
              "needsAttention": true,
              "seenByUser": null,
              "subagents": [
                {
                  "id": "sub-frac",
                  "title": "worker-1",
                  "agent": "subagent",
                  "status": "working",
                  "percent": 66.6
                }
              ],
              "planSteps": []
            }
          ]
        }
        """

        let snapshot = try SnapshotWatchClient.decodeSnapshot(from: Data(json.utf8))
        let task = try #require(snapshot.tasks.first)
        #expect(task.percent == 33.5)
        #expect(task.clampedPercent == 34)
        #expect(task.subagents.first?.clampedPercent == 67)
        #expect(task.subagents.first?.rightReadout == "67%")

        let generatedAt = try #require(snapshot.generatedDate)
        #expect(task.stalledReadout(relativeTo: generatedAt, snapshotGeneratedAt: generatedAt) == "Stalled 3m")
        let twoMinutesLater = generatedAt.addingTimeInterval(120)
        #expect(task.stalledReadout(relativeTo: twoMinutesLater, snapshotGeneratedAt: generatedAt) == "Stalled 5m")
        #expect(task.compactReadout(relativeTo: twoMinutesLater, snapshotGeneratedAt: generatedAt) == "Stalled 5m")

        let oneHourLater = generatedAt.addingTimeInterval(57 * 60)
        #expect(task.stalledReadout(relativeTo: oneHourLater, snapshotGeneratedAt: generatedAt) == "Stalled 1h")
        let twoHoursFifteenLater = generatedAt.addingTimeInterval(132 * 60)
        #expect(task.stalledReadout(relativeTo: twoHoursFifteenLater, snapshotGeneratedAt: generatedAt) == "Stalled 2h15m")
        #expect(task.compactReadout(relativeTo: twoHoursFifteenLater, snapshotGeneratedAt: generatedAt) == "Stalled 2h15m")
        #expect(task.stalledReadout(relativeTo: twoHoursFifteenLater, snapshotGeneratedAt: generatedAt, language: .simplifiedChinese) == "停滞 2h15m")
        #expect(task.compactReadout(relativeTo: twoHoursFifteenLater, snapshotGeneratedAt: generatedAt, language: .simplifiedChinese) == "停滞 2h15m")

        #expect(AppLanguage.system.resolve(preferredLanguages: ["zh-Hans-CN"]) == .simplifiedChinese)
        #expect(AppLanguage.system.resolve(preferredLanguages: ["zh-TW"]) == .simplifiedChinese)
        #expect(AppLanguage.system.resolve(preferredLanguages: ["en-US"]) == .english)
        #expect(AppLanguage.simplifiedChinese.resolve(preferredLanguages: ["en-US"]) == .simplifiedChinese)
        #expect(AppLanguage.english.resolve(preferredLanguages: ["zh-Hans-CN"]) == .english)

        let zhWaitTask = TaskSnapshot(id: "w1", title: "wait", status: .waitingUser, updatedAt: "2026-12-06T07:59:48.000Z")
        #expect(zhWaitTask.compactReadout(relativeTo: nil, snapshotGeneratedAt: nil, language: .simplifiedChinese) == "待确认")
        #expect(zhWaitTask.waitingReason(in: .simplifiedChinese) == "需要确认")
        #expect(zhWaitTask.relativeAgeLabel(relativeTo: generatedAt, language: .simplifiedChinese) == "12秒前")
        let zhEstimating = TaskSnapshot(id: "est", title: "est", status: .working, eta: EtaEstimate(label: "estimating"))
        #expect(zhEstimating.compactReadout(relativeTo: nil, snapshotGeneratedAt: nil, language: .simplifiedChinese) == "估算中")

        let unsupportedJson = """
        { "schemaVersion": 2, "generatedAt": "2026-12-06T08:00:00.000Z", "tasks": [] }
        """
        #expect(throws: SnapshotClientError.unsupportedSchemaVersion(2)) {
            try SnapshotWatchClient.decodeSnapshot(from: Data(unsupportedJson.utf8))
        }
    }
}
