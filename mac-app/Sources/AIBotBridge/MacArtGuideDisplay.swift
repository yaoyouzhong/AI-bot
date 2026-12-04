import Foundation

// Display composition only: the guide and the device/package wire stay unchanged.
enum MacArtGuideDisplay {
    static func introduction(_ brief: String?, _ overview: String?) -> String {
        let b = (brief ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        let o = (overview ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        // Literal UTF-8 prefix, not a semantic/fuzzy or Unicode-normalizing match.
        let repeated = !b.isEmpty && o.utf8.starts(with: b.utf8) &&
            (o.utf8.count == b.utf8.count || b.last.map { "。！？.!?".contains($0) } == true ||
             o.utf8.dropFirst(b.utf8.count).first.map { $0 == 9 || $0 == 10 || $0 == 13 || $0 == 32 } == true)
        if repeated || b.isEmpty { return o.isEmpty ? "此图库尚未提供作品简介。" : overview ?? "" }
        if o.isEmpty { return brief ?? "" }
        return (brief ?? "") + "\n\n" + (overview ?? "")
    }
}
