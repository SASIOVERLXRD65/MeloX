import Foundation
import Observation

@MainActor
@Observable
final class AppReleaseNotesStore {
    private enum Key {
        // Earlier versions stored only the release derived from the 91-prefixed build.
        static let legacy = "appReleaseNotes.lastPresentedVersion"
        static let confirmed = "appReleaseNotes.confirmedBundle"
    }

    private struct Installation: Codable {
        let version: String
        let build: String

        func isNewer(than other: Installation) -> Bool {
            let order = AppVersion.compare(version, to: other.version)
            return order == .orderedDescending || (order == .orderedSame
                && AppVersion.compare(build, to: other.build) == .orderedDescending)
        }
    }

    let currentVersion: String
    let currentBuild: String
    let currentReleaseNotes: AppReleaseNotes?
    private(set) var releaseNotesToPresent: AppReleaseNotes?

    @ObservationIgnored private let defaults: UserDefaults

    init(
        currentVersion: String,
        currentBuild: String,
        hadCompletedOnboarding: Bool,
        currentReleaseNotes: AppReleaseNotes?,
        defaults: UserDefaults = .standard
    ) {
        self.currentVersion = currentVersion
        self.currentBuild = currentBuild
        self.defaults = defaults

        let release = AppVersion.releaseVersion(fromBuildNumber: currentBuild) ?? currentVersion
        self.currentReleaseNotes = currentReleaseNotes.flatMap {
            AppVersion.isEquivalent($0.version, to: release) ? $0 : nil
        }

        let current = Installation(version: currentVersion, build: currentBuild)
        if let data = defaults.data(forKey: Key.confirmed),
           let previous = try? JSONDecoder().decode(Installation.self, from: data) {
            guard current.isNewer(than: previous) else { return }
        } else if let legacy = defaults.string(forKey: Key.legacy) {
            switch AppVersion.compare(release, to: legacy) {
            case .orderedAscending: return
            case .orderedSame:
                markCurrentVersionPresented()
                return
            case .orderedDescending: break
            }
        }

        // Onboarding takes precedence on a fresh install. Never lower the
        // stored baseline on rollback, or consume a missing upgrade payload.
        guard hadCompletedOnboarding else {
            markCurrentVersionPresented()
            return
        }
        releaseNotesToPresent = self.currentReleaseNotes
    }

    func markCurrentVersionPresented() {
        let current = Installation(version: currentVersion, build: currentBuild)
        if let data = try? JSONEncoder().encode(current) {
            defaults.set(data, forKey: Key.confirmed)
        }
        defaults.set(AppVersion.releaseVersion(fromBuildNumber: currentBuild) ?? currentVersion,
                     forKey: Key.legacy)
        releaseNotesToPresent = nil
    }
}
