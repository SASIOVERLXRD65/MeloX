import AudioStreaming
import Foundation
import SwiftUI

struct DJWave: View {
  let s: DJSession
  let index: Int
  @State private var origin: DJWaveWindow?
  var body: some View {
    let side = s.sides[index]
    let position = s.meters?[index]
    let time = position?.time ?? 0
    let window = DJWaveWindow(center: time, rate: position?.rate ?? 1)
    let grid = side?.grid(at: time)
    let tint = DJStyle.ink(index)
    GeometryReader { proxy in
      Canvas { ctx, size in
        guard let side, size.width > 0 else { return }
        let width = Double(size.width)
        let middle = size.height / 2
        if let position, position.loopEnd > position.loopStart {
          let x = max(0, window.fraction(at: position.loopStart))
          let y = min(1, window.fraction(at: position.loopEnd))
          if y > x {
            let active = CGRect(x: x * width, y: 0, width: (y - x) * width, height: size.height)
            ctx.fill(Path(active), with: .color(tint.opacity(0.19)))
            ctx.fill(
              Path(CGRect(x: active.minX, y: 0, width: active.width, height: 2)),
              with: .color(tint))
          }
        }
        var peaks = Path()
        for pixel in stride(from: 0, to: Int(size.width), by: 2) {
          guard
            let bins = window.binRange(
              from: Double(pixel) / width,
              through: Double(pixel + 2) / width,
              count: side.waveform.count)
          else { continue }
          let peak = side.waveform[bins].max() ?? 0
          let height = max(0.4, middle * CGFloat(peak).squareRoot())
          peaks.move(to: CGPoint(x: CGFloat(pixel), y: middle - height))
          peaks.addLine(to: CGPoint(x: CGFloat(pixel), y: middle + height))
        }
        ctx.stroke(peaks, with: .color(tint.opacity(0.8)), lineWidth: 1.6)
        if let g = grid {
          let begin = Int(floor((window.time(at: 0) - g.anchor) / g.period))
          for i in begin...(begin + Int(window.span / g.period) + 2) {
            let t = g.anchor + Double(i) * g.period
            guard t >= 0, t < side.duration else { continue }
            let x = window.fraction(at: t) * width
            let strong = g.reliable && i % 4 == 0
            let line = CGRect(x: x, y: 0, width: 1, height: strong ? size.height : 9)
            ctx.fill(Path(line), with: .color(.white.opacity(strong ? 0.62 : 0.26)))
          }
        }
        // The cue and pads always point at source positions, even during a tempo drag.
        for i in -1..<8 {
          guard let mark = (i == -1 ? side.record.cue : side.record.pads[i]) else { continue }
          let x = window.fraction(at: mark) * width
          guard x >= 0, x <= width else { continue }
          let color = i == -1 ? Color.white : DJStyle.pad(i)
          ctx.fill(Path(CGRect(x: x, y: 0, width: 1.5, height: size.height)), with: .color(color))
          ctx.fill(Path(CGRect(x: x, y: size.height - 6, width: 7, height: 6)), with: .color(color))
        }
      }
      .clipped()
      .background(Color.white.opacity(0.032), in: .rect(cornerRadius: 6))
      .contentShape(Rectangle())
      .gesture(
        DragGesture(minimumDistance: 4).onChanged { v in
          let from = origin ?? window
          origin = from
          let delta = Double(v.translation.width / max(1, proxy.size.width))
          s.seek(from.time(at: 0.5 - delta), index)
        }.onEnded { _ in origin = nil }, including: s.automatic ? .none : .all)
    }
    .accessibilityElement()
    .accessibilityLabel(DJStyle.name(index) + " 轨波形")
    .accessibilityValue(DJStyle.clock(time))
    .accessibilityIdentifier("dj-wave-\(index)")
    .onChange(of: s.automatic) { _, _ in origin = nil }
    .onChange(of: side?.song.id) { _, _ in origin = nil }
  }
}

enum DJGuideTarget: Hashable {
  case anchor(Int, Int)
}

private struct DJTransport: View {
  let s: DJSession
  let index: Int
  let compact: Bool
  var body: some View {
    let playing = s.meters?[index].playing == true && !s.paused
    Button {
      s.toggle(index)
    } label: {
      HStack(spacing: 6) {
        if compact { Text(DJStyle.name(index)).bold() }
        Image(systemName: playing ? "pause.fill" : "play.fill")
      }.frame(maxWidth: .infinity, minHeight: 44)
    }.padSurface(DJStyle.ink(index), active: playing)
      .guide(s.tutorial == 0).id(DJGuideTarget.anchor(0, index))
      .disabled(s.paused || s.sides[index] == nil || s.loadingSide == index)
      .accessibilityLabel((playing ? "暂停 " : "播放 ") + DJStyle.name(index) + " 轨")
      .accessibilityIdentifier("dj-play-\(index)")
  }
}

