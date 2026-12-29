import XCTest

@MainActor
final class MeloXTabletUITests: XCTestCase {
    private func launch(page: String? = nil) -> XCUIApplication {
        let app = XCUIApplication()
        app.launchEnvironment["MELOX_UI_PREVIEW"] = "1"
        if let page { app.launchEnvironment["MELOX_UI_PAGE"] = page }
        app.launch()
        return app
    }

    private func capture(_ name: String, app: XCUIApplication) {
        let attachment = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        attachment.name = name
        attachment.lifetime = .keepAlways
        add(attachment)
    }

    private func assertExploreRowsAlign(app: XCUIApplication) throws {
        // Resolve all frames in one accessibility snapshot. Re-querying XCUIElement.frame
        // for every comparison repeatedly traverses the lazy grid on the simulator.
        var frames: [String: CGRect] = [:]
        var pending = [try app.snapshot()]
        while let node = pending.popLast() {
            let id = node.identifier
            if id.hasPrefix("explore-grid-") || id.hasPrefix("explore-featured-") {
                frames[id] = node.frame
            } else {
                pending.append(contentsOf: node.children)
            }
        }
        let firstGrid = try XCTUnwrap(frames["explore-grid-902004"])
        let secondGrid = try XCTUnwrap(frames["explore-grid-902005"])
        XCTAssertEqual(firstGrid.minY, secondGrid.minY, accuracy: 1.5, "Short and long playlist titles must leave covers aligned at the top.")
        let gridRow = frames.filter { $0.key.hasPrefix("explore-grid-") && abs($0.value.minY - firstGrid.minY) < 1.5 }
        let gridRight = try XCTUnwrap(gridRow.values.map(\.maxX).max())
        let visibleFeatured = frames.filter {
            $0.key.hasPrefix("explore-featured-") &&
                $0.value.minX >= firstGrid.minX - 1.5 && $0.value.maxX <= gridRight + 1.5
        }.values
        XCTAssertGreaterThan(visibleFeatured.count, 1)
        XCTAssertEqual(try XCTUnwrap(visibleFeatured.map(\.minX).min()), firstGrid.minX, accuracy: 1.5)
        XCTAssertEqual(try XCTUnwrap(visibleFeatured.map(\.maxX).max()), gridRight, accuracy: 1.5, "The feature row and playlist grid must share their right edge.")
    }

    func testDJFromNowPlaying() {
        continueAfterFailure = false
        XCUIDevice.shared.orientation = .portrait
        let app = XCUIApplication()
        app.launchEnvironment["MELOX_UI_PREVIEW"] = "1"
        app.launchEnvironment["MELOX_DJ_SIGNAL"] = "1"
        app.launchEnvironment["MELOX_UI_PAGE"] = "queue"
        app.launch()
        let queue = app.buttons["queue-shuffle"].firstMatch
        let more = app.buttons["now-playing-more"].firstMatch
        XCTAssertTrue(queue.waitForExistence(timeout: 20))
        XCTAssertTrue(more.wait(for: \.isHittable, toEqual: true, timeout: 8))
        XCTAssertTrue(app.buttons["now-playing-favorite"].firstMatch.exists)
        more.tap()
        let menu = app.descendants(matching: .any)
        let entry = menu["now-playing-dj-console"].firstMatch
        XCTAssertTrue(entry.waitForExistence(timeout: 5))
        XCTAssertTrue(menu["playback-effects-open"].firstMatch.exists)
        entry.tap()
        let exit = app.buttons["dj-exit"].firstMatch
        let pause = app.buttons["dj-pause"].firstMatch
        XCTAssertTrue(exit.wait(for: \.isHittable, toEqual: true, timeout: 90))
        let clock = menu["dj-clock"].firstMatch
        XCTAssertTrue(clock.waitForExistence(timeout: 5))
        let previous = clock.label
        func assertProgress(from label: String) {
            let change = XCTNSPredicateExpectation(
                predicate: NSPredicate(format: "label != %@", label), object: clock)
            XCTAssertEqual(XCTWaiter.wait(for: [change], timeout: 5), .completed)
        }
        assertProgress(from: previous)
        pause.tap()
        XCTAssertTrue(pause.wait(for: \.label, toEqual: "继续播放", timeout: 5))
        let manual = app.segmentedControls.buttons["手动"].firstMatch
        XCTAssertTrue(manual.waitForExistence(timeout: 5))
        manual.tap()
        XCTAssertTrue(app.buttons["dj-play-0"].firstMatch.waitForExistence(timeout: 5))
        let frozen = clock.label
        capture("dj-manual-portrait", app: app)
        XCUIDevice.shared.orientation = .landscapeLeft
        XCTAssertGreaterThan(app.frame.width, app.frame.height)
        XCTAssertTrue(manual.wait(for: \.isSelected, toEqual: true, timeout: 5))
        XCTAssertEqual(clock.label, frozen)
        if app.frame.height >= 700 {
            XCTAssertTrue(app.buttons["dj-play-1"].firstMatch.waitForExistence(timeout: 5))
            let a = menu["dj-platter-0"].firstMatch
            let b = menu["dj-platter-1"].firstMatch
            XCTAssertTrue(a.exists && b.exists)
            XCTAssertLessThan(a.frame.maxX, b.frame.minX)
        }
        capture("dj-manual-landscape", app: app)
        XCUIDevice.shared.orientation = .portrait
        XCTAssertTrue(pause.wait(for: \.isHittable, toEqual: true, timeout: 5))
        pause.tap()
        assertProgress(from: frozen)
        let drawer = app.buttons["dj-queue"].firstMatch
        drawer.tap()
        XCTAssertTrue(menu["dj-upcoming"].firstMatch.waitForExistence(timeout: 5))
        drawer.tap()
        exit.tap()
        XCTAssertTrue(exit.waitForNonExistence(timeout: 5))
        XCTAssertTrue(queue.wait(for: \.isHittable, toEqual: true, timeout: 5))
        XCTAssertTrue(more.isHittable)
    }

