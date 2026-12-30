import SwiftUI
import UniformTypeIdentifiers

/// A staging area, independent from PlayerStore's queue. Neither browsing nor
/// assigning a record takes the audio route away from ordinary playback.
struct DJStartPage: View {
  private enum Shelf: String, CaseIterable {
    case local = "本地音乐"
    case queue = "播放队列"
    case favorites = "我的喜欢"
    case downloads = "已下载"

    var symbol: String {
      switch self {
      case .local: "folder"
      case .queue: "music.note.list"
      case .favorites: "heart"
      case .downloads: "arrow.down.circle"
      }
    }
  }
  let goBack: () -> Void
  @Environment(DJWorkspace.self) private var workspace
  @Environment(PlayerStore.self) private var player
  @Environment(LibraryStore.self) private var library
  @Environment(DownloadStore.self) private var downloads
  @Environment(\.accessibilityReduceMotion) private var reduce
  @State private var shelf: Shelf = .local
  @State private var songs = [Song]()
  @State private var chosen = [Song?](repeating: nil, count: 2)
  @State private var slot = 0
  @State private var manual = false
  @State private var query = ""
  @State private var pending = false
  @State private var message: String?
  @State private var importing = false
  @State private var imports = [URL]()
  @State private var revision = 0

  var body: some View {
    ZStack(alignment: .top) {
      RadialGradient(
        colors: [Color(red: 0.12, green: 0.2, blue: 0.24), .clear],
        center: .top, startRadius: 12, endRadius: 470
      )
      .ignoresSafeArea().allowsHitTesting(false)
      ScrollView {
        VStack(spacing: 16) {
          HStack {
            Button(action: goBack) {
              Image(systemName: "chevron.left").frame(width: 38, height: 38)
            }.buttonStyle(.glass).buttonBorderShape(.circle)
              .accessibilityLabel("返回上一页").accessibilityIdentifier("dj-back")
            Text("DJ 模式").font(.title2.bold())
            Spacer()
            if let song = player.currentSong, !song.isPodcastProgram {
              Button {
                workspace.begin()
              } label: {
                Label("接入当前播放", systemImage: "waveform")
                  .font(.callout.weight(.medium)).lineLimit(1).minimumScaleFactor(0.75)
              }
              .buttonStyle(.glass).accessibilityIdentifier("dj-current")
            }
          }
          HStack(spacing: 12) {
            assignment(0)
            assignment(1)
          }
          Picker("启动模式", selection: $manual) {
            Text("自动 DJ").tag(false)
            Text("专业手动").tag(true)
          }.pickerStyle(.segmented).accessibilityIdentifier("dj-launch-mode")
          HStack {
            Button {
              chosen = [nil, nil]
              slot = 0
            } label: {
              Image(systemName: "arrow.counterclockwise").frame(width: 40, height: 38)
            }.buttonStyle(.glass).buttonBorderShape(.circle).disabled(
              chosen.allSatisfy { $0 == nil }
            )
            .accessibilityLabel("清空选曲").accessibilityIdentifier("dj-clear")
            Button(action: start) {
              Label("开始混音", systemImage: "play.fill")
                .font(.headline).frame(maxWidth: .infinity, minHeight: 38)
                .foregroundStyle(.black)
            }.buttonStyle(.glassProminent).tint(.white)
              .disabled(chosen[0] == nil || pending)
              .accessibilityIdentifier("dj-start")
          }
          HStack {
            Menu {
              Picker("选曲来源", selection: $shelf) {
                ForEach(
                  Shelf.allCases.filter { AppFeatureAvailability.downloads || $0 != .downloads },
                  id: \.self
                ) { source in
                  Label(source.rawValue, systemImage: source.symbol).tag(source)
                }
              }
            } label: {
              HStack {
                Label(shelf.rawValue, systemImage: shelf.symbol)
                Image(systemName: "chevron.down").font(.caption)
              }.font(.headline)
            }.accessibilityIdentifier("dj-source")
            Spacer()
            if shelf == .local {
              Button {
                importing = true
              } label: {
                Label("导入音频", systemImage: "plus")
              }
              .font(.subheadline).buttonStyle(.glass).disabled(pending)
            }
          }.padding(.top, 4)
          if pending {
            ProgressView(shelf == .favorites ? "正在读取全部收藏" : "正在读取音源")
          } else {
            if let message {
              Text(message).font(.callout).foregroundStyle(.secondary)
              Button("重新读取") { revision += 1 }.buttonStyle(.glass)
            }
            if !songs.isEmpty {
              HStack {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                TextField("搜索歌曲或歌手", text: $query).submitLabel(.search)
              }.padding(12).background(.thinMaterial, in: .capsule)
              LazyVStack(spacing: 2) {
                ForEach(filtered, id: \.id) { song in row(song) }
              }
            } else if message == nil {
              ContentUnavailableView(
                shelf == .local ? "导入可播放的本地音频" : "此来源暂无歌曲",
                systemImage: "opticaldisc",
                description: Text("先选择 A 轨，再指定 B 轨或让自动 DJ 从此来源接歌。"))
            }
          }
        }.frame(maxWidth: 740).padding(.horizontal, 18).padding(.vertical, 12)
          .frame(maxWidth: .infinity)
      }
      .scrollDismissesKeyboard(.interactively)
    }
    .onChange(of: shelf) { _, _ in
      query = ""
      pending = true
      songs = []
      revision += 1
    }
    .task(id: revision) { await readShelf() }
    .fileImporter(
      isPresented: $importing, allowedContentTypes: [.audio], allowsMultipleSelection: true
    ) {
      result in
      do {
        imports = try result.get()
        query = ""
        revision += 1
      } catch { message = "无法打开所选文件。" }
    }
  }

