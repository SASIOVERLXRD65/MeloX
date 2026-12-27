import SwiftUI

struct ReleaseNotesView: View {
    @Environment(AppSettings.self) private var settings
    @Environment(PlayerStore.self) private var player

    let releaseNotes: AppReleaseNotes?
    let currentVersion: String

    @State private var showsResetConfirmation = false
    @State private var isResettingSettings = false
    @State private var hasResetPlayerSettings = false

    init(
        releaseNotes: AppReleaseNotes?,
        currentVersion: String = Bundle.main.appVersion
    ) {
        self.releaseNotes = releaseNotes
        self.currentVersion = currentVersion
    }

    var body: some View {
        Form {
            Section {
                if let releaseNotes {
                    ReleaseHighlights(notes: releaseNotes, version: currentVersion)
                        .padding(.vertical, 12)
                } else {
                    ContentUnavailableView(
                        "ui.release_notes.empty.title",
                        systemImage: "doc.text.magnifyingglass",
                        description: Text("ui.release_notes.empty.invalid_build")
                    )
                }
            } footer: {
                if let previousVersion = releaseNotes?.displayPreviousVersion {
                    Text(L10n.format("ui.release_notes.version_range", previousVersion, currentVersion))
                }
            }

            Section {
                Button(role: .destructive) {
                    showsResetConfirmation = true
                } label: {
                    HStack {
                        Label(
                            hasResetPlayerSettings
                                ? L10n.string("ui.release_notes.reset.completed")
                                : L10n.string("ui.release_notes.reset.action"),
                            systemImage: hasResetPlayerSettings
                                ? "checkmark.circle"
                                : "arrow.counterclockwise"
                        )

                        Spacer()

                        if isResettingSettings {
                            ProgressView()
                        }
                    }
                }
                .disabled(
                    isResettingSettings || hasResetPlayerSettings
                )
                .confirmationDialog(
                    "ui.release_notes.reset.confirmation",
                    isPresented: $showsResetConfirmation,
                    titleVisibility: .visible
                ) {
                    Button("ui.release_notes.reset.confirm", role: .destructive) {
                        resetPlayerSettings()
                    }
                    Button("ui.common.cancel", role: .cancel) {}
                } message: {
                    Text("ui.release_notes.reset.confirmation_message")
                }
            } header: {
                Text("ui.release_notes.section.tuning")
            } footer: {
                VStack(alignment: .leading, spacing: 8) {
                    Label(
                        "ui.release_notes.reset.warning",
                        systemImage: "exclamationmark.triangle.fill"
                    )
                    .foregroundStyle(.orange)

                    Text(
                        resetScopeDescription
                    )
                }
            }
        }
        .navigationTitle("ui.release_notes.title")
        .navigationBarTitleDisplayMode(.inline)
    }

    private var resetScopeDescription: String {
        if AppFeatureAvailability.downloads {
            return L10n.string("ui.release_notes.reset.scope.downloads")
        }
        return L10n.string("ui.release_notes.reset.scope")
    }

    private func resetPlayerSettings() {
        guard !isResettingSettings else { return }
        isResettingSettings = true

        Task { @MainActor in
            await PlayerSettingsResetter.reset(
                settings: settings,
                player: player
            )
            isResettingSettings = false
            hasResetPlayerSettings = true
        }
    }
}
