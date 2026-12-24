import CryptoKit
import Foundation
import zlib

// Access is serialized by the gallery lock. Keep one bounded transfer per category.
final class MacTab5GalleryBatch {
    static let maximumWire = 1024 * 1024
    private static let maximumDecoded = 3 * 1024 * 1024
    private struct Summary {
        let revision: String, from: String, sha: String
        var bytes = Data()
    }
    private struct Batch {
        let from: String, sha: String, payload: Data, decoded: Int, changed: Int
    }
    private var summaries: [String: Summary] = [:]
    private var plans: [String: MacGalleryWorkPlan] = [:]
    private var batches: [String: Batch] = [:]

    func reset(_ category: String? = nil) {
        if let category {
            summaries.removeValue(forKey: category)
            summaries.removeValue(forKey: category + ".work")
            plans.removeValue(forKey: category)
            batches.removeValue(forKey: category)
            batches.removeValue(forKey: category + ".work")
        }
        else { plans.removeAll(); summaries.removeAll(); batches.removeAll() }
    }

    func handle(_ request: [String: Any], category: String, revision: String, images: String, works: [MacTab5Artwork],
                guides: [String: [String: Any]], files: [String:String], root: URL, binary: Bool, bulk: Bool, stream: Bool, upload: Data,
                previous: (String) throws -> [String: [String: Any]]) -> MacTab5RPCResult {
        func text(_ key: String) -> String { request[key] as? String ?? "" }
        func number(_ key: String) -> Int { Int(MacTab5Protocol.integer(request[key]) ?? -1) }
        let unavailable = MacTab5RPCResult.error(409, "gallery_delta_unavailable")
        let from = text("from")
        guard text("revision") == revision, MacTab5Protocol.isHex(from, count: 64), from != revision else { return unavailable }
        let inventory = text("op") == "workSummary" || text("op") == "workPlan"
        let workKey = category + ".work"
        let key = inventory ? workKey : category
        if inventory && text("imageRevision") != images { return unavailable }
        if text("op") == "guideBatchRead" {
            let offset = number("offset"), count = number("count")
            guard let batch = [batches[category], batches[workKey]].compactMap({ $0 }).first(where: { $0.from == from && $0.sha == text("sha256") }) else { return unavailable }
            guard binary, offset >= 0, (1...(stream ? Self.maximumWire : bulk ? MacTab5Binary.bulk : 8192)).contains(count),
                  offset <= batch.payload.count - count else { return .error(400, "invalid_gallery_range") }
            return .init(200, ["offset": offset, "count": count], bytes: batch.payload.subdata(in: offset..<offset + count))
        }
        let total = works.count * (inventory ? 64 : 32)
        if text("op") == "guideSummary" || text("op") == "workSummary" {
            // R10 supplies the marker. The R5 host fixture identifies inventory by op alone.
            if inventory {
                guard request["inventory"] == nil || text("inventory") == "1",
                      text("sha256") == from else { return unavailable }
            }
            let sha = text("sha256"), offset = number("offset")
            guard binary, bulk, text("imageRevision") == images, MacTab5Protocol.isHex(sha, count: 64),
                  !upload.isEmpty, upload.count <= MacTab5Binary.bulk, offset >= 0, offset <= total - upload.count else { return unavailable }
            var summary = summaries[key]
            if summary?.revision != revision || summary?.from != from || summary?.sha != sha {
                guard offset == 0 else { return unavailable }
                if inventory { plans[category] = nil; batches[key] = nil }
                summary = Summary(revision: revision, from: from, sha: sha)
            }
            guard var current = summary, offset <= current.bytes.count else { return unavailable }
            if offset == current.bytes.count { current.bytes.append(upload) }
            else if offset + upload.count > current.bytes.count || current.bytes.subdata(in: offset..<offset + upload.count) != upload {
                return unavailable
            }
            if inventory && current.bytes.count == total && MacTab5Protocol.sha256(current.bytes) != from {
                summaries[key] = nil
                return unavailable
            }
            summaries[key] = current
            return .init(200, ["offset": offset, "count": upload.count])
        }
        do {
            if inventory {
                let start = number("start")
                guard text("summarySha") == from,
                      let summary = summaries[key], summary.revision == revision, summary.from == from,
                      summary.bytes.count == total else { return unavailable }
                guard works.indices.contains(start) else { return .error(400, "invalid_gallery_range") }
                // A new summary or scope change evicts both plan and current slice.
                if plans[category] == nil {
                    plans[category] = try MacGalleryWorkPlan(works: works, files: files, inventory: summary.bytes)
                }
                guard let plan = plans[category] else { return unavailable }
                let (data,end) = try plan.slice(start: start, works: works, guides: guides, root: root)
                let sha = MacTab5Protocol.sha256(data)
                batches[key] = Batch(from: from, sha: sha, payload: data, decoded: data.count, changed: 0)
                return .init(200, ["revision":revision,"from":from,"start":start,"end":end,"works":works.count,
                                   "matched":plan.matched,"bytes":data.count,"sha":sha])
            }
            let baseline: Data?
            let old: [String: [String: Any]]
            if text("summarySha").isEmpty {
                baseline = nil; old = try previous(from)
            } else {
                guard let summary = summaries[category], summary.revision == revision, summary.from == from,
                      summary.sha == text("summarySha"), summary.bytes.count == total,
                      MacTab5Protocol.sha256(summary.bytes) == summary.sha else { return unavailable }
                baseline = summary.bytes; old = [:]
            }
            let batch = try Self.build(works: works, guides: guides, old: old, baseline: baseline, from: from, images: images)
            batches[category] = batch
            return .init(200, ["revision": revision, "from": from, "works": works.count, "changed": batch.changed,
                               "sha": batch.sha, "bytes": batch.payload.count, "decoded": batch.decoded])
        } catch { return unavailable }
    }

