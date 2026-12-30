import XCTest
import UIKit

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

    // Observe the AVAudioSourceNode's reported time, not an animation counter.
    private func clockAdvanced(_ clock: XCUIElement, from value: String) -> Bool {
        let deadline = ProcessInfo.processInfo.systemUptime + 5
        while ProcessInfo.processInfo.systemUptime < deadline {
            if clock.exists {
                let actual = clock.identifier == "dj-restore" ? (clock.value as? String ?? "") : clock.label
                if actual.contains(" / "), actual != value { return true }
            }
            RunLoop.current.run(until: Date().addingTimeInterval(0.2))
        }
        return false
    }

    func testDJFromMainTab() {
        continueAfterFailure = false
        let app = XCUIApplication()
        app.launchEnvironment["MELOX_UI_PREVIEW"] = "1"
        app.launchEnvironment["MELOX_DJ_SIGNAL"] = "1"
        app.launchEnvironment["MELOX_DJ_EMPTY"] = "1"
        print("[DJ UI] main-launch")
        app.launch()
        XCUIDevice.shared.orientation = .portrait
        let tablet = UIDevice.current.userInterfaceIdiom == .pad
        let elements = app.descendants(matching: .any)
        func step(_ name: String, captureScreen: Bool = false) {
            print("[DJ UI] main-\(name)")
            XCTContext.runActivity(named: "DJ · main-" + name) { _ in
                if captureScreen && app.state == .runningForeground {
                    self.capture("dj-main-" + name, app: app)
                }
            }
        }
        func check(_ passed: Bool, _ name: String, file: StaticString = #filePath, line: UInt = #line) {
            if !passed { step("failed-" + name, captureScreen: true) }
            XCTAssertTrue(passed, "DJ · main-" + name, file: file, line: line)
        }
        func primary(_ title: String, icon: String) -> XCUIElement {
            let query = NSPredicate(format: "label == %@ OR identifier == %@ OR identifier == %@", title, title, icon)
            // Do not let a matching title in the page body satisfy a primary navigation check.
            if tablet { return app.cells.matching(query).firstMatch }
            return app.tabBars.buttons.matching(query).firstMatch
        }
        func hit(_ button: XCUIElement, _ name: String, timeout: TimeInterval = 6) {
            check(button.wait(for: \.isHittable, toEqual: true, timeout: timeout), name)
            button.tap()
        }
        let dj = primary("DJ 模式", icon: "opticaldisc")
        let home = primary("首页", icon: "house")
        check(dj.waitForExistence(timeout: 20), "primary-dj")
        if !tablet {
            XCTAssertGreaterThan(dj.frame.midY, app.frame.midY, "DJ must be in the bottom tab bar")
        }
        step("navigation", captureScreen: true)
        hit(dj, "open")
        let first = app.buttons["dj-track-900000"].firstMatch
        let second = app.buttons["dj-track-900001"].firstMatch
        let start = app.buttons["dj-start"].firstMatch
        check(first.waitForExistence(timeout: 8), "signals")
        check(!app.buttons["dj-current"].firstMatch.exists, "no-ordinary-track")
        check(start.exists && !start.isEnabled, "no-auto-start")
        hit(first, "assign-a")
        check(start.isEnabled, "a-selected")
        hit(app.buttons["dj-clear"].firstMatch, "cancel-selection")
        check(!start.isEnabled, "cleared")
        func choosePair() {
            hit(first, "load-a")
            hit(second, "load-b")
            check(app.buttons["dj-slot-0"].firstMatch.value as? String == "01-Pulse-120", "selected-a")
            check(app.buttons["dj-slot-1"].firstMatch.value as? String == "02-Pulse-125", "selected-b")
            hit(app.segmentedControls.buttons["专业手动"].firstMatch, "choose-manual")
        }
        choosePair()
        step("decks-selected", captureScreen: true)
        hit(start, "prepare")
        // An immediate cache hit can go directly to playback. Never introduce
        // an artificial preparation delay just to expose the cancel control.
        let cancel = app.buttons["dj-cancel"].firstMatch
        if cancel.exists && cancel.isHittable && cancel.label == "取消准备" {
            cancel.tap()
            check(first.waitForExistence(timeout: 6), "cancelled-before-takeover")
            step("preparation-cancelled")
            choosePair()
            hit(start, "start-after-cancel")
        } else {
            step("no-cancellable-window")
        }
        let outcome = elements.matching(NSPredicate(
            format: "identifier IN %@", ["dj-failure", "dj-exit"] as NSArray)).firstMatch
        if !outcome.waitForExistence(timeout: 90) {
            step("failed-preparing", captureScreen: true)
            let progress = elements["dj-stage"].firstMatch
            XCTFail("DJ preparation stalled at \(progress.exists ? progress.label : "no preparation view")")
            return
        }
        if outcome.identifier == "dj-failure" {
            step("failed-source", captureScreen: true)
            XCTFail("DJ preparation failed · \(outcome.label)")
            return
        }
        let clock = app.staticTexts["dj-clock"].firstMatch
        check(clock.waitForExistence(timeout: 5) && clock.label.contains("00:36"), "real-duration")
        let manual = app.segmentedControls.buttons["手动"].firstMatch
        check(manual.isSelected, "manual-active")
        check(clockAdvanced(clock, from: clock.label), "live-clock")
        let pause = app.buttons["dj-pause"].firstMatch
        hit(pause, "pause")
        check(pause.wait(for: \.label, toEqual: "继续播放", timeout: 5), "frozen")
        let frozen = clock.label
        step("workbench", captureScreen: true)
        hit(home, "leave-tab")
        hit(dj, "return-tab")
        check(clock.waitForExistence(timeout: 6) && clock.label == frozen && manual.isSelected, "same-session")
        hit(app.buttons["dj-expand"].firstMatch, "expand")
        let collapse = app.buttons["dj-collapse"].firstMatch
        check(collapse.waitForExistence(timeout: 6), "immersive")
        XCUIDevice.shared.orientation = .landscapeLeft
        check(collapse.wait(for: \.isHittable, toEqual: true, timeout: 6), "rotation")
        XCTAssertGreaterThan(app.frame.width, app.frame.height)
        check(clock.label == frozen, "rotation-clock")
        if tablet {
            let a = elements["dj-platter-0"].firstMatch
            let b = elements["dj-platter-1"].firstMatch
            check(a.exists && b.exists && a.frame.maxX < b.frame.minX, "separate-platters")
        }
        step("immersive-landscape", captureScreen: true)
        XCUIDevice.shared.orientation = .portrait
        hit(collapse, "collapse")
        check(collapse.waitForNonExistence(timeout: 6), "back-to-tab")
        hit(pause, "resume")
        check(clockAdvanced(clock, from: frozen), "resumed")
        let deckB = app.buttons["dj-play-1"].firstMatch
        hit(deckB, "start-b")
        check(deckB.wait(for: \.label, toEqual: "暂停 B 轨", timeout: 5), "b-running")
        check(app.buttons["dj-play-0"].firstMatch.label == "暂停 A 轨", "a-still-running")
        let waveB = elements["dj-wave-1"].firstMatch
        let deadline = ProcessInfo.processInfo.systemUptime + 5
        while waveB.value as? String == "00:00" && ProcessInfo.processInfo.systemUptime < deadline {
            RunLoop.current.run(until: Date().addingTimeInterval(0.2))
        }
        let timeB = waveB.value as? String ?? ""
        check(timeB.contains(":") && timeB != "00:00", "independent-b-clock")
        hit(deckB, "stop-b")
        check(deckB.wait(for: \.label, toEqual: "播放 B 轨", timeout: 5), "b-stopped")
        hit(home, "switch-playing")
        let accessory = app.buttons["dj-restore"].firstMatch
        check(accessory.waitForExistence(timeout: 6), "accessory")
        let awayTime = accessory.value as? String ?? ""
        check(awayTime.contains(" / ") && clockAdvanced(accessory, from: awayTime), "offscreen-clock")
        hit(accessory, "restore")
        check(clock.waitForExistence(timeout: 6) && manual.isSelected, "restored-manual")
        let auto = app.segmentedControls.buttons["自动"].firstMatch
        hit(auto, "auto")
        check(auto.wait(for: \.isSelected, toEqual: true, timeout: 5), "auto-active")
        hit(app.buttons["dj-exit"].firstMatch, "end")
        check(home.wait(for: \.isSelected, toEqual: true, timeout: 6), "previous-page")
        check(!accessory.exists, "player-still-empty")
        hit(dj, "reopen")
        check(first.waitForExistence(timeout: 6) && !start.isEnabled, "new-selection")
        step("returned", captureScreen: true)
    }

    func testDJFromNowPlaying() {
        continueAfterFailure = false
        let app = XCUIApplication()
        app.launchEnvironment["MELOX_UI_PREVIEW"] = "1"
        app.launchEnvironment["MELOX_DJ_SIGNAL"] = "1"
        app.launchEnvironment["MELOX_UI_PAGE"] = "queue"

        // Record the last successful step as well as the failing assertion. Do
        // this before XCTFail since this test stops at the first failure.
        func step(_ name: String, screenshot: Bool = false) {
            print("[DJ UI] \(name)")
            XCTContext.runActivity(named: "DJ · " + name) { _ in
                if screenshot && app.state == .runningForeground {
                    self.capture("dj-" + name, app: app)
                }
            }
        }
        func check(_ result: Bool, _ name: String, file: StaticString = #filePath, line: UInt = #line) {
            if !result { step("failed-" + name, screenshot: true) }
            XCTAssertTrue(result, "DJ · " + name, file: file, line: line)
        }
        func assertProgress(_ clock: XCUIElement, from label: String, stepName: String) {
            let moved = clockAdvanced(clock, from: label)
            if !moved { step("failed-" + stepName, screenshot: true) }
            XCTAssertTrue(moved, "DJ · \(stepName) from \(label)")
            XCTAssertTrue(clock.exists)
        }

        step("launch")
        app.launch()
        XCUIDevice.shared.orientation = .portrait
        let queue = app.buttons["queue-shuffle"].firstMatch
        let more = app.buttons["now-playing-more"].firstMatch
        let favorite = app.buttons["now-playing-favorite"].firstMatch
        check(queue.waitForExistence(timeout: 20), "now-playing-queue")
        check(more.wait(for: \.isHittable, toEqual: true, timeout: 8), "more-button")
        check(favorite.exists, "favorite-button")
        XCTAssertLessThanOrEqual(favorite.frame.maxX, more.frame.minX)
        step("now-playing")
        more.tap()
        let menu = app.descendants(matching: .any)
        let entry = menu["now-playing-dj-console"].firstMatch
        check(entry.waitForExistence(timeout: 5), "entry")
        check(menu["playback-effects-open"].firstMatch.exists, "effects-preserved")
        step("entry-menu", screenshot: true)
        entry.tap()
        let exit = app.buttons["dj-exit"].firstMatch
        let pause = app.buttons["dj-pause"].firstMatch
        let outcome = menu.matching(NSPredicate(
            format: "identifier IN %@", ["dj-failure", "dj-exit"] as NSArray)).firstMatch
        step("preparing")
        if !outcome.waitForExistence(timeout: 90) {
            step("failed-preparing", screenshot: true)
            let progress = menu["dj-stage"].firstMatch
            XCTFail("DJ preparation stalled at \(progress.exists ? progress.label : "no preparation view")")
            return
        }
        if outcome.identifier == "dj-failure" {
            step("failed-source", screenshot: true)
            XCTFail("DJ preparation failed · \(outcome.label)")
            return
        }
        check(exit.wait(for: \.isHittable, toEqual: true, timeout: 8), "exit-visible")
        let clock = app.staticTexts["dj-clock"].firstMatch
        check(clock.waitForExistence(timeout: 5), "clock")
        check(clock.label.contains("00:36"), "source-duration")
        step("automatic", screenshot: true)
        assertProgress(clock, from: clock.label, stepName: "running-clock")
        check(pause.wait(for: \.isHittable, toEqual: true, timeout: 5), "pause-button")
        pause.tap()
        check(pause.wait(for: \.label, toEqual: "继续播放", timeout: 5), "paused")
        let manual = app.segmentedControls.buttons["手动"].firstMatch
        check(manual.waitForExistence(timeout: 5), "manual-selector")
        manual.tap()
        let deckA = app.buttons["dj-play-0"].firstMatch
        check(deckA.waitForExistence(timeout: 5), "deck-a")
        let frozen = clock.label
        step("manual-portrait", screenshot: true)
        XCUIDevice.shared.orientation = .landscapeLeft
        check(manual.wait(for: \.isSelected, toEqual: true, timeout: 5), "manual-after-rotation")
        step("manual-landscape", screenshot: true)
        XCTAssertGreaterThan(app.frame.width, app.frame.height)
        XCTAssertEqual(clock.label, frozen, "Deck moved during master pause")
        if app.frame.height >= 700 {
            check(app.buttons["dj-play-1"].firstMatch.waitForExistence(timeout: 5), "deck-b")
            let a = menu["dj-platter-0"].firstMatch
            let b = menu["dj-platter-1"].firstMatch
            check(a.exists && b.exists, "two-platters")
            XCTAssertLessThan(a.frame.maxX, b.frame.minX)
        }
        XCUIDevice.shared.orientation = .portrait
        check(pause.wait(for: \.isHittable, toEqual: true, timeout: 5), "pause-after-rotation")
        pause.tap()
        assertProgress(clock, from: frozen, stepName: "resume-clock")
        step("deck-transport")
        check(deckA.wait(for: \.isEnabled, toEqual: true, timeout: 5), "deck-a-enabled")
        deckA.tap()
        check(deckA.wait(for: \.label, toEqual: "播放 A 轨", timeout: 5), "deck-a-stop")
        deckA.tap()
        check(deckA.wait(for: \.label, toEqual: "暂停 A 轨", timeout: 5), "deck-a-restart")
        let drawer = app.buttons["dj-queue"].firstMatch
        drawer.tap()
        check(menu["dj-upcoming"].firstMatch.waitForExistence(timeout: 5), "drawer")
        step("queue", screenshot: true)
        drawer.tap()
        exit.tap()
        check(exit.waitForNonExistence(timeout: 5), "dismissed")
        check(queue.wait(for: \.isHittable, toEqual: true, timeout: 5), "ordinary-queue-restored")
        check(more.isHittable, "more-restored")
        step("returned")
    }

    private func launchPlayer(page: String? = nil) -> XCUIApplication {
        let app = XCUIApplication()
        app.launchEnvironment["MELOX_UI_PREVIEW"] = "1"
        app.launchEnvironment["SONORA_PLAYER_SIGNALS"] = "1"
        if let page { app.launchEnvironment["MELOX_UI_PAGE"] = page }
        XCUIDevice.shared.orientation = .portrait
        app.launch()
        return app
    }

    private func hit(_ element: XCUIElement, timeout: TimeInterval = 10,
                     file: StaticString = #filePath, line: UInt = #line) {
        XCTAssertTrue(element.wait(for: \.isHittable, toEqual: true, timeout: timeout),
                      "Unreachable control: \(element)", file: file, line: line)
        element.tap()
    }

    // Artwork is deliberately hidden from VoiceOver inside a track button.
    // Check pixels of the local cyan/magenta artwork, not the button's spoken label.
    private func containsCover(_ element: XCUIElement) throws -> Bool {
        let image = try XCTUnwrap(element.screenshot().image.cgImage)
        let width = max(1, Int(element.frame.width))
        let height = max(1, Int(element.frame.height))
        let context = try XCTUnwrap(CGContext(
            data: nil, width: width, height: height, bitsPerComponent: 8,
            bytesPerRow: width * 4, space: CGColorSpaceCreateDeviceRGB(),
            bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue | CGBitmapInfo.byteOrder32Big.rawValue
        ))
        context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
        let bytes = try XCTUnwrap(context.data).assumingMemoryBound(to: UInt8.self)
        var cyan = 0
        var magenta = 0
        for i in stride(from: 0, to: width * height * 4, by: 4) {
            if bytes[i] < 75 && bytes[i + 1] > 180 && bytes[i + 2] > 180 { cyan += 1 }
            if bytes[i] > 180 && bytes[i + 1] < 75 && bytes[i + 2] > 180 { magenta += 1 }
        }
        return cyan > 100 && magenta > 100
    }

    private func checkCollection(_ app: XCUIApplication, album: Bool) throws {
        let first = app.buttons["collection-track-900000"].firstMatch
        let cover = app.descendants(matching: .any)["collection-detail-artwork"].firstMatch
        let menu = app.descendants(matching: .any)["collection-menu-900000"].firstMatch
        let page = album ? "album" : "playlist"
        for portrait in [true, false] {
            XCUIDevice.shared.orientation = portrait ? .portrait : .landscapeLeft
            XCTAssertTrue(cover.waitForExistence(timeout: 15))
            XCTAssertTrue(first.wait(for: \.isHittable, toEqual: true, timeout: 10))
            XCTAssertEqual(app.frame.height > app.frame.width, portrait)
            XCTAssertTrue(first.label.contains("Sonora"), "Keep the complete VoiceOver label")
            XCTAssertGreaterThanOrEqual(first.frame.height, 44)
            XCTAssertLessThanOrEqual(cover.frame.maxY, first.frame.minY)
            let deadline = ProcessInfo.processInfo.systemUptime + 6
            while try !containsCover(cover) && ProcessInfo.processInfo.systemUptime < deadline {
                RunLoop.current.run(until: Date().addingTimeInterval(0.2))
            }
            capture("sonora-\(page)-" + (portrait ? "portrait" : "landscape"), app: app)
            XCTAssertTrue(try containsCover(cover))
            XCTAssertEqual(try containsCover(first), !album)
            if album {
                XCTAssertTrue(menu.isHittable)
                XCTAssertGreaterThanOrEqual(menu.frame.width, 44)
                XCTAssertGreaterThanOrEqual(menu.frame.height, 44)
            }
        }
        XCUIDevice.shared.orientation = .portrait
    }

    func testSonoraAlbumFromNowPlaying() throws {
        continueAfterFailure = false
        let app = launchPlayer(page: "queue")
        hit(app.buttons["now-playing-more"].firstMatch, timeout: 20)
        let album = app.descendants(matching: .any)["now-playing-open-album"].firstMatch
        hit(album)
        try checkCollection(app, album: true)
        hit(app.descendants(matching: .any)["collection-menu-900000"].firstMatch)
        XCTAssertTrue(app.descendants(matching: .any)["播放下一首"].firstMatch.waitForExistence(timeout: 5))
    }

    func testSonoraHomePlaylistAndPlayback() throws {
        continueAfterFailure = false
        let app = launchPlayer()
        let card = app.descendants(matching: .any)["home-playlist-905000"].firstMatch
        XCTAssertTrue(card.wait(for: \.isHittable, toEqual: true, timeout: 20))
        let shortcut = app.buttons["home-action-hotSongs"].firstMatch
        XCTAssertTrue(shortcut.waitForExistence(timeout: 5))
        XCTAssertLessThan(card.frame.maxY, shortcut.frame.minY)
        capture("sonora-home-portrait", app: app)
        hit(card)
        try checkCollection(app, album: false)
        hit(app.buttons["collection-track-900001"].firstMatch)
        let tablet = UIDevice.current.userInterfaceIdiom == .pad
        let mini = app.buttons[tablet ? "tablet-mini-open" : "phone-mini-open"].firstMatch
        XCTAssertTrue(mini.wait(for: \.label, toEqual: "午后", timeout: 10))
        hit(mini)
        let toggle = app.buttons["now-playing-toggle"].firstMatch
        let progress = app.sliders["now-playing-progress"].firstMatch
        XCTAssertTrue(progress.waitForExistence(timeout: 10))
        func assertClockMoves() throws {
            let before = try XCTUnwrap(progress.value as? String)
            XCTAssertTrue(before.contains("0:36"))
            let deadline = ProcessInfo.processInfo.systemUptime + 6
            while progress.value as? String == before && ProcessInfo.processInfo.systemUptime < deadline {
                RunLoop.current.run(until: Date().addingTimeInterval(0.2))
            }
            let after = try XCTUnwrap(progress.value as? String)
            XCTAssertTrue(after.contains("0:36") && before != after)
        }
        try assertClockMoves()
        hit(toggle)
        XCTAssertTrue(toggle.wait(for: \.label, toEqual: "播放", timeout: 5))
        let paused = try XCTUnwrap(progress.value as? String)
        RunLoop.current.run(until: Date().addingTimeInterval(1.3))
        XCTAssertEqual(progress.value as? String, paused)
        hit(toggle)
        try assertClockMoves()
        hit(app.buttons["now-playing-next"].firstMatch)
        XCTAssertTrue(app.staticTexts["暮色"].firstMatch.waitForExistence(timeout: 8))
        try assertClockMoves()
        capture("sonora-player-next", app: app)
        hit(toggle)
    }

    func testSonoraRemoveUpcomingTrack() {
        continueAfterFailure = false
        let app = launchPlayer(page: "queue")
        let removed = app.buttons["queue-track-900001-0"].firstMatch
        let next = app.buttons["queue-track-900002-0"].firstMatch
        XCTAssertTrue(removed.wait(for: \.isHittable, toEqual: true, timeout: 20))
        removed.press(forDuration: 0.8)
        hit(app.descendants(matching: .any)["queue-remove-item"].firstMatch)
        XCTAssertTrue(removed.waitForNonExistence(timeout: 5))
        XCTAssertTrue(app.staticTexts["晨光"].firstMatch.exists)
        hit(next)
        XCTAssertTrue(app.staticTexts["暮色"].firstMatch.waitForExistence(timeout: 8))
        XCTAssertTrue(next.waitForNonExistence(timeout: 5))
    }

    func testQuickEffectsRotation() {
        continueAfterFailure = false
        XCUIDevice.shared.orientation = .portrait
        // The queue has a distinct, accessible control in both phone and tablet layouts.
        let app = launchPlayer(page: "queue")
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
        let custom = app.buttons["自定义"].firstMatch
        let equalizer = app.descendants(matching: .any)["effects-equalizer"].firstMatch
        let enabled = app.switches["effects-equalizer-enabled"].firstMatch
        hit(custom)
        XCTAssertTrue(custom.wait(for: \.isSelected, toEqual: true, timeout: 5))
        hit(equalizer)
        XCTAssertTrue(enabled.waitForExistence(timeout: 5))
        XCTAssertEqual(enabled.value as? String, "1")
        capture("sonora-equalizer", app: app)
        hit(app.navigationBars.buttons.firstMatch)
        hit(vocal)
        hit(equalizer)
        XCTAssertTrue(enabled.waitForExistence(timeout: 5))
        XCTAssertEqual(enabled.value as? String, "0")
        hit(app.navigationBars.buttons.firstMatch)
        let intelligent = app.buttons["智能音效"].firstMatch
        XCTAssertTrue(intelligent.waitForExistence(timeout: 5))
        if !intelligent.isHittable { app.swipeUp() }
        hit(intelligent)
        XCTAssertTrue(intelligent.wait(for: \.isSelected, toEqual: true, timeout: 5))
        XCTAssertFalse(app.switches["effects-mood-toggle"].firstMatch.exists)
        XCTAssertTrue(vocal.waitForExistence(timeout: 5))
        XCTAssertFalse(vocal.isSelected)
        if !vocal.isHittable { app.swipeDown() }
        hit(vocal)
        capture("sonora-effects", app: app)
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
