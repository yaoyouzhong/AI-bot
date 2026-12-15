import Darwin
import Foundation

// Apple Terminal input never generates Ctrl+Alt+G. Only accept the single
// reviewed Chat mapping for idle text sends. Match the entire JSON grammar
// for this shape so duplicate properties cannot hide other bindings.
enum MacClaudeWindowBindings: Equatable {
    case standard, blocked
    case chatCommand(device: dev_t, inode: ino_t, digest: String)

    func allows(_ operation: String, images: Bool) -> Bool {
        switch self {
        case .standard: return true
        case .blocked: return false
        case .chatCommand: return operation == "send" && !images
        }
    }

    private static let reviewed: NSRegularExpression = {
        let space = #"[ \t\r\n]*"#
        let context = #""context" : "Chat""#
        let mapping = #""bindings" : \{ "ctrl\+alt\+g" : "command:[a-zA-Z0-9_-]{1,64}" \}"#
        let group = "(?:\(context) , \(mapping)|\(mapping) , \(context))"
        let shape = #"\A \{ "bindings" : \[ \{ \#(group) \} \] \} \z"#
        return try! NSRegularExpression(pattern: shape.replacingOccurrences(of: " ", with: space))
    }()

    static func capture(config: URL, before start: time_t) -> Self {
        let dir = open(config.path, O_RDONLY | O_DIRECTORY | O_NOFOLLOW | O_CLOEXEC)
        guard dir >= 0 else { return .blocked }
        defer { close(dir) }
        let fd = openat(dir, "keybindings.json", O_RDONLY | O_CLOEXEC | O_NONBLOCK | O_NOFOLLOW)
        guard fd >= 0 else { return errno == ENOENT ? .standard : .blocked }
        let file = FileHandle(fileDescriptor: fd, closeOnDealloc: true)
        defer { try? file.close() }
        var info = stat()
        guard fstat(fd, &info) == 0, info.st_mode & S_IFMT == S_IFREG,
              info.st_uid == getuid(), info.st_mode & 0o022 == 0, info.st_nlink == 1,
              (1...16384).contains(info.st_size),
              [info.st_birthtimespec, info.st_mtimespec, info.st_ctimespec].allSatisfy({ $0.tv_sec > 0 && $0.tv_sec < start }),
              let bytes = try? file.read(upToCount: 16385), bytes.count == info.st_size,
              let json = String(data: bytes, encoding: .utf8),
              reviewed.firstMatch(in: json, range: NSRange(json.startIndex..., in: json)) != nil else { return .blocked }
        return .chatCommand(device: info.st_dev, inode: info.st_ino, digest: MacClaudeNativeContent.hash(bytes))
    }
}
