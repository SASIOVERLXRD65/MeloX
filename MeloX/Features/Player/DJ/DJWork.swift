import Foundation

nonisolated struct DJDeadline: LocalizedError {
  let stage: String?
  init(stage: String? = nil) { self.stage = stage }
  var errorDescription: String? {
    stage.map { "\($0)超时，请重试。" } ?? "处理超时，请检查音源后重试。"
  }
}

nonisolated enum DJWork {
  // A task group would wait for a stuck AVFoundation operation on scope exit.
  // Close the result stream immediately. A late value cannot reach the mixer.
  static func limit<T: Sendable>(
    _ budget: Duration, stage: String? = nil,
    _ operation: @escaping @Sendable () async throws -> T
  ) async throws -> T {
    try Task.checkCancellation()
    let (stream, result) = AsyncThrowingStream<T, Error>.makeStream(
      bufferingPolicy: .bufferingOldest(1))
    let worker = Task.detached(priority: .userInitiated) {
      do {
        let value = try await operation()
        try Task.checkCancellation()
        result.yield(value)
        result.finish()
      } catch { result.finish(throwing: error) }
    }
    let timer = Task.detached {
      do {
        try await Task.sleep(for: budget)
        result.finish(throwing: DJDeadline(stage: stage))
      } catch {}
    }
    defer {
      timer.cancel()
      result.finish()
      worker.cancel()
    }
    for try await item in stream {
      try Task.checkCancellation()
      return item
    }
    throw CancellationError()
  }

  private static let queue: OperationQueue = {
    let queue = OperationQueue()
    queue.name = "Sonora.DJ.Media"
    queue.maxConcurrentOperationCount = 2
    queue.qualityOfService = .userInitiated
    return queue
  }()

  // Blocking reads run outside both the main actor and the cooperative pool.
  static func read<T: Sendable>(
    _ operation: @escaping @Sendable (DJReadCancellation) throws -> T
  ) async throws -> T {
    try Task.checkCancellation()
    guard queue.operationCount < 4 else { throw DJError.busy }
    let token = DJReadCancellation()
    let value: T = try await withTaskCancellationHandler {
      try await withCheckedThrowingContinuation { continuation in
        queue.addOperation {
          do {
            try token.check()
            let value = try operation(token)
            try token.check()
            continuation.resume(returning: value)
          } catch { continuation.resume(throwing: error) }
        }
      }
    } onCancel: {
      token.cancel()
    }
    try Task.checkCancellation()
    return value
  }
}

// These locks are used exclusively during file preparation, never in dj_render.
nonisolated final class DJReadCancellation: @unchecked Sendable {
  private let lock = NSLock()
  private var cancelled = false
  private var interrupt: (@Sendable () -> Void)?
  func check() throws {
    if lock.withLock({ cancelled }) { throw CancellationError() }
  }
  func onCancel(_ action: @escaping @Sendable () -> Void) throws {
    try lock.withLock {
      if cancelled { throw CancellationError() }
      interrupt = action
    }
  }
  func cancel() {
    let callback = lock.withLock {
      cancelled = true
      return interrupt
    }
    if let callback { DispatchQueue.global(qos: .userInitiated).async(execute: callback) }
  }
}
