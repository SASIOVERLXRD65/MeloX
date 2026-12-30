import AVFAudio
import AudioStreaming
import Combine
import Foundation
import SwiftUI
import UIKit

struct DJStage: View {
  @Environment(DJWorkspace.self) private var workspace
  @Environment(\.accessibilityReduceMotion) private var reduce
  let fromPlayer: Bool
  let goBack: () -> Void
  @State private var expanded = false

  var body: some View {
    ZStack {
      Color(white: 0.043).ignoresSafeArea()
      if let s = workspace.session {
        if s.active {
          DJConsole(
            session: s, immersive: fromPlayer, resize: fromPlayer ? nil : { expanded = true },
            close: finish)
        } else {
          RadialGradient(
            colors: [Color(red: 0.11, green: 0.19, blue: 0.24).opacity(0.8), .clear],
            center: .center, startRadius: 30, endRadius: 320
          ).ignoresSafeArea().allowsHitTesting(false)
          VStack(spacing: 22) {
            Image(systemName: s.failure == nil ? "opticaldisc" : "exclamationmark.circle")
              .font(.system(size: 44, weight: .thin))
              .symbolEffect(.pulse, isActive: !reduce && s.failure == nil)
              .frame(width: 98, height: 98)
              .glassEffect(.regular, in: .circle)
              .accessibilityHidden(true)
            Text(s.failure ?? s.status).id(s.failure ?? s.status)
              .font(.subheadline.weight(.medium))
              .foregroundStyle(.white.opacity(0.9))
              .accessibilityIdentifier(s.failure == nil ? "dj-stage" : "dj-failure")
              .multilineTextAlignment(.center)
              .transition(.opacity)
            if s.failure == nil {
              TimelineView(.periodic(from: s.stageBegan, by: 1)) { tick in
                Text(DJStyle.clock(max(0, tick.date.timeIntervalSince(s.stageBegan))))
                  .font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                  .accessibilityIdentifier("dj-stage-elapsed")
              }
            }
            Button(s.failure == nil ? "取消准备" : (fromPlayer ? "返回播放器" : "重新选曲")) {
              workspace.end()
              if fromPlayer { goBack() }
            }
            .buttonStyle(.glass)
            .accessibilityIdentifier("dj-cancel")
          }
          .padding()
          .frame(maxWidth: 410)
          .animation(reduce ? nil : .easeInOut(duration: 0.25), value: s.failure ?? s.status)
        }
      } else if !fromPlayer {
        DJStartPage(goBack: goBack)
      }
    }
    .environment(\.colorScheme, .dark)
    .tint(.white)
    .fullScreenCover(isPresented: $expanded) {
      ZStack {
        Color(white: 0.043).ignoresSafeArea()
        if let s = workspace.session, s.active {
          DJConsole(session: s, immersive: true, resize: { expanded = false }, close: finish)
        }
      }
      .preferredColorScheme(.dark)
      .tint(.white)
    }
    .onChange(of: workspace.session?.active) { _, playing in
      if playing != true { expanded = false }
    }
    .onChange(of: workspace.session == nil) { _, empty in
      if fromPlayer && empty { goBack() }
    }
  }

  private func finish() {
    expanded = false
    workspace.end()
    goBack()
  }
}

extension DJSession {
  fileprivate var clockLabel: String {
    DJStyle.clock(meters?[dominant].time ?? 0) + " / "
      + DJStyle.clock(sides[dominant]?.duration ?? 0)
  }
}

struct DJAccessory: View {
  let session: DJSession
  let showConsole: () -> Void
  let showPlayer: () -> Void

  var body: some View {
    HStack(spacing: 12) {
      Button(action: showConsole) {
        HStack(spacing: 9) {
          Image(systemName: "opticaldisc").font(.title2)
          Text("DJ").font(.headline)
          Text(session.sides[session.dominant]?.song.name ?? "混音台")
            .font(.subheadline).lineLimit(1)
          Spacer(minLength: 0)
        }.contentShape(Rectangle())
      }
      .accessibilityLabel("返回 DJ 混音台")
      .accessibilityValue(Text(verbatim: session.clockLabel))
      .accessibilityIdentifier("dj-restore")
      Button(action: session.pause) {
        Image(systemName: session.paused ? "play.fill" : "pause.fill")
          .frame(width: 40, height: 42)
      }.accessibilityLabel(session.paused ? "继续混音" : "暂停混音")
      if session.player.currentSong != nil {
        Button(action: showPlayer) {
          Image(systemName: "music.note.list").frame(width: 40, height: 42)
        }.accessibilityLabel("普通播放器")
      }
    }
    .padding(.horizontal, 14)
    .buttonStyle(.plain)
  }
}