/// On a phone both transports and the crossfader stay in reach even while
/// scrolling the EQ or cue banks. Wide consoles keep the same controls in situ.
struct DJCrossfader: View {
  let s: DJSession
  let transports: Bool
  var body: some View {
    HStack(spacing: 12) {
      edge(0)
      Slider(value: Binding(get: { s.cross }, set: { s.setCross($0) }), in: 0...1)
        .disabled(s.automatic).accessibilityLabel("交叉推子")
        .accessibilityIdentifier("dj-cross")
        .guide(s.tutorial == 3).id(DJGuideTarget.anchor(3, 0))
      edge(1)
    }
  }

  @ViewBuilder private func edge(_ index: Int) -> some View {
    if transports {
      DJTransport(s: s, index: index, compact: true).frame(width: 60)
    } else {
      Text(DJStyle.name(index)).foregroundStyle(DJStyle.ink(index))
    }
  }
}

struct DJDeckPanel: View {
  let s: DJSession
  let index: Int
  let diameter: CGFloat
  let compact: Bool
  let edit: () -> Void
  private var tint: Color { DJStyle.ink(index) }
  private var side: DJSide? { s.sides[index] }
  private var position: DJPosition? { s.meters?[index] }
  private var playing: Bool { position?.playing == true && !s.paused }

  var body: some View {
    VStack(spacing: 9) {
      HStack(spacing: 4) {
        DJPlatter(s: s, index: index, size: diameter)
          .guide(s.tutorial == 1).id(DJGuideTarget.anchor(1, index))
        if !s.automatic && side != nil {
          let rate = position?.rate ?? 1
          VStack {
            Text(String(format: "%+.1f%%", (rate - 1) * 100))
              .font(.caption2.monospacedDigit())
            DJFader(
              value: Binding(
                get: { Float((rate - 0.92) / 0.16) },
                set: { s.speed(0.92 + Double($0) * 0.16, side: index) }),
              title: "保调变速", tint: tint)
            Button("0%") { s.speed(1, side: index) }.font(.caption)
          }.frame(width: 43, height: diameter)
        }
      }
      if let side {
        HStack {
          Text(DJStyle.clock(position?.time ?? 0)).font(.caption.monospacedDigit())
          Slider(
            value: Binding(
              get: { min(position?.time ?? 0, side.duration) }, set: { s.seek($0, index) }),
            in: 0...side.duration
          )
          .tint(tint).disabled(s.automatic)
          .accessibilityLabel("轨道进度")
          Text(DJStyle.clock(side.duration)).font(.caption.monospacedDigit())
        }
        if s.automatic {
          Label(
            playing ? "播放中" : position?.ended == true ? "已结束" : "待命",
            systemImage: playing ? "waveform" : "opticaldisc"
          )
          .foregroundStyle(tint)
        } else {
          HStack(spacing: 6) {
            if !compact { DJTransport(s: s, index: index, compact: false) }
            Button(side.record.cue == nil ? "＋CUE" : "CUE") { s.cue(index) }
              .padSurface(tint, active: side.record.cue != nil)
              .accessibilityIdentifier("dj-cue-\(index)")
              .contextMenu { Button("重设 CUE") { s.cue(index, replace: true) } }
            Button("SYNC") { s.sync(index) }
              .padSurface(tint)
              .accessibilityIdentifier("dj-sync-\(index)")
          }
          HStack {
            Text("LOOP").foregroundStyle(.secondary)
            ForEach([4, 8, 16], id: \.self) { n in
              Button("\(n)") { s.loop(n, side: index) }
                .padSurface(tint, active: side.loopBeats == n, minimumHeight: 38)
                .accessibilityIdentifier("dj-loop-\(index)-\(n)")
                .accessibilityValue(
                  (position?.loopEnd ?? 0) > 0 && side.loopBeats == n ? "已启用" : "关闭")
            }
          }
          HStack {
            Text("HOT CUE").foregroundStyle(.secondary)
            Spacer()
            Text(side.record.key ?? "调性未知")
            Button("校正节拍", action: edit).foregroundStyle(tint)
          }
          LazyVGrid(
            columns: Array(repeating: GridItem(.flexible(), spacing: 6), count: 4), spacing: 6
          ) {
            ForEach(0..<8, id: \.self) { slot in
              let time = side.record.pads[slot]
              Button {
                s.cue(index, pad: slot)
              } label: {
                Text(time.map { DJStyle.clock($0) } ?? "\(slot+1)")
                  .frame(maxWidth: .infinity, minHeight: 39)
              }
              .padSurface(
                DJStyle.pad(slot),
                active: time != nil
              )
              .accessibilityLabel("热提示 \(slot + 1)")
              .accessibilityValue(time.map { DJStyle.clock($0) } ?? "未设置")
              .contextMenu {
                if time != nil { Button("清除记忆点") { s.cue(index, pad: slot, replace: true) } }
              }
              .accessibilityIdentifier("dj-pad-\(index)-\(slot)")
            }
          }.guide(s.tutorial == 2).id(DJGuideTarget.anchor(2, index))
        }
      } else {
        Text("从队列选择歌曲装入").foregroundStyle(.secondary)
      }
    }.font(.caption.weight(.semibold))
  }
}

