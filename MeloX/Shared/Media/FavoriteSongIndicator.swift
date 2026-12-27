import SwiftUI

/// Keep the same slot while an optimistic library edit is confirmed or rolled back.
struct FavoriteSongIndicator: View {
    @Environment(LibraryStore.self) private var library
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let song: Song

    var body: some View {
        let liked = song.id > 0 && !song.isPodcastProgram && library.contains(song: song)
        Image(systemName: "star.fill")
            .font(.system(size: 13))
            .foregroundStyle(Color.secondary)
            .frame(width: 16, height: 16)
            .opacity(liked ? 1 : 0)
            .animation(reduceMotion ? nil : .easeInOut(duration: 0.18), value: liked)
            .allowsHitTesting(false)
            .accessibilityHidden(true)
    }
}