// Keep route and interruption handling alive while the console is offscreen.
struct DJAudioEvents: ViewModifier {
  let workspace: DJWorkspace
  func body(content: Content) -> some View {
    content
      .onReceive(
        NotificationCenter.default.publisher(for: UIApplication.didReceiveMemoryWarningNotification)
      ) { _ in
        Task { await DJLocalCache.shared.clear() }
      }
      .onReceive(
        NotificationCenter.default.publisher(for: AVAudioSession.interruptionNotification).receive(
          on: RunLoop.main)
      ) {
        n in
        if n.userInfo?[AVAudioSessionInterruptionTypeKey] as? UInt
          == AVAudioSession.InterruptionType.began.rawValue
        {
          workspace.session?.interrupt()
        }
      }
      .onReceive(
        NotificationCenter.default.publisher(for: AVAudioSession.routeChangeNotification).receive(
          on: RunLoop.main)
      ) {
        n in
        if n.userInfo?[AVAudioSessionRouteChangeReasonKey] as? UInt
          == AVAudioSession.RouteChangeReason.oldDeviceUnavailable.rawValue
        {
          workspace.session?.interrupt()
        }
      }
  }
}

enum DJStyle {
  private static let pads: [Color] = [.red, .orange, .yellow, .green, .mint, .teal, .blue, .purple]
  static func pad(_ index: Int) -> Color { pads[index] }
  static func ink(_ s: Int) -> Color {
    s == 0 ? Color(red: 1, green: 0.36, blue: 0.36) : Color(red: 0.24, green: 0.94, blue: 0.94)
  }
  static func name(_ s: Int) -> String { s == 0 ? "A" : "B" }
  static func clock(_ t: Double) -> String { String(format: "%02d:%02d", Int(t) / 60, Int(t) % 60) }
  static func bpm(_ grid: DJGrid?, rate: Double = 1) -> String {
    guard let grid else { return "—" }
    return String(format: "%.1f", grid.bpm * rate)
  }
}

private struct DJConsole: View {
  let session: DJSession
  let immersive: Bool
  let resize: (() -> Void)?
  let close: () -> Void
  @State private var editing: DJEditor?
  @Environment(\.accessibilityReduceMotion) private var reduce
  private var s: DJSession { session }
  var body: some View {
    GeometryReader { proxy in
      let wide = proxy.size.width >= 700
      let short = proxy.size.height < 620
      let w = proxy.size.width
      VStack(spacing: 6) {
        header
        if let step = s.tutorial {
          HStack {
            Text(
              [
                s.paused ? "① 请先恢复总控，再点轨道播放键" : "① 轻点任一轨的播放键", "② 按住黑胶前后转动，再松手",
                "③ 轻点 Hot Cue 设置或跳转", "④ 左右拖动中央混音推子",
              ][step]
            )
            .font(.callout.weight(.medium))
            Spacer()
            Button("结束") { s.tutorial = nil }
          }.padding(10).background(.thinMaterial, in: .rect(cornerRadius: 14))
        }
        if !short { timeline }
        ScrollViewReader { scroller in
          ScrollView {
            VStack(spacing: 10) {
              if short { timeline }
              if wide {
                let middle = min(308, max(214, w * 0.275))
                let deckWidth = (w - middle - 52) / 2
                let size = min(deckWidth - 50, max(172, proxy.size.height - 490))
                HStack(alignment: .top, spacing: 12) {
                  deck(0, size: size).frame(maxWidth: .infinity)
                  DJMixerPanel(s: s).frame(width: middle)
                  deck(1, size: size).frame(maxWidth: .infinity)
                }
              } else {
                Picker(
                  "选择轨道", selection: Binding(get: { s.selectedDeck }, set: { s.selectedDeck = $0 })
                ) {
                  Text("A").tag(0)
                  Text("B").tag(1)
                }.pickerStyle(.segmented)
                deck(s.selectedDeck, size: max(110, min(305, w - 80)), compact: true).id(
                  s.selectedDeck)
                DJMixerPanel(s: s, includeCross: s.automatic)
              }
            }
            .padding(.vertical, 6)
          }.scrollIndicators(.hidden)
            .onChange(of: s.tutorial) { _, step in
              guard let step, wide || (step != 0 && step != 3) else { return }
              let target = DJGuideTarget.anchor(
                step, step == 3 ? 0 : (wide ? s.dominant : s.selectedDeck))
              withAnimation(reduce ? nil : .easeInOut(duration: 0.25)) {
                scroller.scrollTo(target, anchor: .center)
              }
            }
        }
        if !wide && !s.automatic {
          DJCrossfader(s: s, transports: true)
        }
        queue
      }
      .padding(.horizontal, 12)
      .padding(.vertical, 4)
    }
    .buttonStyle(.plain)
    .onDisappear { s.releasePlatters() }
    .sheet(item: $editing) { item in DJCorrection(s: s, index: item.id) }
  }

