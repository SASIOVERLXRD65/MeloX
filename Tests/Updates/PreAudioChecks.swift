import Foundation

enum L10n {
    static var locale = Locale(identifier: "zh-Hans")
}

@main struct PreAudioChecks {
    @MainActor static func main() throws {
        let domain = "MeloX.Updates.\(UUID().uuidString)"
        let defaults = UserDefaults(suiteName: domain)!
        defer { defaults.removePersistentDomain(forName: domain) }
        let bundle = Bundle(path: CommandLine.arguments[1])!
        let notes = AppReleaseNotesLoader.load(from: bundle)!
        precondition(notes.version == "1.6.4")
        for locale in ["zh-Hans", "en"] {
            L10n.locale = Locale(identifier: locale)
            let highlights = notes.entries.map(ReleaseHighlight.init)
            precondition(highlights.map(\.symbol) == ["star.fill", "shuffle", "doc.text"])
            precondition(highlights.allSatisfy { $0.title != nil && !$0.detail.isEmpty })
            precondition(!notes.entries.joined().contains("AirPods"))
        }
        precondition(ReleaseHighlight("legacy").detail == "legacy")
        precondition(ReleaseHighlight("").title == nil)

        @MainActor func launch(_ version: String, _ build: String, fresh: Bool = false,
                               payload: AppReleaseNotes? = nil) -> AppReleaseNotesStore {
            AppReleaseNotesStore(currentVersion: version, currentBuild: build,
                hadCompletedOnboarding: !fresh, currentReleaseNotes: payload, defaults: defaults)
        }
        precondition(launch("1.6.2", "9110603", fresh: true).releaseNotesToPresent == nil)
        precondition(launch("1.6.2", "9110603", payload: notes).currentReleaseNotes == nil)
        precondition(launch("1.6.2", "9110604").releaseNotesToPresent == nil)
        let upgrade = launch("1.6.2", "9110604", payload: notes)
        precondition(upgrade.releaseNotesToPresent == notes)
        // An interrupted presentation is not an acknowledgement.
        precondition(launch("1.6.2", "9110604", payload: notes).releaseNotesToPresent == notes)
        upgrade.markCurrentVersionPresented()
        precondition(upgrade.releaseNotesToPresent == nil)
        let relaunch = launch("1.6.2", "9110604", payload: notes)
        precondition(relaunch.currentReleaseNotes == notes && relaunch.releaseNotesToPresent == nil)
        precondition(launch("1.6.1", "9110604", payload: notes).releaseNotesToPresent == nil)
        precondition(launch("1.6.2", "9110604", payload: notes).releaseNotesToPresent == nil)
        precondition(launch("1.7", "9110604", payload: notes).releaseNotesToPresent == notes)
        defaults.removePersistentDomain(forName: domain)
        defaults.set("1.6.4", forKey: "appReleaseNotes.lastPresentedVersion")
        precondition(launch("1.6.2", "9110604", payload: notes).releaseNotesToPresent == nil)
        defaults.removePersistentDomain(forName: domain)
        defaults.set("1.6.3", forKey: "appReleaseNotes.lastPresentedVersion")
        precondition(launch("1.6.2", "9110604", payload: notes).releaseNotesToPresent == notes)
        print("PASS: bilingual metadata, onboarding, upgrades, acknowledgement, rollback and migration")

        let bluetooth = PlaybackOutput(id: "1", name: "Lin’s AirPods Pro", transport: .bluetooth)
        let speaker = PlaybackOutput(id: "2", name: "AirPods Pro", transport: .speaker)
        let renamed = PlaybackOutput(id: "1", name: "Desk", transport: .bluetooth)
        precondition(bluetooth.symbol == "airpodspro" && speaker.symbol != bluetooth.symbol)
        precondition(renamed.symbol != bluetooth.symbol && renamed.name == "Desk")
        precondition([bluetooth] != [speaker] && [bluetooth] != [renamed])
        print("PASS: output label and symbol selection only (no hardware)")
    }
}
