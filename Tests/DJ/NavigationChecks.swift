import Foundation

enum L10n { static func string(_ key: String) -> String { key } }
enum ContentFeature { case downloads, cloudMusic, podcasts, listeningHistory }
enum AppFeatureAvailability { static let downloads = true }

@main struct NavigationChecks {
  @MainActor static func main() {
    let suite = UUID().uuidString
    let defaults = UserDefaults(suiteName: suite)!
    defer { defaults.removePersistentDomain(forName: suite) }
    let layout = NavigationTabLayout(defaults: defaults)
    let primary = AppTab.primary(layout[.tabBar].visibleItems)
    precondition(primary == [.home, .explore, .dj, .library, .search])
    precondition(layout[.library].visibleItems.contains(.libraryCloud))
    precondition(AppTab.dj.systemImage == "opticaldisc" && AppTab.dj.requiredContentFeature == nil)
    precondition(!layout[.home].order.contains(.dj) && !layout[.tabBar].order.contains(.dj))
    layout.setTab(.libraryCloud, visible: true, in: .tabBar)
    layout.reorder([.explore, .home, .libraryCloud, .library], in: .tabBar)
    let saved = layout[.tabBar].visibleItems
    precondition(saved == [.explore, .home, .libraryCloud, .library])
    let restored = NavigationTabLayout(defaults: defaults)
    precondition(restored[.tabBar].visibleItems == saved)
    precondition(AppTab.primary(saved) == [.explore, .home, .dj, .libraryCloud, .library, .search])
    precondition(AppTab.primary([.dj, .search, .dj]) == [.dj, .search])
    restored.reset()
    precondition(AppTab.primary(restored[.tabBar].visibleItems) == primary)
    defaults.removePersistentDomain(forName: suite)
    defaults.set(
      ["home", "libraryCloud", "explore", "library"], forKey: "melox.navigation.tabOrder")
    let previous = NavigationTabLayout(defaults: defaults)
    precondition(
      AppTab.primary(previous[.tabBar].visibleItems) == [
        .home, .libraryCloud, .dj, .explore, .library, .search,
      ])
    precondition(!previous[.library].visibleItems.contains(.libraryCloud))
    print("PASS: native DJ tab, five defaults, custom order, legacy Cloud placement and reset")
  }
}