  private var header: some View {
    HStack(spacing: 6) {
      Button(action: close) { Image(systemName: "xmark").frame(width: 34, height: 42) }
        .accessibilityLabel("结束混音并返回").accessibilityIdentifier("dj-exit")
      if let resize {
        Button(action: resize) {
          Image(
            systemName: immersive
              ? "arrow.down.right.and.arrow.up.left" : "arrow.up.left.and.arrow.down.right"
          )
          .frame(width: 32, height: 42)
        }
        .accessibilityLabel(immersive ? "收起全屏" : "全屏混音")
        .accessibilityIdentifier(immersive ? "dj-collapse" : "dj-expand")
      } else {
        Text("DJ").font(.title2.bold())
      }
      Spacer()
      Picker("混音模式", selection: Binding(get: { s.automatic }, set: { s.mode($0) })) {
        Text("自动").tag(true)
        Text("手动").tag(false)
      }.pickerStyle(.segmented).frame(maxWidth: 190).accessibilityIdentifier("dj-mode")
      Spacer()
      Button {
        s.mode(false)
        if s.tutorial == nil {
          s.queueOpen = false
          s.selectedDeck = s.dominant
          s.tutorial = 0
        } else {
          s.tutorial = nil
        }
      } label: {
        Image(systemName: "book").frame(width: 32, height: 42)
      }
      .accessibilityLabel("操作教程").accessibilityIdentifier("dj-tutorial")
      Button {
        s.pause()
      } label: {
        Image(systemName: s.paused ? "play.fill" : "pause.fill").frame(width: 36, height: 42)
      }.accessibilityLabel(s.paused ? "继续播放" : "暂停全部").accessibilityIdentifier("dj-pause")
    }
  }