private struct DJPlatter: View {
  let s: DJSession
  let index: Int
  let size: CGFloat
  @Environment(\.accessibilityReduceMotion) private var reduce
  @GestureState private var held = false
  @State private var previous: Double?
  @State private var cursor = 0.0
  private var stamp: Double { s.meters?[index].time ?? 0 }

  private func release() {
    guard previous != nil else { return }
    s.scratch(false, target: cursor, side: index)
    previous = nil
  }

  var body: some View {
    let track = s.sides[index]
    let ink = DJStyle.ink(index)
    ZStack {
      Circle().fill(.black)
      Circle().stroke(
        LinearGradient(
          colors: [.gray, .black, .gray], startPoint: .topLeading, endPoint: .bottomTrailing),
        lineWidth: 3)
      Circle().stroke(
        .white.opacity(0.42), style: StrokeStyle(lineWidth: 2, lineCap: .round, dash: [0.3, 5])
      ).padding(6)
      Canvas { ctx, bounds in
        let width = bounds.width
        for offset in stride(from: CGFloat(12), to: width * 0.36, by: 2.3) {
          let frame = CGRect(origin: .zero, size: bounds).insetBy(dx: offset, dy: offset)
          ctx.stroke(Path(ellipseIn: frame), with: .color(.white.opacity(0.092)), lineWidth: 0.8)
        }
      }
      Circle().fill(
        AngularGradient(
          colors: [
            .clear, .white.opacity(0.15), .clear, .clear, .white.opacity(0.10), .clear, .clear,
          ],
          center: .center)
      ).padding(10)
      if let track {
        ZStack {
          Circle().trim(from: 0, to: 0.1).stroke(
            ink, style: StrokeStyle(lineWidth: 3, lineCap: .round)
          )
          .rotationEffect(.degrees(-90)).padding(9)
          ArtworkImage(url: track.song.album?.artworkURL, cornerRadius: 0)
            .frame(width: size * 0.39, height: size * 0.39).clipShape(Circle())
            .overlay(Circle().stroke(.black, lineWidth: 3))
        }.rotationEffect(.degrees(reduce ? 0 : (held && previous != nil ? cursor : stamp) * 200))
        Circle().fill(
          .linearGradient(colors: [.white, .gray], startPoint: .top, endPoint: .bottom)
        )
        .frame(width: 10, height: 10).shadow(radius: 3)
      } else {
        Text(DJStyle.name(index)).font(.title).foregroundStyle(.secondary)
      }
    }
    .frame(width: size, height: size)
    .contentShape(Circle())
    .gesture(
      DragGesture(minimumDistance: 0).updating($held) { _, state, _ in state = true }.onChanged {
        value in
        guard let track else { return }
        let x = value.location.x - size / 2
        let y = value.location.y - size / 2
        guard hypot(x, y) > size * 0.08 else {
          release()
          return
        }
        let angle = atan2(Double(y), Double(x))
        if let previous {
          let delta = (angle - previous).remainder(dividingBy: 2 * Double.pi)
          cursor = min(track.duration, max(0, cursor + delta * 1.8 / (2 * Double.pi)))
        } else {
          cursor = stamp
        }
        previous = angle
        s.scratch(true, target: cursor, side: index)
      }.onEnded { _ in release() }, including: s.automatic || s.paused ? .none : .all
    )
    .onChange(of: held) { _, active in if !active { release() } }
    .onChange(of: s.paused || s.automatic) { _, disabled in if disabled { release() } }
    .onDisappear { release() }
    .accessibilityElement()
    .accessibilityLabel("唱盘 " + DJStyle.name(index))
    .accessibilityIdentifier("dj-platter-\(index)")
  }
}