    private static func build(works: [MacTab5Artwork], guides: [String: [String: Any]], old: [String: [String: Any]],
                              baseline: Data?, from: String, images: String) throws -> Batch {
        var header = Data("AIBGB002".utf8), records = Data()
        MacTab5Mailbox.append32(UInt32(works.count), to: &header)
        header.append(contentsOf: from.utf8); header.append(contentsOf: images.utf8)
        let indexSize = header.count + works.count * 40
        var changed = 0
        for (i, work) in works.enumerated() {
            let id = work.workId ?? work.source
            let record = try MacTab5GalleryWire.record(workID: id, guide: guides[id])
            let digest = Data(SHA256.hash(data: record))
            let unchanged: Bool
            if let baseline { unchanged = baseline.subdata(in: i * 32..<(i + 1) * 32) == digest }
            else { unchanged = try MacTab5GalleryWire.record(workID: id, guide: old[id]) == record }
            header.append(digest)
            if unchanged {
                MacTab5Mailbox.append32(0, to: &header); MacTab5Mailbox.append32(0, to: &header)
            } else {
                guard record.count <= 64 * 1024, indexSize + records.count + record.count <= maximumDecoded else { throw MacTab5Error.invalidPacket }
                MacTab5Mailbox.append32(UInt32(indexSize + records.count), to: &header)
                MacTab5Mailbox.append32(UInt32(record.count), to: &header)
                records.append(record); changed += 1
            }
        }
        header.append(records)
        var length = uLongf(maximumWire), compressed = Data(count: maximumWire)
        let status = compressed.withUnsafeMutableBytes { dst in
            header.withUnsafeBytes { src in
                compress2(dst.bindMemory(to: Bytef.self).baseAddress, &length,
                          src.bindMemory(to: Bytef.self).baseAddress, uLong(header.count), Z_BEST_SPEED)
            }
        }
        guard status == Z_OK else { throw MacTab5Error.invalidPacket }
        compressed.count = Int(length)
        return Batch(from: from, sha: MacTab5Protocol.sha256(compressed), payload: compressed, decoded: header.count, changed: changed)
    }
}