    func testQuickEffectsRotation() {
        continueAfterFailure = false
        XCUIDevice.shared.orientation = .portrait
        // The queue has a distinct, accessible control in both phone and tablet layouts.
        let app = launch(page: "queue")
        let queue = app.buttons["queue-shuffle"].firstMatch
        let more = app.buttons["now-playing-more"].firstMatch
        let favorite = app.buttons["now-playing-favorite"].firstMatch
        let done = app.buttons["playback-effects-done"].firstMatch
        let vocal = app.buttons["悦耳人声"].firstMatch

        func openEffects() {
            XCTAssertTrue(more.wait(for: \.isHittable, toEqual: true, timeout: 5))
            XCTAssertTrue(favorite.wait(for: \.isHittable, toEqual: true, timeout: 5))
            XCTAssertLessThanOrEqual(favorite.frame.maxX, more.frame.minX, "Favorite must sit to the left of More.")
            more.tap()
            let menu = app.descendants(matching: .any)
            XCTAssertFalse(menu["now-playing-menu-favorite"].firstMatch.exists)
            let effects = menu["playback-effects-open"].firstMatch
            XCTAssertTrue(effects.waitForExistence(timeout: 5))
            XCTAssertTrue(menu["playback-output-open"].firstMatch.exists)
            effects.tap()
            XCTAssertTrue(done.wait(for: \.isHittable, toEqual: true, timeout: 5))
        }

        func returnToQueue() {
            done.tap()
            XCTAssertTrue(done.waitForNonExistence(timeout: 5))
            XCTAssertTrue(queue.wait(for: \.isHittable, toEqual: true, timeout: 5))
        }

        XCTAssertTrue(queue.waitForExistence(timeout: 20))
        XCTAssertLessThan(app.frame.width, app.frame.height)
        openEffects()
        let intelligent = app.buttons["智能音效"].firstMatch
        XCTAssertTrue(intelligent.waitForExistence(timeout: 5))
        intelligent.tap()
        XCTAssertTrue(intelligent.wait(for: \.isSelected, toEqual: true, timeout: 5))
        XCTAssertFalse(app.switches["effects-mood-toggle"].firstMatch.exists)
        XCTAssertTrue(vocal.waitForExistence(timeout: 5))
        XCTAssertFalse(vocal.isSelected)
        vocal.tap()
        XCTAssertTrue(vocal.wait(for: \.isSelected, toEqual: true, timeout: 5))

        XCUIDevice.shared.orientation = .landscapeLeft
        XCTAssertGreaterThan(app.frame.width, app.frame.height)
        XCTAssertTrue(done.wait(for: \.isHittable, toEqual: true, timeout: 5))
        XCTAssertTrue(vocal.isSelected)
        returnToQueue()

        openEffects()
        XCTAssertTrue(vocal.isSelected)
        XCUIDevice.shared.orientation = .portrait
        XCTAssertLessThan(app.frame.width, app.frame.height)
        XCTAssertTrue(done.wait(for: \.isHittable, toEqual: true, timeout: 5))
        XCTAssertTrue(vocal.isSelected)
        returnToQueue()
    }

