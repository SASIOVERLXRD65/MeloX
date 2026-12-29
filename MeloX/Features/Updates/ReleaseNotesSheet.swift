import SwiftUI

struct ReleaseNotesSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Environment(AppReleaseNotesStore.self) private var store
    let releaseNotes: AppReleaseNotes

    var body: some View {
        ScrollView {
            ReleaseHighlights(notes: releaseNotes, version: store.currentVersion)
                .padding(28)
                .padding(.top, 20)
        }
        .safeAreaInset(edge: .bottom) {
            Button { dismiss() } label: {
                Text("ui.release_notes.start")
                    .font(.headline)
                    .frame(maxWidth: .infinity)
            }
            .buttonStyle(.glassProminent)
            .controlSize(.large)
            .accessibilityIdentifier("release-notes-continue")
            .padding(20)
            .background(.regularMaterial)
        }
        .interactiveDismissDisabled()
    }
}

struct ReleaseHighlights: View {
    let notes: AppReleaseNotes
    let version: String

    private var highlights: [ReleaseHighlight] {
        let entries = notes.entries
        if AppFeatureAvailability.downloads { return entries.map(ReleaseHighlight.init) }
        let terms = L10n.values("ui.release_notes.download_terms")
            .flatMap { $0.split(separator: "|").map(String.init) }
        return entries.filter { entry in
            !terms.contains { entry.localizedCaseInsensitiveContains($0) }
        }.map(ReleaseHighlight.init)
    }

    var body: some View {
        let items = highlights
        VStack(spacing: 26) {
            VStack(spacing: 12) {
                Image("MeloXLogo")
                    .resizable()
                    .scaledToFit()
                    .frame(width: 80, height: 80)
                    .accessibilityHidden(true)
                Text("ui.release_notes.whats_new")
                    .font(.largeTitle.bold())
                    .accessibilityAddTraits(.isHeader)
                Text("Sonora \(version) (\(Bundle.main.appBuildNumber))")
                    .foregroundStyle(.secondary)
            }
            .multilineTextAlignment(.center)
            .frame(maxWidth: .infinity)

            ForEach(items.indices, id: \.self) { index in
                let item = items[index]
                HStack(alignment: .top, spacing: 16) {
                    Image(systemName: item.symbol)
                        .font(.title2)
                        .foregroundStyle(Color.accentColor)
                        .frame(width: 44, height: 44)
                        .glassEffect(.regular, in: .circle)
                        .accessibilityHidden(true)
                    VStack(alignment: .leading, spacing: 4) {
                        if let title = item.title {
                            Text(verbatim: title).font(.headline)
                        }
                        Text(verbatim: item.detail)
                            .foregroundStyle(.secondary)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                }
                .accessibilityElement(children: .combine)
            }

            if items.isEmpty {
                Text("ui.release_notes.empty.no_public_changes")
            }
        }
        .frame(maxWidth: 540)
        .frame(maxWidth: .infinity)
    }
}