  private var timeline: some View {
    VStack(spacing: 3) {
      HStack(spacing: 16) {
        ForEach(0..<2, id: \.self) { i in
          let song = s.sides[i]?.song
          HStack(spacing: 7) {
            Text(DJStyle.name(i)).bold().foregroundStyle(DJStyle.ink(i))
            ArtworkImage(url: song?.album?.artworkURL, cornerRadius: 4).frame(width: 32, height: 32)
            VStack(alignment: .leading, spacing: 1) {
              Text(song?.name ?? "空轨").font(.subheadline.bold())
              Text(song?.artistText ?? "").font(.caption).foregroundStyle(.secondary)
            }.lineLimit(1).frame(maxWidth: .infinity, alignment: .leading)
            Button {
              s.mode(false)
              editing = DJEditor(id: i)
            } label: {
              VStack(alignment: .trailing) {
                Text(DJStyle.bpm(s.tempo(i), rate: s.meters?[i].rate ?? 1) + " BPM")
                Text(s.confidence(i)).font(.caption2).foregroundStyle(.secondary)
              }.font(.caption.monospacedDigit())
            }.disabled(song == nil).accessibilityLabel("校正 \(DJStyle.name(i)) 轨节拍")
              .accessibilityValue(DJStyle.bpm(s.tempo(i)) + " BPM · " + s.confidence(i))
              .accessibilityIdentifier("dj-bpm-\(i)")
          }
          .id(song?.id)
          .transition(reduce ? .identity : .opacity.combined(with: .move(edge: .bottom)))
          .animation(reduce ? nil : .easeInOut(duration: 0.25), value: song?.id)
        }
      }
      ZStack {
        VStack(spacing: 2) {
          DJWave(s: s, index: 0)
          DJWave(s: s, index: 1)
        }
        Rectangle().fill(.white).frame(width: 1).allowsHitTesting(false)
      }.frame(height: 86)
      HStack {
        Text(s.loadingSide == nil ? s.note : s.status)
          .foregroundStyle(.secondary).lineLimit(1)
        Spacer()
        if s.loadingSide != nil {
          Button("取消装载") { s.cancelLoad() }
        } else if s.canLoadNext {
          Button("继续选曲") { s.loadNext() }.accessibilityIdentifier("dj-load-next")
        }
        let clock = s.clockLabel
        Text(verbatim: clock)
          .monospacedDigit().fixedSize()
          .accessibilityLabel(Text(verbatim: clock)).accessibilityIdentifier("dj-clock")
      }.font(.caption.monospacedDigit())
    }
  }

  private func deck(_ index: Int, size: CGFloat, compact: Bool = false) -> some View {
    DJDeckPanel(
      s: s, index: index, diameter: size, compact: compact, edit: { editing = DJEditor(id: index) })
  }

  private var queue: some View {
    VStack(alignment: .leading, spacing: 4) {
      Divider()
      HStack {
        Button {
          withAnimation(reduce ? nil : .snappy) { s.queueOpen.toggle() }
        } label: {
          Label("队列 \(s.queue.count)", systemImage: s.queueOpen ? "chevron.down" : "chevron.up")
            .font(.subheadline.bold()).frame(minHeight: 42)
        }.accessibilityIdentifier("dj-queue")
        Spacer()
        Picker("队列来源", selection: Binding(get: { s.source }, set: { s.select($0) })) {
          ForEach(DJSession.Source.allCases, id: \.self) { type in Text(type.rawValue).tag(type) }
        }.pickerStyle(.segmented).frame(maxWidth: 215)
      }
      if s.queueOpen || (s.queue.isEmpty && !s.queueNote.isEmpty) {
        HStack(spacing: 8) {
          if let index = s.standby, let track = s.sides[index] {
            Text(
              (s.meters?.blending == true ? "交接中 " : "待接入 ") + DJStyle.name(index) + " · "
                + track.song.name
            )
            .foregroundStyle(DJStyle.ink(index))
            .accessibilityIdentifier("dj-standby")
          }
          if !s.queueNote.isEmpty {
            Text(s.queueNote).foregroundStyle(.secondary)
          } else if s.localQueueOnly {
            Text("按当前队列匹配").foregroundStyle(.secondary)
          }
          Spacer(minLength: 0)
          if s.source == .favorites {
            Button {
              s.select(.favorites)
            } label: {
              Image(systemName: "arrow.clockwise").frame(width: 36, height: 30)
            }.accessibilityLabel("刷新我的喜欢")
          }
        }.font(.caption).lineLimit(1)
      }
      if s.queueOpen {
        ScrollView(.horizontal) {
          LazyHStack(spacing: 12) {
            ForEach(s.queue) { song in
              Menu {
                ForEach(0..<2, id: \.self) { i in
                  Button("装入 " + DJStyle.name(i)) {
                    s.mode(false)
                    s.loadManual(song, side: i)
                  }
                  .disabled(s.meters?[i].playing == true || s.loadingSide != nil)
                }
              } label: {
                HStack {
                  ArtworkImage(url: song.album?.artworkURL, cornerRadius: 6).frame(
                    width: 50, height: 50)
                  VStack(alignment: .leading) {
                    Text(song.name).bold().lineLimit(1)
                    if s.analyzingID == song.id {
                      Text("正在分析节拍")
                    } else if s.previewFailures.contains(song.id) {
                      Text("预分析失败 · 装载时重试")
                    } else if let record = s.cached(song.id), record.analysisVersion == 2 {
                      if let tempo = record.tempo {
                        Text(DJStyle.bpm(tempo) + " BPM · " + (record.key ?? "调性未知"))
                        Text(DJSession.reason(record.start)).foregroundStyle(.secondary)
                      } else {
                        Text(record.headIssue ?? "未检出稳定周期").foregroundStyle(.secondary)
                      }
                    } else {
                      Text("待分析").foregroundStyle(.secondary)
                    }
                  }.font(.caption)
                }.frame(width: 172, alignment: .leading)
              }
            }
          }
        }.frame(height: 58).accessibilityIdentifier("dj-upcoming")
      }
    }
  }
}