  private var filtered: [Song] {
    guard !query.isEmpty else { return songs }
    return songs.filter {
      $0.name.localizedCaseInsensitiveContains(query)
        || $0.artistText.localizedCaseInsensitiveContains(query)
    }
  }

  private func assignment(_ index: Int) -> some View {
    let song = chosen[index]
    let color = DJStyle.ink(index)
    return Button {
      slot = index
    } label: {
      VStack(spacing: 7) {
        HStack {
          Text(DJStyle.name(index)).font(.headline.bold()).foregroundStyle(color)
          Spacer()
          Image(systemName: slot == index ? "circle.inset.filled" : "circle").foregroundStyle(color)
        }
        ZStack {
          Circle().fill(.black)
          ForEach(0..<7, id: \.self) { ring in
            Circle().stroke(.white.opacity(0.13), lineWidth: 0.7).padding(CGFloat(ring) * 3 + 3)
          }
          if let song {
            ArtworkImage(url: song.album?.artworkURL, cornerRadius: 0)
              .frame(width: 40, height: 40).clipShape(.circle)
          } else {
            Image(systemName: "plus").font(.title3).foregroundStyle(color)
          }
        }.frame(width: 86, height: 86)
        Text(song?.name ?? (index == 1 && !manual ? "自动选曲" : "选择歌曲"))
          .font(.subheadline.weight(.semibold)).lineLimit(1)
      }
      .padding(13).frame(maxWidth: .infinity)
      .background(.ultraThinMaterial, in: .rect(cornerRadius: 22))
      .overlay(RoundedRectangle(cornerRadius: 22).stroke(color.opacity(slot == index ? 0.9 : 0.18)))
    }.buttonStyle(.plain)
      .accessibilityIdentifier("dj-slot-\(index)")
      .accessibilityValue(song?.name ?? "空轨")
  }

  private func row(_ song: Song) -> some View {
    Button {
      withAnimation(reduce ? nil : .easeInOut(duration: 0.18)) {
        if chosen[1 - slot]?.id == song.id { chosen[1 - slot] = nil }
        chosen[slot] = song
        if chosen[1 - slot] == nil { slot = 1 - slot }
      }
    } label: {
      HStack(spacing: 12) {
        ArtworkImage(url: song.album?.artworkURL, cornerRadius: 6).frame(width: 42, height: 42)
        VStack(alignment: .leading, spacing: 3) {
          Text(song.name).font(.body.weight(.medium))
          Text(song.artistText).font(.caption).foregroundStyle(.secondary)
        }.lineLimit(1)
        Spacer()
        if let index = chosen.firstIndex(where: { $0?.id == song.id }) {
          Text(DJStyle.name(index)).bold().foregroundStyle(DJStyle.ink(index))
        } else {
          Image(systemName: "plus").foregroundStyle(.secondary)
        }
      }.padding(.vertical, 6).contentShape(Rectangle())
    }.buttonStyle(.plain).accessibilityIdentifier("dj-track-\(song.id)")
  }

  private func start() {
    guard let first = chosen[0], !pending else { return }
    workspace.begin(
      DJStart(
        first: first, second: chosen[1], candidates: songs,
        favorites: shelf == .favorites, manual: manual))
  }

  private func readShelf() async {
    pending = true
    message = nil
    defer { if !Task.isCancelled { pending = false } }
    do {
      let items: [Song]
      switch shelf {
      case .queue: items = player.queue
      case .downloads: items = downloads.downloadedSongs
      case .favorites:
        guard library.isLoggedIn else {
          message = "登录后可从「我的喜欢」选曲。"
          return
        }
        items = try await DJWork.limit(.seconds(45)) { [library] in
          try await library.favoriteSongsForPlayback()
        }
        guard library.isLoggedIn else { throw DJError.unavailable }
      case .local:
        #if DEBUG && targetEnvironment(simulator)
          if MeloXDesignPreview.usesDJSignals {
            items = MeloXDesignPreview.songs
            break
          }
        #endif
        let files = imports
        imports = []
        var failures = 0
        for file in files {
          try Task.checkCancellation()
          do { try await LocalMusicLibrary.shared.importFile(file) } catch { failures += 1 }
        }
        try Task.checkCancellation()
        if failures > 0 { message = "有 \(failures) 个文件无法导入。" }
        items = try await LocalMusicLibrary.shared.tracks().map(\.song)
      }
      try Task.checkCancellation()
      var seen = Set<Int>()
      songs = items.filter { !$0.isPodcastProgram && seen.insert($0.id).inserted }
    } catch {
      if !Task.isCancelled { message = "无法读取此来源，请重试或切换来源。" }
    }
  }
}
