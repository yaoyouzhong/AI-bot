import Foundation

// One serial delegate per request. Bound the decoded body even for compressed
// responses or chunked transfers without a Content-Length.
final class MacCatalogRequest: NSObject, URLSessionDataDelegate, @unchecked Sendable {
    enum Failure: Error { case limited, invalid }
    private let limit: Int
    private let output: AsyncThrowingStream<Data, Error>.Continuation
    private var bytes = Data()

    private init(limit: Int, output: AsyncThrowingStream<Data, Error>.Continuation) {
        self.limit = limit
        self.output = output
    }

    static func read(_ url: URL, maximum: Int, index: Bool = false,
                     configuration: URLSessionConfiguration = .ephemeral) async throws -> Data {
        try Task.checkCancellation()
        guard MacUpdateRedirects.allowed(url) else { throw Failure.invalid }
        var request = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData)
        request.setValue("AI-bot-mac", forHTTPHeaderField: "User-Agent")
        if index { request.setValue("application/vnd.github.raw+json", forHTTPHeaderField: "Accept") }
        configuration.timeoutIntervalForRequest = index ? 4 : 15
        configuration.timeoutIntervalForResource = index ? 6 : 30
        let stream = AsyncThrowingStream<Data, Error> { output in
            let delegate = MacCatalogRequest(limit: maximum, output: output)
            let session = URLSession(configuration: configuration, delegate: delegate, delegateQueue: nil)
            output.onTermination = { _ in session.invalidateAndCancel() }
            session.dataTask(with: request).resume()
        }
        for try await result in stream {
            try Task.checkCancellation()
            return result
        }
        throw CancellationError()
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(request.url.map(MacUpdateRedirects.allowed) == true ? request : nil)
    }
    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive response: URLResponse,
                    completionHandler: @escaping (URLSession.ResponseDisposition) -> Void) {
        let status = (response as? HTTPURLResponse)?.statusCode
        guard status == 200, response.expectedContentLength <= limit,
              response.url.map(MacUpdateRedirects.allowed) == true else {
            output.finish(throwing: status == 429 || status == 403 ? Failure.limited : Failure.invalid)
            completionHandler(.cancel)
            return
        }
        completionHandler(.allow)
    }
    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive data: Data) {
        guard data.count <= limit - bytes.count else {
            output.finish(throwing: Failure.invalid)
            dataTask.cancel()
            return
        }
        bytes.append(data)
    }
    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        if let error { output.finish(throwing: error); return }
        output.yield(bytes)
        output.finish()
    }
}

struct MacUpdateCatalog: Codable {
    var releases: [String: MacComponentRelease] = [:]
    var galleries: [String: MacGalleryRelease] = [:]
    var checkedAt = Date()
    private static let api = "https://api.github.com/repos/yaoyouzhong/AI-bot"
    private struct Index: Decodable {
        let schema: Int, head: Int64, files: [String], payload: String, sha256: String
    }

    private mutating func merge(_ data: Data) throws -> Int {
        guard data.count <= 2 * 1024 * 1024,
              let rows = try JSONSerialization.jsonObject(with: data) as? [[String: Any]],
              rows.allSatisfy({ MacTab5Protocol.isBoolean($0["draft"]) && MacTab5Protocol.isBoolean($0["prerelease"]) &&
                  $0["tag_name"] is String && $0["assets"] is [[String: Any]] }) else {
            throw MacTab5Error.invalidPacket
        }
        let records = MacReleaseCatalog.records(rows)
        for item in MacReleaseCatalog.parse(records) {
            if let old = releases[item.component], !MacReleaseCatalog.prefers(item, over: old) { continue }
            releases[item.component] = item
        }
        MacGalleryRelease.merge(MacGalleryRelease.parse(records), into: &galleries)
        return rows.count
    }

    // Never use the newest product as a substitute for independent components.
    // The head probe only detects a publication racing the metadata closeout.
    static func load(page: ((Int) async throws -> Data)? = nil,
                     fetch: (URL, Int, Bool) async throws -> Data = { try await MacCatalogRequest.read($0, maximum: $1, index: $2) },
                     progress: (Int) async -> Void = { _ in }) async throws -> Self {
        if page == nil {
            do {
                let url = URL(string: api + "/contents/update-index.json?ref=main")!
                let data = try await fetch(url, 512 * 1024, true)
                try Task.checkCancellation()
                let index = try JSONDecoder().decode(Index.self, from: data)
                let payload = Data(index.payload.utf8)
                guard index.schema == 1, index.head > 0,
                      MacTab5Protocol.sha256(payload) == index.sha256 else {
                    throw MacTab5Error.invalidPacket
                }
                var result = Self()
                _ = try result.merge(payload)
                let items = ["bridge","esp8266","tab5"].compactMap { result.releases[$0] }
                let files = items.map { $0.asset.name } + ["painting","calligraphy"].compactMap { result.galleries[$0]?.asset.name }
                guard files.count == 5, files == index.files, items.allSatisfy({ $0.checksum != nil }) else {
                    throw MacTab5Error.invalidPacket
                }
                let head = try await fetch(URL(string: api + "/releases?per_page=1")!, 512 * 1024, false)
                try Task.checkCancellation()
                guard let first = (try JSONSerialization.jsonObject(with: head) as? [[String: Any]])?.first,
                      MacTab5Protocol.integer(first["id"]) == index.head else { throw MacTab5Error.invalidPacket }
                return result
            } catch MacCatalogRequest.Failure.limited { throw MacCatalogRequest.Failure.limited }
            catch is CancellationError { throw CancellationError() }
            catch let error as URLError where [.notConnectedToInternet, .cancelled].contains(error.code) { throw error }
            catch { try Task.checkCancellation() }
        }
        var result = Self()
        for number in 1...10 {
            try Task.checkCancellation()
            await progress(number)
            try Task.checkCancellation()
            let data: Data
            if let page { data = try await page(number) }
            else { data = try await fetch(URL(string: api + "/releases?per_page=100&page=\(number)")!, 2 * 1024 * 1024, false) }
            try Task.checkCancellation()
            let count = try result.merge(data)
            guard count <= 100 else { throw MacTab5Error.invalidPacket }
            if count < 100 {
                guard !result.releases.isEmpty || !result.galleries.isEmpty else { throw MacTab5Error.invalidPacket }
                return result
            }
        }
        throw MacTab5LocalError.invalid("发布记录超过查询范围。")
    }
}
