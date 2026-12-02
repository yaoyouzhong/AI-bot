import XCTest
@testable import AIBotBridge

final class MacDefaultPetTests: XCTestCase {
    func testOriginalFallbackHasUprightPixelsAndTwoDistinctSteps() throws {
        let pet = try XCTUnwrap(MacByteSprout.animation)
        XCTAssertEqual(pet.width, 112); XCTAssertEqual(pet.height, 112)
        XCTAssertEqual(pet.delays, [240, 240]); XCTAssertEqual(pet.frames.count, 2)
        func pixel(_ frame: Int, _ x: Int, _ y: Int) -> UInt16 {
            MacTab5Mailbox.u16(pet.frames[frame], (y * pet.width + x) * 2)
        }
        XCTAssertEqual(pixel(0, 57, 8), 0x07ff) // Antenna at the top.
        XCTAssertEqual(pixel(0, 50, 30), 0x07e0) // Green eye, not vertically flipped.
        XCTAssertEqual(pixel(0, 0, 0), 0)
        XCTAssertEqual(pixel(0, 55, 100), 0x07ff)
        XCTAssertEqual(pixel(1, 55, 100), 0)
        XCTAssertNotEqual(pet.frames[0], pet.frames[1])
        let decoded = try MacPetAnimation(data: pet.encode())
        XCTAssertEqual(decoded.frames, pet.frames)
    }
    func testEmptyProfileSendsFallbackForBothSlotsWithoutCreatingSelectionFiles() throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let cache = MacPetCache(directory: directory), assets = MacTab5Assets()
        assets.updatePets([cache.selection("claude"), cache.selection("codex")])
        let ids = try XCTUnwrap(assets.projection()["assetIds"] as? [Any])
        let first = try XCTUnwrap(ids[0] as? String), second = try XCTUnwrap(ids[1] as? String)
        XCTAssertEqual(first, second); XCTAssertTrue(ids[2] is NSNull)
        XCTAssertTrue(assets.hasPending)
        XCTAssertFalse(FileManager.default.fileExists(atPath: directory.path))
        let chunks = assets.batch(8)
        XCTAssertFalse(chunks.isEmpty)
        XCTAssertTrue(chunks.allSatisfy { [0, 1].contains($0["slot"] as? Int ?? -1) && $0["frames"] as? Int == 2 })
        assets.acknowledge("\(first),\(second),-")
        XCTAssertFalse(assets.hasPending); XCTAssertNil(assets.projection()["resource"])
    }
    func testSelectedPetWinsAndTemporaryMissingSelectionRetainsLastGoodAsset() throws {
        let assets = MacTab5Assets()
        assets.updatePets([nil, nil])
        let original = try XCTUnwrap(assets.projection()["assetIds"] as? [Any])
        let selected = MacPetAnimation(width: 2, height: 2, delays: [120],
                                       frames: [Data([0, 0xf8, 0, 0xf8, 0, 0xf8, 0, 0xf8])])
        assets.updatePets([selected, nil])
        let updated = try XCTUnwrap(assets.projection()["assetIds"] as? [Any])
        XCTAssertNotEqual(updated[0] as? String, original[0] as? String)
        XCTAssertEqual(updated[1] as? String, original[1] as? String)
        assets.updatePets([nil, nil])
        let retained = try XCTUnwrap(assets.projection()["assetIds"] as? [Any])
        XCTAssertEqual(retained[0] as? String, updated[0] as? String)
        let broken = MacPetAnimation(width: 2, height: 2, delays: [120], frames: [Data()])
        assets.updatePets([broken, nil])
        XCTAssertEqual((assets.projection()["assetIds"] as? [Any])?[0] as? String, updated[0] as? String)
        // Out-of-range dimensions must also retain the prior selection.
        let oversized = MacPetAnimation(width: 121, height: 1, delays: [120], frames: [Data(repeating: 0, count: 242)])
        assets.updatePets([oversized, nil])
        XCTAssertEqual((assets.projection()["assetIds"] as? [Any])?[0] as? String, updated[0] as? String)
    }
}

extension MacDefaultPetTests {
    private func isolatedPetCache() -> (URL, MacPetCache) {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        addTeardownBlock { try? FileManager.default.removeItem(at: root) }
        return (root, MacPetCache(directory: root))
    }

    private func animation(_ pixel: UInt8) throws -> Data {
        try MacPetAnimation(width: 120, height: 120, delays: Array(repeating: 120, count: 6),
                            frames: Array(repeating: Data(repeating: pixel, count: 120*120*2), count: 6)).encode()
    }

