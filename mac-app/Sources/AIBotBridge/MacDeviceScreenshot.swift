import AppKit

enum MacDeviceScreenshot {
    static let maxBytes = 4 * 1024 * 1024
    static func supports(_ kind: String) -> Bool { kind == "tab5" || kind == "esp8266" }

    @MainActor static func encode(_ frame: MacTab5ScreenPreview.Frame) throws -> Data {
        guard let image = MacTab5ScreenPreviewWindow.image(frame),
              let bitmap = image.representations.first as? NSBitmapImageRep,
              let png = bitmap.representation(using: .png, properties: [:]) else { throw MacTab5Error.unconfirmed }
        return png
    }

    @MainActor static func mirror(_ snapshot: MacStatusSnapshot, resources: [MacResourcePayload], language: String?) throws -> Data {
        let view = MacMirrorView(frame: NSRect(x:0,y:0,width:240,height:240))
        view.capture = { snapshot }
        view.resources = { resources }
        view.deviceLanguage = { language }
        guard let bitmap = NSBitmapImageRep(bitmapDataPlanes:nil,pixelsWide:240,pixelsHigh:240,
            bitsPerSample:8,samplesPerPixel:4,hasAlpha:true,isPlanar:false,colorSpaceName:.deviceRGB,
            bytesPerRow:0,bitsPerPixel:32) else { throw MacTab5Error.unavailable }
        guard let graphics = NSGraphicsContext(bitmapImageRep:bitmap) else { throw MacTab5Error.unavailable }
        NSGraphicsContext.saveGraphicsState()
        defer { NSGraphicsContext.restoreGraphicsState() }
        graphics.cgContext.translateBy(x:0,y:240)
        graphics.cgContext.scaleBy(x:1,y:-1)
        NSGraphicsContext.current = NSGraphicsContext(cgContext:graphics.cgContext,flipped:true)
        view.draw(view.bounds)
        guard let png = bitmap.representation(using:.png,properties:[:]) else { throw MacTab5Error.unavailable }
        return png
    }

    static func export(_ args: [String], fetch: (String) throws -> Data) throws -> Data {
        guard args.count == 2, supports(args[0]) else { throw MacTab5Error.invalidPacket }
        let output = URL(fileURLWithPath:args[1])
        guard output.pathExtension.lowercased() == "png", !FileManager.default.fileExists(atPath:output.path)
        else { throw MacTab5Error.invalidPacket }
        let png = try fetch(args[0])
        guard png.count <= maxBytes, png.starts(with:[137,80,78,71,13,10,26,10]),
              let bitmap = NSBitmapImageRep(data:png) else { throw MacTab5Error.invalidPacket }
        let w = bitmap.pixelsWide, h = bitmap.pixelsHigh
        let small = args[0] == "esp8266"
        guard small ? (w == 240 && h == 240) : [(320,180),(640,360),(1280,720),(720,1280)].contains(where: { $0 == (w,h) })
        else { throw MacTab5Error.invalidPacket }
        let report = try MacTab5Protocol.json(["ok":true,"source":small ? "desktop-mirror":"device-preview",
                                               "width":w,"height":h,"bytes":png.count])
        try png.write(to:output,options:.withoutOverwriting)
        return report
    }

    static func run(_ args: [String]) -> Int32 {
        do {
            let report = try export(args) { kind in
                guard let id = Bundle.main.bundleIdentifier else { throw MacTab5Error.identity }
                let apps = NSRunningApplication.runningApplications(withBundleIdentifier:id).filter {
                    !$0.isTerminated && $0.processIdentifier != getpid()
                }
                guard apps.count == 1 else { throw MacTab5Error.unavailable }
                return try MacTab5ResidentIPC.screenshot(kind,pid:apps[0].processIdentifier)
            }
            FileHandle.standardOutput.write(report + Data([10]))
            return 0
        } catch {
            fputs("device_screenshot_unavailable\n",stderr)
            return 1
        }
    }
}