struct DJMixerPanel: View {
  let s: DJSession
  var includeCross = true
  @Environment(\.accessibilityReduceMotion) private var reduce
  private var current: DJSide? { s.sides[s.dominant] }
  var body: some View {
    VStack(spacing: 10) {
      HStack(alignment: .top, spacing: 6) {
        controls(0)
        VStack(spacing: 6) {
          ArtworkImage(url: current?.song.album?.artworkURL, cornerRadius: 8)
            .frame(maxWidth: 126)
          VStack {
            Text(current?.song.name ?? "—").font(.subheadline.bold())
            Text(current?.song.artistText ?? "").font(.caption).foregroundStyle(.secondary)
          }.lineLimit(1)
          HStack {
            meter(0)
            VStack {
              ForEach([0, 3, 6, 9, 12, 18, 24, 36], id: \.self) { db in
                Text(db == 0 ? "0" : "−\(db)").font(.system(size: 9, design: .monospaced))
                  .foregroundStyle(.secondary)
              }
            }
            meter(1)
          }
          Text(String(format: "%.1f dB", 20 * log10(max(s.meters?.peak ?? 0, 0.00001))))
            .font(.caption2.monospacedDigit()).foregroundStyle(.secondary)
        }
        .frame(maxWidth: .infinity)
        .id(current?.song.id)
        .transition(reduce ? .identity : .opacity.combined(with: .move(edge: .bottom)))
        controls(1)
      }
      .animation(reduce ? nil : .easeInOut(duration: 0.26), value: current?.song.id)
      if includeCross { DJCrossfader(s: s, transports: false) }
    }
    .padding(10)
    .background(.white.opacity(0.03), in: .rect(cornerRadius: 16))
  }

  private func meter(_ index: Int) -> some View {
    let pos = s.meters?[index]
    let ink = DJStyle.ink(index)
    return HStack(spacing: 3) {
      ForEach(0..<2, id: \.self) { channel in
        let peak = (channel == 0 ? pos?.left : pos?.right) ?? 0
        let db = 20 * log10(max(0.00001, peak))
        VStack(spacing: 2) {
          ForEach(0..<18, id: \.self) { i in
            Rectangle().fill(
              (i < 2 ? Color.orange : ink).opacity(db >= Float(-2 * i - 2) ? 0.98 : 0.12)
            )
            .frame(width: 6, height: 5)
          }
        }
      }
    }.accessibilityHidden(true)
  }

  private func controls(_ i: Int) -> some View {
    VStack(spacing: 8) {
      knob("GAIN", i, \.gain)
      knob("HI", i, \.high)
      knob("MID", i, \.mid)
      knob("LOW", i, \.low)
      knob("FILTER", i, \.filter)
      DJFader(value: binding(i, \.fader), title: "通道音量", tint: DJStyle.ink(i))
        .frame(width: 42, height: 96)
    }
    .disabled(s.automatic || s.sides[i] == nil)
    .opacity(s.automatic ? 0.55 : 1)
  }
  private func binding(_ i: Int, _ path: WritableKeyPath<DJStrip, Float>) -> Binding<Float> {
    Binding(
      get: { s.strips[i][keyPath: path] },
      set: { value in
        var strip = s.strips[i]
        strip[keyPath: path] = value
        s.setStrip(strip, side: i)
      })
  }
  private func knob(_ name: String, _ i: Int, _ key: WritableKeyPath<DJStrip, Float>) -> some View {
    DJKnob(value: binding(i, key), title: name, filter: name == "FILTER", tint: DJStyle.ink(i))
  }
}