    func testESPSelectedResourcesReuseEncodingForOneHundredSnapshots() throws {
        let (_, cache) = isolatedPetCache()
        try cache.select("claude", data: animation(1))
        try cache.select("codex", data: animation(2))
        let first = cache.resources()
        XCTAssertEqual(first.count, 2)
        guard first.count == 2 else { return }
        XCTAssertEqual(cache.resourceBuildCount, 2)
        for _ in 0..<100 {
            let next = cache.resources()
            XCTAssertEqual(next.map(\.kind), first.map(\.kind))
            XCTAssertEqual(next.map(\.data), first.map(\.data))
            XCTAssertEqual(next.map(\.revision), first.map(\.revision))
        }
        XCTAssertEqual(cache.resourceBuildCount, 2)
    }

    func testESPReplacingOnePetKeepsOtherEncoding() throws {
        let (_, cache) = isolatedPetCache()
        try cache.select("claude", data: animation(1))
        try cache.select("codex", data: animation(2))
        let old = cache.resources()
        guard old.count == 2 else { return XCTFail("Two slots required") }
        let replacement = try animation(3)
        try cache.select("claude", data: replacement)
        let new = cache.resources()
        guard new.count == 2 else { return XCTFail("Two slots required") }
        XCTAssertEqual(new.map(\.data), [replacement, old[1].data])
        XCTAssertNotEqual(new[0].revision, old[0].revision)
        XCTAssertEqual(new[1].revision, old[1].revision)
        XCTAssertEqual(cache.resourceBuildCount, 3)
    }

    func testESPRestoreDefaultKeepsOtherEncoding() throws {
        let (root, cache) = isolatedPetCache()
        try cache.select("claude", data: animation(1))
        try cache.select("codex", data: animation(2))
        let fallback = try animation(4)
        try fallback.write(to: root.appendingPathComponent("claude-default.apet"))
        let old = cache.resources()
        guard old.count == 2 else { return XCTFail("Two slots required") }
        try cache.restore("claude")
        let new = cache.resources()
        guard new.count == 2 else { return XCTFail("Two slots required") }
        XCTAssertEqual(new.map(\.data), [fallback, old[1].data])
        XCTAssertNotEqual(new[0].revision, old[0].revision)
        XCTAssertEqual(new[1].revision, old[1].revision)
        XCTAssertEqual(cache.resourceBuildCount, 3)
    }

    func testESPMissingResourceRecoversAfterDefaultImport() throws {
        let (root, cache) = isolatedPetCache()
        try cache.select("codex", data: animation(2))
        let old = cache.resources()
        XCTAssertEqual(old.map(\.kind), [.codexPetAnimation])
        guard old.count == 1 else { return }
        let source = root.appendingPathComponent("fixture/firmware/include/img")
        try FileManager.default.createDirectory(at: source, withIntermediateDirectories: true)
        for (owner, width) in [("claude", 111), ("codex", 120)] {
            let words = String(repeating: "0x1234,", count: width*120)
            let text = (0..<6).map { "\(owner)_sprite_\($0)[\(width*120)] PROGMEM = {\(words)};" }.joined(separator: "\n")
            try Data(text.utf8).write(to: source.appendingPathComponent(owner+"_sprite.h"))
        }
        try cache.importDefaults(from: root.appendingPathComponent("fixture"))
        let new = cache.resources()
        XCTAssertEqual(new.map(\.kind), [.claudePetAnimation, .codexPetAnimation])
        guard new.count == 2 else { return }
        XCTAssertEqual(try MacPetAnimation(data: new[0].data).frames.count, 6)
        XCTAssertEqual(new[1].data, old[0].data)
        XCTAssertEqual(new[1].revision, old[0].revision)
        let count = cache.resourceBuildCount
        XCTAssertEqual(cache.resources().map(\.revision), new.map(\.revision))
        XCTAssertEqual(cache.resourceBuildCount, count)
    }
}

extension MacDefaultPetTests {
    func testESPBothPetAcknowledgementsResetOnNewConnection() throws {
        let (_, cache) = isolatedPetCache()
        try cache.select("claude", data: animation(1))
        try cache.select("codex", data: animation(2))
        let pets = cache.resources()
        XCTAssertEqual(pets.count, 2)
        var confirmations = MacAcknowledgedResources()
        for pet in pets {
            XCTAssertFalse(confirmations.contains(pet.kind, pet.data))
            confirmations.record(pet.kind, pet.data)
        }
        for pet in cache.resources() { XCTAssertTrue(confirmations.contains(pet.kind, pet.data)) }
        confirmations.reset()
        for pet in cache.resources() { XCTAssertFalse(confirmations.contains(pet.kind, pet.data)) }
        XCTAssertEqual(cache.resourceBuildCount, 2)
    }
}
