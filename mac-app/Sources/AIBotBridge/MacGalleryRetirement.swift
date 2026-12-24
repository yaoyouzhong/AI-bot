import Foundation
import CryptoKit
import Darwin
import os

// The receipt travels with the staged directory. It never contains a chain of receipts.
struct MacGalleryReceipt: Codable {
    struct Baseline: Codable { let pack: Data, guide: Data }
    let packHash: String
    let desktop: [String:String]
    let previous: Baseline?
    static let name = ".gallery-receipt"
    static let log = Logger(subsystem: "AI-bot", category: "gallery-retirement")

    func write(to root: URL) throws {
        let encoder = PropertyListEncoder()
        encoder.outputFormat = .binary
        let bytes = try encoder.encode(self)
        try (Data(MacTab5Protocol.sha256(bytes).utf8) + bytes).write(to: root.appendingPathComponent(Self.name), options: .atomic)
    }

    static func decode(_ data: Data, pack: Data) -> Self? {
        let bytes = Data(data.dropFirst(64))
        guard data.prefix(64) == Data(MacTab5Protocol.sha256(bytes).utf8),
              let value = try? PropertyListDecoder().decode(Self.self, from: bytes),
              value.packHash == MacTab5Protocol.sha256(pack) else { return nil }
        return value
    }

    static func baseline(_ root: URL, pack: Data) -> Baseline? {
        guard let data = MacGalleryRetirement(root)?.read(name, limit: 40) else { return nil }
        return decode(data, pack: pack)?.previous
    }
}

// Pin the outgoing directory across rename. Never follow a link or recursively
// remove an old tree, even if it has the expected backup name.
final class MacGalleryRetirement {
    private let fd: Int32
    private static let flags = O_RDONLY | O_DIRECTORY | O_NOFOLLOW | O_CLOEXEC
    init?(_ root: URL) {
        let handle = open(root.path, Self.flags)
        guard handle >= 0 else { return nil }
        fd = handle
    }
    private init(fd: Int32) { self.fd = fd }
    deinit { close(fd) }

    // Older imports did not retain the outer SHA256SUMS. Only page-linked,
    // digest-bearing sources can be attributed. Leave unproven extras alone.
    private func legacySources(_ old: MacTab5GalleryManifest, works: [MacTab5Artwork]) -> [String:String] {
        let child = openat(fd, "desktop", Self.flags)
        guard child >= 0 else { return [:] }
        let desktop = MacGalleryRetirement(fd: child)
        guard let data = desktop.read("desktop-index.relative.json", limit: 16),
              let index = try? JSONDecoder().decode(MacGalleryDesktopIndex.self, from: data),
              let catalog = desktop.read("catalog.json", limit: 16),
              let object = try? MacTab5Protocol.object(catalog),
              object["category"] as? String == old.category, MacTab5Protocol.integer(object["schema"]) == 1,
              (object["works"] as? [[String:Any]])?.count == works.count else { return [:] }
        let used = Set(index.pages.flatMap { $0.parts.map(\.source) })
        guard used == Set(index.sources.keys) else { return [:] }
        var hashes = [String:String]()
        for source in index.sources.values {
            guard ["jpg","jpeg","png","webp","tif","tiff","heic","avif"].contains((source.path as NSString).pathExtension.lowercased()),
                  !source.path.hasSuffix("/"), MacTab5Protocol.isHex(source.sha256, count: 64),
                  hashes.updateValue(source.sha256, forKey: source.path) == nil else { return [:] }
        }
        do { try index.validate(category: old.category, works: works, hashes: hashes, previewHashes: old.files) }
        catch { return [:] }
        return hashes
    }

    private func matches(_ url: URL) -> Bool {
        var a = stat(), b = stat()
        return fstat(fd, &a) == 0 && lstat(url.path, &b) == 0 && a.st_dev == b.st_dev && a.st_ino == b.st_ino
    }

    private func file(_ parent: Int32, _ name: String, limit: Int) -> (FileHandle, stat)? {
        let n = openat(parent, name, O_RDONLY | O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC)
        guard n >= 0 else { return nil }
        let handle = FileHandle(fileDescriptor: n, closeOnDealloc: true)
        var info = stat()
        guard fstat(n, &info) == 0, info.st_mode & S_IFMT == S_IFREG, info.st_nlink == 1,
              info.st_size > 0, info.st_size <= limit * 1024 * 1024 else { return nil }
        return (handle, info)
    }

    func read(_ name: String, limit: Int) -> Data? {
        guard let (handle, info) = file(fd, name, limit: limit),
              let data = try? handle.read(upToCount: Int(info.st_size)), data.count == info.st_size else { return nil }
        return data
    }

    private var pack: Data?
    private var receipt: Data?
    private var manifest: MacTab5GalleryManifest?
    private var managed: MacGalleryReceipt?

