import AudioStreaming
import Foundation

@main @MainActor struct Check {
  static let hz = 44100
  static func clip(_ seconds: Int, _ sample: (Int) -> (Double, Double)) -> DJBuffer {
    let clip = DJBuffer()!
    var data = [Int16]()
    for n in 0..<(hz * seconds) {
      let (l, r) = sample(n)
      data.append(Int16(l * 32767))
      data.append(Int16(r * 32767))
    }
    precondition(data.withUnsafeBufferPointer { clip.append($0) })
    return clip
  }
  static func pulses(_ bpm: Double, _ offset: Double, _ downbeat: Bool = true) -> DJBuffer {
    clip(22) { n in
      let rel = (Double(n) / 44100 - offset) * bpm / 60
      let amp = downbeat && Int(rel) % 4 == 0 ? 0.94 : 0.45
      return rel >= 0 && rel - Double(Int(rel)) < 0.018 ? (amp, amp) : (0, 0)
    }
  }
  static func tone(_ hz: Double, _ level: Double = 0.64) -> DJBuffer {
    clip(4) { n in
      let x = level * sin(2 * Double.pi * hz * Double(n) / 44100)
      return (x, x)
    }
  }
  @discardableResult static func render(_ m: DJMixer, _ n: Int) -> [Float] {
    var l = [Float](repeating: 0, count: n)
    var r = l
    m.render(&l, &r, frames: Int32(n))
    precondition(l.allSatisfy { $0.isFinite && abs($0) < 0.971 })
    precondition(r.allSatisfy { $0.isFinite && abs($0) < 0.971 })
    return l
  }
  static func main() {
    let a = pulses(120, 0.215)
    let b = pulses(125, 0.45)
    let c = pulses(118, 0.13)
    let g = DJGrid.measure(a.waveform(), tail: true, model: nil)!
    let h = DJGrid.measure(b.waveform(), tail: false, model: nil)!
    let k = DJGrid.measure(c.waveform(), tail: false, model: nil)!
    print("Grids", g, h, k)
    precondition(abs(g.bpm - 120) < 0.1 && abs(g.anchor - 0.215) < 0.006 && g.reliable)
    precondition(abs(h.bpm - 125) < 0.2 && h.reliable && k.reliable)
    let beats = (0..<42).map { 0.215 + Double($0) * 0.5 }
    let model = DJGrid.Model(
      bpm: 120, confidence: 0.72, beats: beats,
      downbeats: stride(from: 0, to: 42, by: 4).map { beats[$0] })
    let neutral = pulses(120, 0.215, false).waveform()
    precondition(DJGrid.measure(neutral, tail: false, model: nil)?.reliable == false)
    precondition(DJGrid.measure(neutral, tail: false, model: model)?.evidence == .beatNet)
    let weak = DJGrid.Model(bpm: 120, confidence: 0.02, beats: beats, downbeats: beats)
    precondition(DJGrid.measure(neutral, tail: false, model: weak)?.reliable == false)
    precondition(
      DJGrid.measure([Float](repeating: 0, count: 6000), tail: true, model: model) == nil)
    precondition(DJGrid(bpm: .nan, anchor: 0) == nil)
    precondition(DJMatch(reference: g, rate: 1, incoming: DJGrid(bpm: 60, anchor: 0)!)?.rate == 1)
    precondition(DJMatch(reference: g, rate: 1, incoming: DJGrid(bpm: 155, anchor: 0)!) == nil)
    var catalog = DJCatalog()
    catalog.save(DJRecord(id: 1, fingerprint: "a", head: g, tail: g, key: "Am", genre: "test"))
    catalog.save(DJRecord(id: 2, fingerprint: "b", head: h, tail: h, key: "C", genre: "test"))
    precondition(catalog[1]?.key == "8A" && catalog[2]?.key == "8B")
    catalog.log(1, 4)
    precondition(catalog.ranked([1, 3, 4, 3, 2, 9], after: 1, excluding: [9]) == [2, 4, 3])
    catalog.save(DJRecord(id: 2, fingerprint: "c", head: nil, tail: nil))
    precondition(catalog[2]?.start == nil && catalog[2]?.fingerprint == "c")
    for i in 3...257 { catalog.save(DJRecord(id: i, fingerprint: String(i), head: nil, tail: nil)) }
    precondition(catalog[1] == nil && catalog[2] != nil && catalog[257] != nil)
    print(
      "PASS: Camelot, pairing history, stable unknowns, deduplication, replacement and eviction")
    let m = DJMixer()!
    precondition(m.mount(0, a) && m.mount(1, b))
    precondition(!m.mount(0, a))
    let t = DJTransition(out: g, rate: 1, time: 0, duration: 22, incoming: h, nextDuration: 22)
    precondition(t.matched && abs(t.rate - 0.96) < 0.001)
    m.set(.play(true))
    m.set(.schedule(t))
    render(m, Int(t.start * 44100) - 20)
    precondition(!m.snapshot.b.playing)
    render(m, 44120)
    let mid = m.snapshot
    precondition(mid.blending && abs(mid.b.time - h.anchor - mid.b.rate) < 0.0001)
    m.set(.pause(true))
    precondition(render(m, 22050).allSatisfy { $0 == 0 } && m.snapshot.b.time == mid.b.time)
    m.set(.pause(false))
    let mix = render(m, 6 * hz)
    for tick in 1...11 {
      let i = tick * hz / 2
      precondition(mix[(i - 240)..<(i + 620)].max()! > 0.32)
    }
    render(m, 2 * hz)
    let next = m.snapshot
    precondition(next.handoffs == 1 && next.dominant == 1 && !next.a.playing && next.b.playing)
    precondition(m.mount(0, c))
    let second = DJTransition(
      out: h, rate: next.b.rate, time: next.b.time, duration: 22, incoming: k, nextDuration: 22)
    precondition(second.matched)
    m.set(.schedule(second), on: 1)
    render(m, 14 * hz)
    precondition(m.snapshot.handoffs == 2 && m.snapshot.a.playing && !m.snapshot.b.playing)
    print("PASS: three tracks, timed starts, pause/resume and two PCM crossfades")
    let f = DJMixer()!
    precondition(f.mount(0, tone(440)) && f.mount(1, tone(880)))
    let plain = DJTransition(
      out: nil, rate: 1, time: 0, duration: 4, incoming: nil, nextDuration: 4)
    precondition(!plain.matched)
    f.set(.play(true))
    f.set(.schedule(plain))
    f.set(.cancel)
    render(f, 500)
    precondition(!f.snapshot.armed)
    f.set(.schedule(plain))
    render(f, 4 * hz)
    precondition(f.snapshot.handoffs == 1 && f.snapshot.b.playing)
    f.set(.seek(0.1), on: 1)
    f.set(.speed(1.08), on: 1)
    let samples = render(f, 2 * hz)
    let crossings = (hz / 2..<(hz + hz / 2)).filter { samples[$0] < 0 && samples[$0 + 1] >= 0 }
      .count
    print("880 Hz at +8%, measured", crossings, "Hz", f.snapshot.b.time, "s")
    precondition(abs(crossings - 880) <= 2 && abs(f.snapshot.b.time - 2.26) < 1e-6)
    f.set(.align(h, g, DJMatch(reference: h, rate: 1, incoming: g)!), on: 0)
    f.set(.speed(1), on: 1)
    f.set(.align(h, g, DJMatch(reference: h, rate: 1, incoming: g)!), on: 0)
    render(f, 200)
    let phase = (f.snapshot.a.time - g.anchor) / g.bar - (f.snapshot.b.time - h.anchor) / h.bar
    precondition(abs(phase - phase.rounded()) < 1e-5)
    f.set(.loop(0.2, 2.2), on: 1)
    f.set(.seek(0.2), on: 1)
    f.set(.loop(0.2, 2.2), on: 1)
    render(f, 2 * hz + 2000)
    precondition(abs(f.snapshot.b.time - 0.2 - 2000.0 / 44100) < 0.0001)
    f.set(.play(false), on: 1)
    f.set(.scratch(true, 0.05), on: 1)
    let backward = render(f, 1024)
    precondition(f.snapshot.b.time < 0.2 && backward.map(abs).max()! > 0.2)
    f.set(.scratch(true, 0.8), on: 1)
    let forward = render(f, 2048)
    precondition(f.snapshot.b.time > 0.25 && forward.map(abs).max()! > 0.2)
    f.set(.scratch(false, 0.8), on: 1)
    render(f, 256)
    precondition(!f.snapshot.b.playing && abs(f.snapshot.b.time - 0.8) < 0.0001)
    f.set(.play(true), on: 1)
    f.set(.cross(0.5))
    var strip = DJStrip()
    strip.gain = 9
    strip.mid = 9
    strip.low = 9
    strip.high = 9
    f.set(.mix(strip))
    f.set(.mix(strip), on: 1)
    let full = render(f, hz)
    precondition(full.map(abs).max()! > 0.95)
    strip.fader = 0
    f.set(.mix(strip))
    f.set(.mix(strip), on: 1)
    precondition(render(f, 8000).suffix(1024).map(abs).max()! < 0.001)
    print(
      "PASS: sequential fallback, cancel, SYNC, loop, seek, signed scratch, faders and stereo peak protection"
    )
  }
}
