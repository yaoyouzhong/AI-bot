import Foundation

/// SwiftPM's executable accessor does not search a standard app's Contents/Resources.
enum MacAppResources {
    static let name = "AIBotBridge_AIBotBridge.bundle"

    static func isPackagedApp(_ main: Bundle) -> Bool {
        main.bundleURL.pathExtension.lowercased() == "app" &&
            main.object(forInfoDictionaryKey: "CFBundleExecutable") as? String == "AIBotBridge"
    }

    static func resolve(main: Bundle = .main, developmentBundle: () -> Bundle) throws -> Bundle {
        guard isPackagedApp(main) else { return developmentBundle() }
        let root = main.bundleURL.resolvingSymlinksInPath().appendingPathComponent("Contents/Resources", isDirectory: true)
        let location = root.appendingPathComponent(name, isDirectory: true).standardizedFileURL
        guard location.resolvingSymlinksInPath() == location,
              let bundle = Bundle(url: location), let resources = bundle.resourceURL,
              resources.resolvingSymlinksInPath().path.hasPrefix(location.path + "/") || resources.resolvingSymlinksInPath() == location
        else {
            throw NSError(domain: "AIBotBridge.Resources", code: 1,
                          userInfo: [NSLocalizedDescriptionKey: "Missing or linked app resources in Contents/Resources/\(name)."])
        }
        return bundle
    }

    static let bundle: Bundle = {
        do { return try resolve { Bundle.module } }
        catch { preconditionFailure(error.localizedDescription) }
    }()
}