    func prepare(category: String, incoming: MacTab5GalleryManifest) -> MacGalleryReceipt.Baseline? {
        guard let bytes = read("PACK.json", limit: 2),
              let old = try? JSONDecoder().decode(MacTab5GalleryManifest.self, from: bytes),
              old.category == category, [1,2].contains(old.schemaVersion),
              (1...2000).contains(old.works), (1...8000).contains(old.frames),
              ["annual","full"].contains(old.collection ?? "annual"),
              ["catalog.json","provenance.json","selection.json","LICENSE","THIRD_PARTY_NOTICES.md"].allSatisfy({ old.files[$0] != nil }),
              old.collection != "full" || old.files["annual-index.json"] != nil,
              old.schemaVersion != 2 || old.files["guides.zh.json"] != nil,
              Set(old.files.keys.map { $0.lowercased() }).count == old.files.count,
              old.files.keys.allSatisfy(MacTab5Archive.safeName),
              old.files.values.allSatisfy({ MacTab5Protocol.isHex($0, count: 64) }) else { return nil }
        var info = stat()
        if fstatat(fd, MacGalleryReceipt.name, &info, AT_SYMLINK_NOFOLLOW) == 0 {
            guard let data = read(MacGalleryReceipt.name, limit: 40),
                  let state = MacGalleryReceipt.decode(data, pack: bytes),
                  state.desktop.allSatisfy({ MacTab5Archive.safeUnicodePath($0.key) && !$0.key.hasSuffix("/") && MacTab5Protocol.isHex($0.value, count: 64) }) else { return nil }
            receipt = data
            managed = state
        } else if errno != ENOENT { return nil }
        pack = bytes
        manifest = old
        if old == incoming { return managed?.previous }
        guard old.schemaVersion == 2,
              MacTab5GalleryWire.imageRevision(old, full: false) == MacTab5GalleryWire.imageRevision(incoming, full: false),
              let guide = read("guides.zh.json", limit: 16),
              MacTab5Protocol.sha256(guide) == old.files["guides.zh.json"] else { return nil }
        return .init(pack: bytes, guide: guide)
    }

    private func remove(_ parts: ArraySlice<Substring>, parent: Int32, hash: String) throws -> Bool {
        guard let first = parts.first else { return false }
        let name = String(first)
        if parts.count > 1 {
            let child = openat(parent, name, Self.flags)
            guard child >= 0 else { return false }
            defer { close(child) }
            let removed = try remove(parts.dropFirst(), parent: child, hash: hash)
            if removed { _ = unlinkat(parent, name, AT_REMOVEDIR) }
            return removed
        }
        guard let (handle, before) = file(parent, name, limit: 2048) else { return false }
        var digest = SHA256(), remaining = Int(before.st_size)
        while remaining > 0 {
            guard let chunk = try handle.read(upToCount: min(1048576, remaining)), !chunk.isEmpty else { return false }
            digest.update(data: chunk)
            remaining -= chunk.count
        }
        var after = stat()
        guard digest.finalize().map({ String(format: "%02x", $0) }).joined() == hash,
              fstatat(parent, name, &after, AT_SYMLINK_NOFOLLOW) == 0,
              before.st_dev == after.st_dev, before.st_ino == after.st_ino, after.st_nlink == 1,
              before.st_size == after.st_size, before.st_mtimespec.tv_sec == after.st_mtimespec.tv_sec,
              before.st_mtimespec.tv_nsec == after.st_mtimespec.tv_nsec else { return false }
        return unlinkat(parent, name, 0) == 0
    }

    func reclaim(_ backup: URL, progress: (Int,Int)->Void) {
        guard matches(backup), let old = manifest, let pack, read("PACK.json", limit: 2) == pack,
              let catalog = read("catalog.json", limit: 16), MacTab5Protocol.sha256(catalog) == old.files["catalog.json"],
              let works = try? JSONDecoder().decode([MacTab5Artwork].self, from: catalog),
              works.count == old.works, works.allSatisfy({ $0.category == old.category && !$0.frames.isEmpty && $0.frames.count == $0.portraitFrames.count }) else {
            MacGalleryReceipt.log.warning("Skipped unverified gallery")
            return
        }
        let images = works.flatMap { $0.frames + $0.portraitFrames }
        guard images.count == old.frames, Set(images).count == old.frames,
              Set(images) == Set(old.files.keys.filter { $0.hasSuffix(".jpg") }) else {
            MacGalleryReceipt.log.warning("Skipped inconsistent gallery frames")
            return
        }
        let metadata = ["catalog.json","provenance.json","selection.json","LICENSE","THIRD_PARTY_NOTICES.md","annual-index.json","guides.zh.json"]
        var files = old.files.filter { $0.key.hasSuffix(".jpg") || metadata.contains($0.key) }
        for (name, hash) in managed?.desktop ?? legacySources(old, works: works) { files["desktop/" + name] = hash }
        files["PACK.json"] = MacTab5Protocol.sha256(pack)
        if let receipt { files[MacGalleryReceipt.name] = MacTab5Protocol.sha256(receipt) }
        var skipped = 0
        for (index, entry) in files.enumerated() {
            let (path,hash) = entry
            progress(index,files.count)
            if !matches(backup) { skipped += 1; break }
            if (try? remove(path.split(separator: "/")[...], parent: fd, hash: hash)) != true { skipped += 1 }
        }
        if skipped > 0 || !matches(backup) || rmdir(backup.path) != 0 {
            MacGalleryReceipt.log.warning("Retained unverified or inaccessible gallery files, skipped checks: \(skipped)")
        }
    }
}
