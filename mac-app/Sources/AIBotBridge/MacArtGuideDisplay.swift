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

    // Only the detail reader groups labelled lines. Keep unstructured introductions verbatim.
    static func detailIntroduction(_ brief: String?, _ overview: String?, displayTitle: String) -> String {
        let text = introduction(brief, overview)
        var originals = [String](), translations = [String]()
        var dates = [String](), materials = [String](), sizes = [String]()
        var commentary = [String]()
        var paragraphBreak = false
        for line in normalize(text).components(separatedBy: "\n") {
            let value = line.trimmingCharacters(in: .whitespaces)
            if value.hasPrefix("馆藏原题：") { originals.append(line) }
            else if ["中文译名：", "中文名：", "馆录汉字题名："].contains(where: value.hasPrefix) { translations.append(line) }
            else if value.hasPrefix("年代：") { dates.append(line) }
            else if value.hasPrefix("材质与形制：") { materials.append(line) }
            else if value.hasPrefix("尺寸：") { sizes.append(line) }
            else if value.isEmpty { paragraphBreak = !commentary.isEmpty }
            else {
                if paragraphBreak { commentary.append("") }
                commentary.append(line)
                paragraphBreak = false
            }
        }
        let facts = dates + materials + sizes
        guard !originals.isEmpty || !translations.isEmpty || !facts.isEmpty else { return text }
        if originals.isEmpty && !translations.isEmpty {
            let title = normalize(displayTitle).replacingOccurrences(of: "\n", with: " ").trimmingCharacters(in: .whitespaces)
            if !title.isEmpty { originals.append("馆藏原题：" + title) }
        }
        return [originals + translations, facts, commentary]
            .filter { !$0.isEmpty }.map { $0.joined(separator: "\n") }.joined(separator: "\n\n")
    }

    // Same conservative, scalar-based presentation rules as Windows.
    private static let verseEnds = ["诗","詩","绝句","絶句","絕句","诗句","詩句","词","詞"]
    private static let coupletEnds = ["联","聯","联句","聯句"]
    private static let proseEnds = ["记","記","序","说","說","论","論"]
    private static let forms = ["（拓本）","(拓本)","扇面","轴","軸","卷","册","冊"]
    private static let verseStops = "，。！？；".unicodeScalars
    private static let sentenceStops = "。！？".unicodeScalars
    private static let ambiguousMarks = "「」『』“”‘’《》〈〉（）()【】[]〔〕\"'".unicodeScalars
    private static func ends(_ value: String, _ endings: [String]) -> Bool { endings.contains { value.hasSuffix($0) } }
    private static func han(_ r: Unicode.Scalar) -> Bool {
        switch r.value {
        case 0x3400...0x4dbf, 0x4e00...0x9fff, 0xf900...0xfaff, 0x20000...0x323af: return true
        default: return false
        }
    }
    private static func normalize(_ s: String) -> String {
        s.replacingOccurrences(of: "\r\n", with: "\n").replacingOccurrences(of: "\r", with: "\n")
    }
    static func originalBody(_ title: String?, _ text: String) -> String {
        let body = normalize(text)
        if body.unicodeScalars.contains(where: { [10, 0x2028, 0x2029].contains($0.value) }) { return body }
        var kind = (title ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        if let form = forms.first(where: { kind.hasSuffix($0) }) { kind = String(kind.dropLast(form.count)) }
        let couplet = ends(kind, coupletEnds), verse = ends(kind, verseEnds)
        let chars = Array(body.unicodeScalars)
        if couplet || verse {
            var lines: [String] = [], sizes: [Int] = []
            var start = 0, count = 0
            for (i, r) in chars.enumerated() {
                if han(r) { count += 1; continue }
                if CharacterSet.whitespacesAndNewlines.contains(r) { continue }
                guard verseStops.contains(r), count > 0 else { return body }
                lines.append(String(String.UnicodeScalarView(chars[start...i])))
                sizes.append(count); count = 0; start = i + 1
            }
            guard count == 0, let size = sizes.first, sizes.allSatisfy({ $0 == size }) else { return body }
            let confirmed = couplet ? sizes.count == 2 && (4...20).contains(size) :
                [2,4,8].contains(sizes.count) && [5,7].contains(size)
            return confirmed ? lines.joined(separator: "\n") + String(String.UnicodeScalarView(chars[start...])) : body
        }
        guard ends(kind, proseEnds), !kind.contains(where: { "札帖牍牘信".contains($0) }),
              chars.count >= 160, chars.filter({ sentenceStops.contains($0) }).count >= 4,
              !chars.contains(where: { ambiguousMarks.contains($0) }) else { return body }
        var output = "", blockStart = 0
        for (i, r) in chars.enumerated() {
            output.unicodeScalars.append(r)
            if i - blockStart + 1 >= 100 && chars.count - i - 1 >= 48 &&
                sentenceStops.contains(r) && han(chars[i + 1]) {
                output += "\n\n"; blockStart = i + 1
            }
        }
        return output
    }
    static func original(_ title: String?, _ text: String?, _ explanation: String?) -> String {
        guard let text, !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return "此作品暂无已核实原文。" }
        let body = originalBody(title, text)
        guard let explanation, !explanation.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return body }
        return body + "\n\n" + normalize(explanation)
    }
}
