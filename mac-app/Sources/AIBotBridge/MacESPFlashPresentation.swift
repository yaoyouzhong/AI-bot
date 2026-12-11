import Foundation

/// One explicit folder choice per operation that actually needs a backup.
/// This preference is local to the bridge; the configuration archive has a
/// closed field list and must not include it.
struct MacESPBackupDirectory {
    static let preferenceKey = "esp8266_backup_directory_local"
    let defaults: UserDefaults
    let original: URL
    let prepare: (URL) throws -> URL

    init(defaults: UserDefaults = .standard, original: URL = MacFirmwareFlasher.backupDirectory,
         prepare: @escaping (URL) throws -> URL = MacFirmwareFlasher.prepareBackupDirectory) {
        self.defaults = defaults; self.original = original; self.prepare = prepare
    }

    var remembered: URL {
        guard let path = defaults.string(forKey: Self.preferenceKey), path.hasPrefix("/") else { return original }
        return URL(fileURLWithPath: path, isDirectory: true)
    }

    func choose(required: Bool, picker: (URL) -> URL?) throws -> URL? {
        guard required else { return nil }
        // Do not recreate a missing previous custom folder without the user's
        // explicit choice. A missing default can be prepared for the picker.
        let previous = remembered
        var isDirectory: ObjCBool = false
        let initial: URL
        if previous.path != original.path && FileManager.default.fileExists(atPath: previous.path, isDirectory: &isDirectory) && isDirectory.boolValue,
           let valid = try? prepare(previous) {
            initial = valid
        } else {
            initial = (try? prepare(original)) ?? original
        }
        guard let chosen = picker(initial) else { throw CancellationError() }
        let valid = try prepare(chosen)
        defaults.set(valid.path, forKey: Self.preferenceKey)
        return valid
    }

    func folderToOpen() throws -> URL {
        // Opening the backup folder is local only and follows the remembered
        // user selection, not the TAB5 recovery directory.
        let directory = remembered
        if directory.path != original.path && !FileManager.default.fileExists(atPath: directory.path) {
            throw FlashError.failed(UiText.get("flash.backup_directory_invalid"))
        }
        return try prepare(directory)
    }
}

/// A read-only observation of a live, validated ESP8266 pong. No OS device
/// enumeration or status-write timestamp can become connection confirmation.
struct MacESPVerifiedHandshake: Equatable {
    let port: String
    let deviceId: String
    let verifiedAt: TimeInterval
}

struct MacESPFlashReconnect {
    enum State: String {
        case confirming = "flash.write_confirming"
        case connected = "flash.write_connected"
        case unconfirmed = "flash.write_unconfirmed"
    }

    static let confirmationInterval: TimeInterval = 20
    let expectedDevice: String?
    let verifiedWriteAt: TimeInterval

    func state(now: TimeInterval, handshake: MacESPVerifiedHandshake?) -> State {
        guard let expectedDevice, !expectedDevice.isEmpty else { return .unconfirmed }
        let deadline = verifiedWriteAt + Self.confirmationInterval
        if let handshake, !handshake.port.isEmpty, handshake.deviceId == expectedDevice,
           handshake.verifiedAt > verifiedWriteAt, handshake.verifiedAt <= now {
            return .connected
        }
        return now >= deadline ? .unconfirmed : .confirming
    }
}
