import CryptoKit
import Foundation

struct MacGalleryWorkPlan {
    private let origins: [Int]
    private let hashes: [String]
    let matched: Int

    static func candidate(id: String, hashes: String) throws -> Data {
        guard (128...8192).contains(hashes.utf8.count), hashes.utf8.count % 128 == 0,
              MacTab5Protocol.isHex(hashes, count: hashes.utf8.count) else { throw MacTab5Error.invalidPacket }
        var input = Data(id.utf8)
        input.append(0)
        func nibble(_ byte: UInt8) -> UInt8 { byte <= 57 ? byte - 48 : byte - 87 }
        var hex = hashes.utf8.makeIterator()
        while let high = hex.next(), let low = hex.next() { input.append(nibble(high) << 4 | nibble(low)) }
        return Data(SHA256.hash(data: input))
    }

    init(works: [MacTab5Artwork], files: [String:String], inventory: Data) throws {
        guard inventory.count == works.count * 64 else { throw MacTab5Error.invalidPacket }
        var positions = [Data:Int]()
        let empty = Data(count:32)
        for offset in stride(from:0,to:inventory.count,by:32) {
            let digest = inventory.subdata(in:offset..<offset+32)
            if digest != empty && positions[digest] == nil { positions[digest] = offset/64 }
        }
        var origins = [Int](), hashes = [String]()
        for work in works {
            var list = ""
            for (h,v) in zip(work.frames,work.portraitFrames) {
                guard let a = files[h], let b = files[v] else { throw MacTab5Error.invalidPacket }
                list += a + b
            }
            hashes.append(list)
            let digest = try Self.candidate(id:work.workId ?? work.source, hashes:list)
            origins.append(positions[digest] ?? -1)
        }
        self.origins = origins
        self.hashes = hashes
        matched = origins.filter { $0 >= 0 }.count
    }

    func slice(start: Int, works: [MacTab5Artwork], guides: [String:[String:Any]], root: URL) throws -> (Data,Int) {
        // A regular JPEG may still be reached through a linked gallery or category.
        let localDirectories = [root.deletingLastPathComponent(), root].allSatisfy { url in
            guard let info = try? url.resourceValues(forKeys:[.isDirectoryKey,.isSymbolicLinkKey]) else { return false }
            return info.isDirectory == true && info.isSymbolicLink == false
        }
        var result = Data(), end = start
        for i in start..<min(start+32,works.count) {
            let work = works[i], id = work.workId ?? work.source
            var line = Data("{}".utf8)
            if let guide = guides[id], guide["workId"] as? String == id {
                // A verified TF candidate can still fail reserve_origin when
                // another revision protects that date. R10 can queue the row
                // as its fallback manifest only if it already contains sizes.
                let sizes: [Int]?
                do {
                    guard localDirectories else { throw MacTab5Error.invalidPacket }
                    sizes = try zip(work.frames,work.portraitFrames).flatMap { [$0,$1] }.map { name -> Int in
                        guard MacTab5Archive.safeName(name), name.hasSuffix(".jpg") else { throw MacTab5Error.invalidPacket }
                        let info = try root.appendingPathComponent(name).resourceValues(forKeys:[.isRegularFileKey,.isSymbolicLinkKey,.fileSizeKey])
                        guard info.isRegularFile == true, info.isSymbolicLink == false, let size = info.fileSize,
                              (16...1048576).contains(size) else { throw MacTab5Error.invalidPacket }
                        return size
                    }
                } catch {
                    // Keep a usable TF hit even if local fallback is unavailable.
                    guard origins[i] >= 0 else { throw error }
                    sizes = nil
                }
                let encoded = try MacTab5GalleryWire.planLine(index:i,origin:origins[i],hashes:hashes[i],sizes:sizes,guide:guide)
                if encoded.count <= 96*1024 { line = encoded }
            }
            if result.count + line.count + 1 > 256*1024 { break }
            result.append(line)
            result.append(10)
            end += 1
        }
        return (result,end)
    }
}
