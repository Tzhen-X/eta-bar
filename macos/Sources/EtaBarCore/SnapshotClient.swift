import Foundation

/// Incrementally splits NDJSON output lines from a chunked byte stream.
public struct NDJSONLineBuffer: Sendable {
    private var remainder = Data()

    public init() {}

    public mutating func append(_ chunk: Data) -> [Data] {
        guard !chunk.isEmpty else { return [] }
        remainder.append(chunk)
        var lines: [Data] = []

        while let newlineIndex = remainder.firstIndex(of: 0x0A) {
            let lineData = remainder.subdata(in: remainder.startIndex..<newlineIndex)
            remainder.removeSubrange(remainder.startIndex...newlineIndex)
            if !lineData.isEmpty {
                lines.append(lineData)
            }
        }
        return lines
    }

    public mutating func flushRemaining() -> Data? {
        guard !remainder.isEmpty else { return nil }
        let data = remainder
        remainder.removeAll(keepingCapacity: false)
        return data
    }
}

/// Streams `schemaVersion: 1` snapshots from `eta-bar watch --interval-ms <n>`,
/// falling back cleanly to periodic `eta-bar snapshot --json` polling if `watch` fails,
/// and guarantees child process termination on `stop()`.
public final class SnapshotWatchClient: @unchecked Sendable {
    private let command: CliCommand
    private let intervalMs: Int
    private let stallThresholdMs: Int?
    private let environment: [String: String]
    private let stateLock = NSLock()

    private var activeProcesses: [ObjectIdentifier: Process] = [:]
    private var fallbackTask: Task<Void, Never>?
    private var isStopped = false

    public init(
        command: CliCommand,
        intervalMs: Int = 1000,
        stallThresholdMs: Int? = nil,
        environment: [String: String] = ProcessInfo.processInfo.environment
    ) {
        self.command = command
        self.intervalMs = max(250, intervalMs)
        self.stallThresholdMs = stallThresholdMs.map { max(1000, $0) }
        self.environment = environment
    }

    deinit {
        stop()
    }

    public func snapshots() -> AsyncStream<EtaSnapshot> {
        AsyncStream { continuation in
            continuation.onTermination = { [weak self] _ in
                self?.stop()
            }
            self.startWatchLoop(yieldingTo: continuation)
        }
    }

    public func stop() {
        let processesToStop: [Process]
        let taskToCancel: Task<Void, Never>?

        stateLock.lock()
        isStopped = true
        processesToStop = Array(activeProcesses.values)
        activeProcesses.removeAll()
        taskToCancel = fallbackTask
        fallbackTask = nil
        stateLock.unlock()

        taskToCancel?.cancel()

        for process in processesToStop {
            if let pipe = process.standardOutput as? Pipe {
                pipe.fileHandleForReading.readabilityHandler = nil
            }
            if process.isRunning {
                process.terminate()
            }
        }
    }

    private final class LockedPipeData: @unchecked Sendable {
        private let lock = NSLock()
        private var stdout = Data()
        private var stderr = Data()

        func setStdout(_ data: Data) {
            lock.lock()
            stdout = data
            lock.unlock()
        }

        func setStderr(_ data: Data) {
            lock.lock()
            stderr = data
            lock.unlock()
        }

        func snapshot() -> (stdout: Data, stderr: Data) {
            lock.lock()
            defer { lock.unlock() }
            return (stdout, stderr)
        }
    }

    /// Run a single `eta-bar snapshot --json` fetch (used both directly and as watch fallback).
    public func fetchSingleSnapshot() async throws -> EtaSnapshot {
        try await withCheckedThrowingContinuation { continuation in
            let process = Process()
            process.executableURL = URL(fileURLWithPath: command.executablePath)
            var args = ["snapshot", "--json"]
            if let stallThresholdMs {
                args.append(contentsOf: ["--stall-ms", "\(stallThresholdMs)"])
            }
            process.arguments = command.arguments(subcommand: args)
            process.environment = mergedEnvironment()

            let stdout = Pipe()
            let stderr = Pipe()
            process.standardOutput = stdout
            process.standardError = stderr

            // Observe exit before launch, including fast failures during login.
            let group = DispatchGroup()
            group.enter()
            process.terminationHandler = { _ in group.leave() }

            do {
                guard try registerAndRun(process) else {
                    continuation.resume(throwing: CancellationError())
                    return
                }
            } catch {
                continuation.resume(throwing: error)
                return
            }

            let pipeQueue = DispatchQueue.global(qos: .utility)
            let pipeData = LockedPipeData()

            group.enter()
            pipeQueue.async {
                pipeData.setStdout(stdout.fileHandleForReading.readDataToEndOfFile())
                group.leave()
            }

            group.enter()
            pipeQueue.async {
                pipeData.setStderr(stderr.fileHandleForReading.readDataToEndOfFile())
                group.leave()
            }

            group.notify(queue: pipeQueue) { [weak self] in
                self?.unregisterProcess(process)

                let output = pipeData.snapshot()
                guard process.terminationStatus == 0 else {
                    let message = String(data: output.stderr, encoding: .utf8)
                        ?? "snapshot exited with status \(process.terminationStatus)"
                    continuation.resume(throwing: SnapshotClientError.commandFailed(message))
                    return
                }
                do {
                    let decoded = try Self.decodeSnapshot(from: output.stdout)
                    continuation.resume(returning: decoded)
                } catch {
                    continuation.resume(throwing: error)
                }
            }
        }
    }

    public static func decodeSnapshot(from data: Data) throws -> EtaSnapshot {
        let decoder = JSONDecoder()
        let decoded = try decoder.decode(EtaSnapshot.self, from: data)
        guard decoded.schemaVersion == 1 else {
            throw SnapshotClientError.unsupportedSchemaVersion(decoded.schemaVersion)
        }
        return decoded
    }