private struct DJEditor: Identifiable { let id: Int }
private struct DJCorrection: View {
  let s: DJSession
  let index: Int
  @Environment(\.dismiss) private var dismiss
  @State private var tempo = ""
  @State private var anchor = 0.0
  private var value: Double? { Double(tempo.replacingOccurrences(of: ",", with: ".")) }
  var body: some View {
    NavigationStack {
      Form {
        Section {
          if let grid = s.tempo(index) {
            LabeledContent(
              "节拍依据",
              value: grid.evidence == .manual
                ? "手动校正"
                : grid.evidence == .beatNet
                  ? "BeatNet 激活峰" : grid.evidence == .periodicity ? "分频能量周期" : "瞬态")
            if grid.evidence != .manual {
              LabeledContent(
                "节拍拟合度", value: grid.confidence.formatted(.percent.precision(.fractionLength(0))))
              LabeledContent("当前位置", value: s.confidence(index))
            }
          } else {
            Text("当前片段无法可靠定位节拍。").foregroundStyle(.secondary)
          }
          if let record = s.sides[index]?.record {
            LabeledContent("开头", value: DJSession.reason(record.head))
            if let issue = record.headIssue {
              Text(issue).font(.caption).foregroundStyle(.secondary)
            }
            if record.middle != nil || record.middleIssue != nil {
              LabeledContent("中段参考 BPM", value: DJStyle.bpm(record.middle))
              if let issue = record.middleIssue {
                Text(issue).font(.caption).foregroundStyle(.secondary)
              }
            }
            LabeledContent("结尾", value: DJSession.reason(record.tail))
            if let issue = record.tailIssue {
              Text(issue).font(.caption).foregroundStyle(.secondary)
            }
          }
          TextField("BPM", text: $tempo).keyboardType(.decimalPad)
          HStack {
            ForEach([0.5, 2.0], id: \.self) { x in
              Button(x < 1 ? "半速" : "倍速") {
                if let value { tempo = String(format: "%.2f", value * x) }
              }.buttonStyle(.bordered)
            }
          }
          Stepper(
            "首拍 \(anchor, specifier:"%.3f") 秒", value: $anchor,
            in: 0...(s.sides[index]?.duration ?? 0), step: 0.005)
          Button("标记当前位置") { anchor = s.meters?[index].time ?? 0 }
        } header: {
          Text("以播放头标记第一拍")
        } footer: {
          Text("输入 45–220 BPM。保存后按固定四拍小节覆盖整曲，切换至手动模式。")
        }
        Button("恢复自动分析") {
          s.correct(index, bpm: nil, anchor: 0)
          dismiss()
        }
      }.navigationTitle("校正节拍 · " + DJStyle.name(index))
        .toolbar {
          ToolbarItem(placement: .cancellationAction) { Button("取消") { dismiss() } }
          ToolbarItem(placement: .confirmationAction) {
            Button("保存") {
              s.correct(index, bpm: value, anchor: anchor)
              dismiss()
            }
            .disabled(!(45...220).contains(value ?? 0) || anchor >= (s.sides[index]?.duration ?? 0))
          }
        }
    }
    .onAppear {
      if let g = s.tempo(index) {
        tempo = String(format: "%.2f", g.bpm)
        anchor = s.grid(index)?.anchor ?? s.meters?[index].time ?? 0
      } else {
        anchor = s.meters?[index].time ?? 0
      }
    }
  }
}
