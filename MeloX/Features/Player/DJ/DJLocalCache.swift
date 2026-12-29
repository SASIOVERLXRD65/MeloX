import AudioStreaming
import Foundation

// One-way handoff. No more samples are appended once the decoder returns.
nonisolated struct DJPrepared: @unchecked Sendable {
  let buffer: DJBuffer
  let waveform: [Float]
  let record: DJRecord
}

// This key is never serialized. A file has to resolve again inside the user's
// current access scope before looking up its immutable PCM.
nonisolated struct DJFileStamp: Hashable, Sendable {
  let path: String, id: Int, inode: UInt64, size: UInt64, modified: Date
  init?(url: URL, id: Int) {
    guard url.isFileURL, FileManager.default.isReadableFile(atPath: url.path),
      let stat = try? FileManager.default.attributesOfItem(atPath: url.path),
      let inode = stat[.systemFileNumber] as? NSNumber, let size = stat[.size] as? NSNumber,
      let date = stat[.modificationDate] as? Date
    else { return nil }
    path = url.path
    self.id = id
    self.inode = inode.uint64Value
    self.size = size.uint64Value
    modified = date
  }
}

actor DJLocalCache {
  static let shared = DJLocalCache()
  private struct Entry {
    let stamp: DJFileStamp, buffer: DJBuffer, waveform: [Float], fingerprint: String
    var bytes: Int { buffer.frames * 4 + waveform.count * 4 }
  }
  private var items = [Entry]()
  private let budget: Int
  init(budget: Int = 64 * 1024 * 1024) { self.budget = budget }

  func get(_ stamp: DJFileStamp, record: DJRecord) -> DJPrepared? {
    guard record.id == stamp.id,
      let index = items.firstIndex(where: {
        $0.stamp == stamp && $0.fingerprint == record.fingerprint
      }),
      let handle = items[index].buffer.sharedCopy()
    else { return nil }
    let entry = items.remove(at: index)
    items.append(entry)
    return DJPrepared(buffer: handle, waveform: entry.waveform, record: record)
  }
  func put(_ stamp: DJFileStamp, buffer: sending DJBuffer, waveform: [Float], fingerprint: String) {
    let entry = Entry(stamp: stamp, buffer: buffer, waveform: waveform, fingerprint: fingerprint)
    items.removeAll { $0.stamp.id == stamp.id }
    guard entry.bytes <= budget else { return }
    items.append(entry)
    while items.count > 2 || items.reduce(0, { $0 + $1.bytes }) > budget { items.removeFirst() }
  }
  func clear() { items.removeAll() }
}