    private func startWatchLoop(yieldingTo continuation: AsyncStream<EtaSnapshot>.Continuation) {
        let task = Task.detached(priority: .utility) { [weak self] in
            guard let self else {
                continuation.finish()
                return
            }
            var consecutiveWatchFailures = 0

            while !Task.isCancelled && !self.checkStopped() {
                let succeeded = await self.runWatchProcessOnce(yieldingTo: continuation)
                if self.checkStopped() || Task.isCancelled {
                    break
                }

                if succeeded {
                    consecutiveWatchFailures = 0
                } else {
                    consecutiveWatchFailures += 1
                    // Fallback to `snapshot --json` polling so the HUD stays live even if `watch` cannot stay attached.
                    if let snapshot = try? await self.fetchSingleSnapshot() {
                        continuation.yield(snapshot)
                    }
                }

                let backoffMs = min(5000, max(self.intervalMs, consecutiveWatchFailures * 1000))
                try? await Task.sleep(for: .milliseconds(backoffMs))
            }

            continuation.finish()
        }

        stateLock.lock()
        if isStopped {
            stateLock.unlock()
            task.cancel()
        } else {
            fallbackTask = task
            stateLock.unlock()
        }
    }

    private final class LockedWatchState: @unchecked Sendable {
        private let lock = NSLock()
        private var buffer = NDJSONLineBuffer()
        private var receivedAny = false

        func append(_ chunk: Data) -> [Data] {
            lock.lock()
            defer { lock.unlock() }
            return buffer.append(chunk)
        }

        func markReceived() {
            lock.lock()
            receivedAny = true
            lock.unlock()
        }

        func finish() -> (trailing: Data?, hadSnapshot: Bool) {
            lock.lock()
            defer { lock.unlock() }
            return (buffer.flushRemaining(), receivedAny)
        }
    }

    private func runWatchProcessOnce(yieldingTo continuation: AsyncStream<EtaSnapshot>.Continuation) async -> Bool {
        await withCheckedContinuation { done in
            let process = Process()
            process.executableURL = URL(fileURLWithPath: command.executablePath)
            var args = ["watch", "--interval-ms", "\(intervalMs)"]
            if let stallThresholdMs {
                args.append(contentsOf: ["--stall-ms", "\(stallThresholdMs)"])
            }
            process.arguments = command.arguments(subcommand: args)
            process.environment = mergedEnvironment()

            let stdout = Pipe()
            process.standardOutput = stdout
            process.standardError = FileHandle.nullDevice

            let watchState = LockedWatchState()

            stdout.fileHandleForReading.readabilityHandler = { handle in
                let chunk = handle.availableData
                if chunk.isEmpty {
                    handle.readabilityHandler = nil
                    return
                }
                let lines = watchState.append(chunk)
                for line in lines {
                    if let snapshot = try? Self.decodeSnapshot(from: line) {
                        watchState.markReceived()
                        continuation.yield(snapshot)
                    }
                }
            }

            process.terminationHandler = { [weak self] terminated in
                stdout.fileHandleForReading.readabilityHandler = nil
                self?.unregisterProcess(terminated)

                let remaining = stdout.fileHandleForReading.readDataToEndOfFile()
                if !remaining.isEmpty {
                    for line in watchState.append(remaining) {
                        if let snapshot = try? Self.decodeSnapshot(from: line) {
                            watchState.markReceived()
                            continuation.yield(snapshot)
                        }
                    }
                }

                let (trailing, initialHadSnapshot) = watchState.finish()
                var hadSnapshot = initialHadSnapshot

                if let trailing, let snapshot = try? Self.decodeSnapshot(from: trailing) {
                    hadSnapshot = true
                    continuation.yield(snapshot)
                }

                done.resume(returning: hadSnapshot && terminated.terminationStatus == 0)
            }

            do {
                guard try registerAndRun(process) else {
                    stdout.fileHandleForReading.readabilityHandler = nil
                    done.resume(returning: false)
                    return
                }
            } catch {
                stdout.fileHandleForReading.readabilityHandler = nil
                unregisterProcess(process)
                done.resume(returning: false)
            }
        }
    }

    private func registerAndRun(_ process: Process) throws -> Bool {
        stateLock.lock()
        defer { stateLock.unlock() }
        guard !isStopped else {
            return false
        }
        try process.run()
        activeProcesses[ObjectIdentifier(process)] = process
        return true
    }

    private func unregisterProcess(_ process: Process) {
        stateLock.lock()
        activeProcesses.removeValue(forKey: ObjectIdentifier(process))
        stateLock.unlock()
    }

    private func checkStopped() -> Bool {
        stateLock.lock()
        let stopped = isStopped
        stateLock.unlock()
        return stopped
    }

    private func mergedEnvironment() -> [String: String] {
        var env = environment
        let existingPath = env["PATH"] ?? ""
        var parts = existingPath.split(separator: ":").map(String.init)
        for dir in ["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/bin"] where !parts.contains(dir) {
            parts.append(dir)
        }
        env["PATH"] = parts.joined(separator: ":")
        return env
    }
}

public enum SnapshotClientError: Error, LocalizedError, Equatable {
    case commandFailed(String)
    case cliNotFound
    case unsupportedSchemaVersion(Int)

    public var errorDescription: String? {
        switch self {
        case .commandFailed(let detail):
            return "eta-bar CLI failed: \(detail)"
        case .cliNotFound:
            return "Could not locate eta-bar CLI or sibling core/src/cli.mjs"
        case .unsupportedSchemaVersion(let version):
            return "Unsupported eta-bar snapshot schemaVersion: \(version)"
        }
    }
}
