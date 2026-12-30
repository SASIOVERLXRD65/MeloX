import SwiftUI

struct LibraryHistoryView: View {
    let searchQuery: String

    @Environment(LibraryStore.self) private var library
    @Environment(PlayerStore.self) private var player

    var body: some View {
        List {
            if player.historyRecorder.latestID != nil, !isSearching {
                HistorySyncStatus(recorder: player.historyRecorder)
            }
            if !displayedSongs.isEmpty {
                Button {
                    Task { await player.playAll(displayedSongs) }
                } label: {
                    Label(
                        isSearching
                            ? L10n.string("ui.common.play_search_results")
                            : L10n.string("ui.common.play_all"),
                        systemImage: "play.fill"
                    )
                }
            }

            ForEach(displayedSongs) { song in
                Button {
                    Task { await player.play(song, in: displayedSongs) }
                } label: {
                    TrackRowView(song: song, showsArtwork: true)
                }
                .buttonStyle(.plain)
            }
        }
        .listStyle(.plain)
        .refreshable {
            await library.refresh(force: true)
        }
        .overlay {
            if displayedSongs.isEmpty && (isSearching || player.historyRecorder.latestID == nil) {
                if isSearching {
                    ContentUnavailableView.search(
                        text: normalizedSearchQuery
                    )
                } else {
                    ContentUnavailableView(
                        "ui.library.no_history",
                        systemImage: "clock",
                        description: Text(
                            "ui.library.no_history.message"
                        )
                    )
                }
            }
        }
    }

    private var normalizedSearchQuery: String {
        normalizedLibrarySearchQuery(searchQuery)
    }

    private var isSearching: Bool {
        !normalizedSearchQuery.isEmpty
    }

    private var displayedSongs: [Song] {
        filterMusicCollectionTracks(
            library.recentSongs,
            query: normalizedSearchQuery
        )
    }
}

private struct HistorySyncStatus: View {
    let recorder: PlaybackHistoryRecorder

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            if recorder.pendingCount > 0 {
                Text(L10n.format("history.sync.pending", recorder.pendingCount))
                if recorder.waiting {
                    Button("history.sync.retry") { recorder.resumePending() }
                }
            } else if recorder.issue == nil {
                Text("history.sync.received")
            }
            switch recorder.issue {
            case .rejected: Text("history.sync.rejected")
            case .unconfirmed: Text("history.sync.unknown")
            case .queueFull: Text("history.sync.full")
            case nil: EmptyView()
            }
            if let id = recorder.latestID {
                Button(L10n.format("history.sync.check", String(id))) {
                    Task { await recorder.checkRecent() }
                }
                .disabled(recorder.readback == .checking)
            }
            switch recorder.readback {
            case .idle: EmptyView()
            case .checking: ProgressView()
            case .present: Text("history.sync.present")
            case .missing: Text("history.sync.missing")
            case .failed: Text("history.sync.failed")
            }
        }
        .buttonStyle(.borderless)
        .font(.footnote)
    }
}