    func testPlaybackOutputPanel() {
        XCUIDevice.shared.orientation = .landscapeLeft
        let app = launch(page: "queue")
        let more = app.buttons["now-playing-more"].firstMatch
        XCTAssertTrue(more.waitForExistence(timeout: 20))
        more.tap()
        let output = app.descendants(matching: .any)["playback-output-open"].firstMatch
        XCTAssertTrue(output.waitForExistence(timeout: 5))
        output.tap()
        let name = app.staticTexts["playback-output-name"].firstMatch
        XCTAssertTrue(name.waitForExistence(timeout: 5))
        XCTAssertFalse(name.label.isEmpty)
        capture("system-output", app: app)
    }

    func testVersionNotesOnceAfterUpgrade() {
        XCUIDevice.shared.orientation = .landscapeLeft
        // Use normal launch, since the design preview suppresses launch dialogs.
        let app = XCUIApplication()
        app.launchArguments = ["-melox.hasCompletedOnboarding", "YES",
                               "-checksUpdatesOnLaunch", "NO",
                               "-appReleaseNotes.lastPresentedVersion", "0.0.1"]
        app.launch()
        let next = app.buttons["release-notes-continue"]
        XCTAssertTrue(next.waitForExistence(timeout: 20))
        capture("offline-notes", app: app)
        next.tap()
        XCTAssertTrue(next.waitForNonExistence(timeout: 5))
        let account = app.buttons["tablet-sidebar-account"]
        XCTAssertTrue(account.waitForExistence(timeout: 10))
        app.terminate()
        app.launch()
        XCTAssertTrue(account.waitForExistence(timeout: 20))
        XCTAssertFalse(next.waitForExistence(timeout: 3))
        XCTAssertTrue(account.isHittable)
    }