private struct DJKnob: View {
  @Binding var value: Float
  let title: String
  let filter: Bool
  let tint: Color
  @State private var initial: Float?
  var body: some View {
    let unit = filter ? 1.0 : value < 0 ? 36.0 : 9.0
    VStack(spacing: 3) {
      Text(initial == nil ? title : String(format: "%+.1f", value)).font(
        .system(size: 10, weight: .medium, design: .monospaced))
      ZStack {
        Circle().trim(from: 0, to: 0.76).stroke(.white.opacity(0.45), lineWidth: 1.8)
          .rotationEffect(.degrees(133))
        Circle().fill(
          .linearGradient(
            colors: [Color(white: 0.22), .black], startPoint: .top, endPoint: .bottom)
        ).padding(3)
        Capsule().fill(tint).frame(width: 2, height: 11).offset(y: -11)
          .rotationEffect(.degrees(135 * Double(value) / unit))
      }.frame(width: 38, height: 38)
    }
    .frame(width: 44)
    .contentShape(Rectangle())
    .gesture(
      DragGesture(minimumDistance: 1).onChanged { v in
        let first = initial ?? value
        initial = first
        let delta = Float(-v.translation.height) / 120
        let normalized = first / (filter ? 1 : first < 0 ? 36 : 9) + delta
        value = max(-1, min(1, normalized)) * (filter ? 1 : normalized < 0 ? 36 : 9)
      }.onEnded { _ in initial = nil }
    )
    .onTapGesture(count: 2) { value = 0 }
    .accessibilityElement().accessibilityLabel(title)
    .accessibilityValue(String(format: "%+.1f", value))
    .accessibilityAdjustableAction { direction in
      value = min(
        filter ? 1 : 9,
        max(filter ? -1 : -36, value + (direction == .increment ? 1 : -1) * (filter ? 0.05 : 1)))
    }
  }
}

private struct DJFader: View {
  @Binding var value: Float
  let title: String
  let tint: Color
  var body: some View {
    GeometryReader { p in
      let travel = max(1, p.size.height - 20)
      ZStack(alignment: .top) {
        Capsule().fill(.black).frame(width: 6)
        Capsule().fill(tint.opacity(0.5)).frame(width: 3, height: travel * CGFloat(value))
          .offset(y: 10 + travel * (1 - CGFloat(value)))
        RoundedRectangle(cornerRadius: 3)
          .fill(
            .linearGradient(
              colors: [.gray, .white, .gray, .black], startPoint: .top, endPoint: .bottom)
          )
          .frame(width: 34, height: 18).overlay(
            Rectangle().frame(height: 1).foregroundStyle(.black)
          )
          .offset(y: travel * (1 - CGFloat(value)))
      }
      .frame(maxWidth: .infinity, maxHeight: .infinity)
      .contentShape(Rectangle())
      .gesture(
        DragGesture(minimumDistance: 0).onChanged { v in
          value = Float(min(1, max(0, 1 - (v.location.y - 10) / travel)))
        })
    }
    .accessibilityElement().accessibilityLabel(title)
    .accessibilityValue("\(Int(value*100))%")
    .accessibilityAdjustableAction { v in
      value = min(1, max(0, value + (v == .increment ? 0.02 : -0.02)))
    }
  }
}

extension View {
  fileprivate func guide(_ on: Bool) -> some View {
    overlay(
      RoundedRectangle(cornerRadius: 12).stroke(.yellow.opacity(on ? 1 : 0), lineWidth: 2)
        .allowsHitTesting(false))
  }
  fileprivate func padSurface(
    _ color: Color, active: Bool = false, minimumHeight: CGFloat = 44
  ) -> some View {
    buttonStyle(DJPadStyle(color: color, active: active, minimumHeight: minimumHeight))
  }
}

// The visible pad must be part of ButtonStyle.Configuration.label, not an
// outer decorative frame on a tiny default text button. The entire pad is hit-testable.
private struct DJPadStyle: ButtonStyle {
  let color: Color
  let active: Bool
  let minimumHeight: CGFloat
  @Environment(\.isEnabled) private var enabled
  @Environment(\.accessibilityReduceMotion) private var reduce
  func makeBody(configuration: Configuration) -> some View {
    let pressed = configuration.isPressed
    return configuration.label
      .frame(maxWidth: .infinity, minHeight: minimumHeight)
      .background(
        LinearGradient(
          colors: [color.opacity(pressed ? 0.85 : active ? 0.7 : 0.20),
            color.opacity(pressed ? 0.5 : active ? 0.36 : 0.08)],
          startPoint: .top, endPoint: .bottom), in: RoundedRectangle(cornerRadius: 9))
      .overlay(
        RoundedRectangle(cornerRadius: 9)
          .stroke(color.opacity(pressed || active ? 1 : 0.34), lineWidth: pressed ? 2 : 1)
          .allowsHitTesting(false))
      .contentShape(RoundedRectangle(cornerRadius: 9))
      .scaleEffect(pressed && !reduce ? 0.96 : 1)
      .opacity(enabled ? 1 : 0.5)
      .animation(reduce ? nil : .easeOut(duration: 0.09), value: pressed)
  }
}