    func testQueueShufflePressAndApply() {
        XCUIDevice.shared.orientation = .portrait
        let app = launch(page: "queue")
        let shuffle = app.buttons["queue-shuffle"]
        let cancel = app.buttons["shuffle-cancel"]
        let apply = app.buttons["shuffle-apply"]
        XCTAssertTrue(shuffle.waitForExistence(timeout: 20))
        let initialFrame = shuffle.frame
        XCTAssertFalse(shuffle.isSelected)
        shuffle.press(forDuration: 0.75)
        XCTAssertTrue(cancel.waitForExistence(timeout: 3))
        cancel.tap()
        XCTAssertTrue(cancel.waitForNonExistence(timeout: 3))
        XCTAssertFalse(shuffle.isSelected, "A long press must never toggle shuffle on release.")

        shuffle.press(forDuration: 0.75)
        XCTAssertTrue(app.segmentedControls.firstMatch.waitForExistence(timeout: 3))
        app.segmentedControls.firstMatch.buttons.element(boundBy: 2).tap()
        // Drag the actual pad between the picker and footer. The player
        // behind the sheet also exposes a slider for seeking.
        let picker = app.segmentedControls.firstMatch
        let center = picker.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 1))
            .withOffset(CGVector(dx: 0, dy: (apply.frame.minY - picker.frame.maxY) / 2))
        center.press(forDuration: 0.25, thenDragTo: center.withOffset(CGVector(dx: 85, dy: -45)))
        capture("shuffle-drag", app: app)
        apply.tap()
        XCTAssertTrue(apply.waitForNonExistence(timeout: 3))
        XCTAssertTrue(shuffle.isSelected)
        XCTAssertEqual(shuffle.frame.width, initialFrame.width, accuracy: 1)
        XCTAssertEqual(shuffle.frame.height, initialFrame.height, accuracy: 1)

        shuffle.tap()
        XCTAssertFalse(shuffle.isSelected)
        XCTAssertFalse(apply.exists)
        shuffle.press(forDuration: 0.75)
        XCTAssertTrue(apply.waitForExistence(timeout: 3))
        XCTAssertTrue(app.segmentedControls.firstMatch.buttons.element(boundBy: 2).isSelected)
        capture("shuffle-restored", app: app)
        cancel.tap()
        XCTAssertTrue(cancel.waitForNonExistence(timeout: 3))
        shuffle.tap()
        XCTAssertTrue(shuffle.isSelected)
        app.buttons["tablet-page-lyrics"].tap()
        XCTAssertTrue(app.buttons["tablet-page-lyrics"].isSelected)
        app.buttons["tablet-page-queue"].tap()
        XCTAssertTrue(shuffle.waitForExistence(timeout: 3))
        XCTAssertTrue(shuffle.isSelected)
    }

    func testIPadNavigationAndPlayerRotation() {
        XCUIDevice.shared.orientation = .landscapeLeft
        let app = launch()
        XCTAssertTrue(app.buttons["tablet-mini-open"].waitForExistence(timeout: 20))
        XCTAssertGreaterThan(app.frame.width, app.frame.height)
        XCTAssertTrue(app.buttons["tablet-sidebar-account"].waitForExistence(timeout: 10), "The iPad should open with the sidebar visible.")
        let search = app.cells["magnifyingglass"].firstMatch
        XCTAssertTrue(search.exists)
        XCTAssertLessThan(search.frame.minY, 160, "Sidebar navigation should start near the native toolbar.")
        XCTAssertTrue(app.buttons["navigation-recognition"].exists, "Song recognition must stay available in the primary toolbar.")
        Thread.sleep(forTimeInterval: 3)
        capture("ipad-landscape-home", app: app)

        app.buttons["tablet-mini-lyrics"].tap()
        XCTAssertTrue(app.buttons["tablet-player-collapse"].waitForExistence(timeout: 10))
        XCTAssertTrue(app.buttons["tablet-page-lyrics"].isSelected, "The lyrics shortcut must open the lyrics page.")
        Thread.sleep(forTimeInterval: 2)
        capture("ipad-landscape-lyrics", app: app)

        XCUIDevice.shared.orientation = .portrait
        Thread.sleep(forTimeInterval: 3)
        XCTAssertLessThan(app.frame.width, app.frame.height)
        XCTAssertTrue(app.buttons["tablet-player-collapse"].isHittable)
        XCTAssertTrue(app.buttons["tablet-page-lyrics"].isSelected)
        capture("ipad-portrait-lyrics", app: app)

        app.buttons["tablet-player-collapse"].tap()
        XCTAssertTrue(app.buttons["tablet-mini-queue"].waitForExistence(timeout: 10))
        app.buttons["tablet-mini-queue"].tap()
        XCTAssertTrue(app.buttons["tablet-player-collapse"].waitForExistence(timeout: 10))
        XCTAssertTrue(app.buttons["tablet-page-queue"].isSelected, "The queue shortcut must open the queue page.")
        Thread.sleep(forTimeInterval: 2)
        capture("ipad-portrait-queue", app: app)
    }

    func testLargeTextKeepsPlayerControlsReachable() {
        XCUIDevice.shared.orientation = .landscapeLeft
        let app = XCUIApplication()
        app.launchEnvironment["MELOX_UI_PREVIEW"] = "1"
        app.launchEnvironment["MELOX_UI_PAGE"] = "lyrics"
        app.launchArguments = ["-UIPreferredContentSizeCategoryName", "UICTContentSizeCategoryAccessibilityXL"]
        app.launch()
        XCTAssertTrue(app.buttons["tablet-player-collapse"].waitForExistence(timeout: 20))
        XCTAssertTrue(app.buttons["tablet-player-collapse"].isHittable)
        XCTAssertTrue(app.buttons["tablet-page-lyrics"].isSelected)
        capture("ipad-accessibility-lyrics", app: app)
    }

    func testSidebarKeepsHomeLibraryCategoriesAccessible() {
        XCUIDevice.shared.orientation = .landscapeLeft
        let app = XCUIApplication()
        app.launchEnvironment["MELOX_UI_PREVIEW"] = "1"
        app.launchEnvironment["MELOX_UI_LIBRARY_HOME"] = "1"
        app.launch()
        XCTAssertTrue(app.buttons["tablet-mini-open"].waitForExistence(timeout: 20))
        let albums = app.descendants(matching: .any)["专辑"].firstMatch
        XCTAssertTrue(albums.waitForExistence(timeout: 10), "A library category placed on Home must remain in the iPad sidebar.")
        albums.tap()
        XCTAssertTrue(app.staticTexts["收藏专辑"].waitForExistence(timeout: 10))
    }

    func testSidebarAccountStaysPinnedWhileCategoriesScroll() {
        XCUIDevice.shared.orientation = .landscapeLeft
        let app = XCUIApplication()
        app.launchEnvironment["MELOX_UI_PREVIEW"] = "1"
        app.launchArguments = ["-UIPreferredContentSizeCategoryName", "UICTContentSizeCategoryAccessibilityXL"]
        app.launch()
        XCTAssertTrue(app.buttons["tablet-mini-open"].waitForExistence(timeout: 20))
        let account = app.buttons["tablet-sidebar-account"]
        XCTAssertTrue(account.waitForExistence(timeout: 10))
        XCTAssertEqual(app.buttons.matching(identifier: "tablet-sidebar-account").count, 1)
        XCTAssertTrue(account.isHittable, "The account must remain visible even with a long sidebar.")
        XCTAssertLessThan(app.frame.maxY - account.frame.maxY, 100, "The account belongs in the fixed bottom bar.")
        let originalFrame = account.frame
        let search = app.cells["magnifyingglass"].firstMatch
        XCTAssertTrue(search.isHittable)
        let sidebar = app.collectionViews.firstMatch
        XCTAssertTrue(sidebar.exists)
        XCTAssertLessThan(sidebar.frame.maxX, app.frame.width / 2)
        sidebar.swipeUp()
        sidebar.swipeUp()
        XCTAssertFalse(search.isHittable, "The sidebar categories must actually scroll for this check.")
        XCTAssertTrue(account.isHittable)
        XCTAssertEqual(account.frame.minY, originalFrame.minY, accuracy: 1.5)
        XCTAssertEqual(account.frame.maxY, originalFrame.maxY, accuracy: 1.5)
        capture("ipad-landscape-sidebar-scrolled", app: app)
        account.tap()
        XCTAssertTrue(app.navigationBars["MeloX"].waitForExistence(timeout: 10))
    }

    func testToplistKeepsTracksVisibleInBothOrientations() {
        XCUIDevice.shared.orientation = .landscapeLeft
        let app = launch()
        let chart = app.buttons["home-action-hotSongs"]
        XCTAssertTrue(chart.waitForExistence(timeout: 20))
        chart.tap()
        let firstTrack = app.buttons["collection-track-901000"]
        XCTAssertTrue(firstTrack.waitForExistence(timeout: 20))
        XCTAssertTrue(firstTrack.isHittable, "The first track must be visible without scrolling past the cover.")
        let artwork = app.descendants(matching: .any)["collection-detail-artwork"].firstMatch
        XCTAssertTrue(artwork.exists)
        XCTAssertLessThanOrEqual(artwork.frame.width, 340)
        XCTAssertLessThan(artwork.frame.maxY, firstTrack.frame.minY, "Tracks should span the page below the artwork and metadata.")
        let share = app.buttons["collection-toolbar-share"]
        let more = app.buttons["collection-toolbar-more"]
        XCTAssertTrue(share.exists && more.exists)
        XCTAssertEqual(share.frame.midY, more.frame.midY, accuracy: 1.5)
        XCTAssertEqual(share.frame.height, more.frame.height, accuracy: 1.5)
        Thread.sleep(forTimeInterval: 2)
        capture("ipad-landscape-toplist", app: app)

        XCUIDevice.shared.orientation = .portrait
        Thread.sleep(forTimeInterval: 3)
        XCTAssertTrue(firstTrack.isHittable)
        XCTAssertLessThanOrEqual(artwork.frame.width, 340)
        capture("ipad-portrait-toplist", app: app)
    }

    func testExploreFeaturedShelfLeavesRoomForMorePlaylists() throws {
        XCUIDevice.shared.orientation = .landscapeLeft
        let app = launch()
        let discover = app.cells["safari"].firstMatch
        XCTAssertTrue(discover.waitForExistence(timeout: 20))
        discover.tap()
        let featured = app.descendants(matching: .any)["explore-featured-902000"].firstMatch
        let nextFeatured = app.descendants(matching: .any)["explore-featured-902001"].firstMatch
        let gridCard = app.descendants(matching: .any)["explore-grid-902004"].firstMatch
        XCTAssertTrue(featured.waitForExistence(timeout: 20))
        XCTAssertLessThanOrEqual(featured.frame.width, 300)
        XCTAssertLessThanOrEqual(featured.frame.height, 390)
        XCTAssertTrue(nextFeatured.isHittable, "The iPad should display a row of feature cards.")
        XCTAssertTrue(gridCard.isHittable, "The next section must remain visible without scrolling past the feature.")
        try assertExploreRowsAlign(app: app)
        Thread.sleep(forTimeInterval: 2)
        capture("ipad-landscape-discover", app: app)

        XCUIDevice.shared.orientation = .portrait
        Thread.sleep(forTimeInterval: 3)
        XCTAssertLessThanOrEqual(featured.frame.height, 390)
        XCTAssertTrue(gridCard.isHittable)
        try assertExploreRowsAlign(app: app)
        capture("ipad-portrait-discover", app: app)
    }
}
