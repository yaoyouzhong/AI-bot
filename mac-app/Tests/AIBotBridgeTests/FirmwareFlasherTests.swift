import XCTest
import AppKit
@testable import AIBotBridge

final class FirmwareFlasherTests: XCTestCase {
    func testDeviceSelectionDoesNotGuessOrSwitchOnDisconnect() {
        let screen = "/dev/cu.usbserialSCREEN", other = "/dev/cu.usbserialOTHER"
        var selection = MacFlashDeviceSelection(bridgePort: screen)
        selection.update([screen, other]); XCTAssertEqual(selection.selected, screen)
        selection.update([other]); XCTAssertNil(selection.selected)
        selection.update([screen, other]); XCTAssertEqual(selection.selected, screen)
        selection.scanFailed(); XCTAssertNil(selection.selected)
        selection.update([screen, other]); XCTAssertEqual(selection.selected, screen)
        var single = MacFlashDeviceSelection(); single.update([screen]); XCTAssertEqual(single.selected, screen)
        single.update([]); XCTAssertNil(single.selected); XCTAssertEqual(single.message, "正在确认连接…")
        single.update([screen]); XCTAssertEqual(single.selected, screen)
        var ambiguous = MacFlashDeviceSelection(); ambiguous.update([screen, other]); XCTAssertNil(ambiguous.selected)
        ambiguous.update([other]); XCTAssertNil(ambiguous.selected)
        ambiguous.update([screen, other]); XCTAssertEqual(ambiguous.selected, screen)
        var empty = MacFlashDeviceSelection(); empty.update([]); empty.update([screen, other]); XCTAssertNil(empty.selected)
    }
    func testCapacity() throws {
        XCTAssertEqual(try MacFirmwareFlasher.flashSize("Detected flash size: 4MB"), 4 * 1024 * 1024)
        XCTAssertEqual(try MacFirmwareFlasher.flashSize("Detected flash size: 512KB"), 512 * 1024)
        XCTAssertThrowsError(try MacFirmwareFlasher.flashSize("connection failed"))
    }

    func testBackupGatesWriteAndVerification() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: root) }
        let firmware = root.appendingPathComponent("firmware.bin")
        try Data(repeating: 0, count: 2048).write(to: firmware)
        for scenario in ["success", "backup-only", "short-backup", "backup-error", "write-error", "verify-error", "matched-device", "swapped-before-backup", "swapped-before-write"] {
            var commands: [String] = []
            let flasher = MacFirmwareFlasher(run: { args in
                let command = args.first { ["image_info", "flash_id", "read_flash", "read_mac", "write_flash", "verify_flash"].contains($0) }!
                commands.append(command)
                if command == "flash_id" {
                    let mac = scenario == "swapped-before-backup" ? "00:11:22:33:44:66" : "00:11:22:33:44:55"
                    return "Detected flash size: 1MB\r\nMAC: \(mac)\r\n"
                }
                if command == "read_mac" {
                    return scenario == "swapped-before-write" ? "MAC: 00:11:22:33:44:66\n" : "MAC: 00:11:22:33:44:55\n"
                }
                if command == "read_flash" {
                    if scenario == "backup-error" { throw FlashError.failed("simulated backup error") }
                    try Data(repeating: 0, count: scenario == "short-backup" ? 32 : 1048576).write(to: URL(fileURLWithPath: args.last!))
                }
                if command == "write_flash" && scenario == "write-error" { throw FlashError.failed("simulated write error") }
                if command == "verify_flash" && scenario == "verify-error" { throw FlashError.failed("simulated verify error") }
                return "OK"
            }, stage: { _ in })
            let bound = scenario == "matched-device" || scenario.hasPrefix("swapped-")
            let action = { try flasher.execute(port: "/dev/cu.usbserialTEST", firmware: scenario == "backup-only" ? nil : firmware,
                                               backupDirectory: root.appendingPathComponent(scenario), expectedDevice: bound ? "esp8266-001122334455" : nil,
                                               backupBefore: true) }
            if ["success", "backup-only", "matched-device"].contains(scenario) { XCTAssertNoThrow(try action()) }
            else { XCTAssertThrowsError(try action()) }
            if ["backup-only", "short-backup", "backup-error", "swapped-before-backup", "swapped-before-write"].contains(scenario) { XCTAssertFalse(commands.contains("write_flash")) }
            if scenario == "write-error" { XCTAssertFalse(commands.contains("verify_flash")) }
            if scenario == "swapped-before-backup" { XCTAssertFalse(commands.contains("read_flash")) }
            if scenario == "matched-device" { XCTAssertEqual(commands, ["image_info", "flash_id", "read_flash", "read_mac", "write_flash", "verify_flash"]) }
            if scenario == "success" { XCTAssertEqual(commands, ["image_info", "flash_id", "read_flash", "write_flash", "verify_flash"]) }
        }
    }

    func testOptionalBackupBeforeWriteKeepsGates() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at:root,withIntermediateDirectories:true)
        defer { try? FileManager.default.removeItem(at:root) }
        let firmware = root.appendingPathComponent("fixture.bin")
        try Data(repeating:0xe9,count:2048).write(to:firmware)
        let oversized = root.appendingPathComponent("oversized.bin")
        try Data(repeating:0xe9,count:256*1024+1).write(to:oversized)
        let payload = Data(repeating:0x5a,count:256*1024)
        let expected = "esp8266-001122334455"
        let port = "/dev/cu.fixture"
        let cases: [(name:String,backup:Bool,backupOnly:Bool)] = [
            ("unchecked",false,false),("checked",true,false),("backup-only",false,true),
            ("image-fail",false,false),("capacity",false,false),
            ("first-id-unchecked",false,false),("first-id-checked",true,false),
            ("recheck-unchecked",false,false),("recheck-checked",true,false),
            ("backup-fail",true,false),("short-backup",true,false),("hash-sidecar-fail",true,false),
            ("write-fail-unchecked",false,false),("verify-fail-unchecked",false,false),
            ("write-fail-checked",true,false),("verify-fail-checked",true,false)
        ]
        for item in cases {
            var calls:[String]=[], stages:[String]=[]
            let directory = root.appendingPathComponent(item.name)
            let flasher = MacFirmwareFlasher(run:{ args in
                let op=try XCTUnwrap(args.first{["image_info","flash_id","read_flash","read_mac","write_flash","verify_flash"].contains($0)})
                calls.append(op)
                switch op {
                case "image_info":
                    if item.name == "image-fail" {throw FlashError.failed("synthetic image check")}
                case "flash_id":
                    return "Detected flash size: 256KB\nMAC: "+(item.name.hasPrefix("first-id") ? "00:11:22:33:44:66":"00:11:22:33:44:55")+"\n"
                case "read_flash":
                    if item.name == "backup-fail" {throw FlashError.failed("synthetic backup failure")}
                    let target=URL(fileURLWithPath:try XCTUnwrap(args.last))
                    try (item.name == "short-backup" ? Data(repeating:0,count:16):payload).write(to:target)
                    if item.name == "hash-sidecar-fail" {
                        // Simulate failed SHA evidence write without changing permissions.
                        try FileManager.default.createDirectory(at:target.appendingPathExtension("sha256"),withIntermediateDirectories:true)
                    }
                case "read_mac":
                    return "MAC: "+(item.name.hasPrefix("recheck") ? "00:11:22:33:44:66":"00:11:22:33:44:55")+"\n"
                case "write_flash":
                    if item.name.hasPrefix("write-fail") {throw FlashError.failed("synthetic write failure")}
                case "verify_flash":
                    if item.name.hasPrefix("verify-fail") {throw FlashError.failed("synthetic verify failure")}
                default: XCTFail("Unexpected command")
                }
                return "OK"
            },stage:{_ in},present:{stages.append($0.code)})
            let selected:URL? = item.backupOnly ? nil : item.name == "capacity" ? oversized : firmware
            let action = {try flasher.execute(port:port,firmware:selected,backupDirectory:directory,
                expectedDevice:item.backupOnly ? nil:expected,backupBefore:item.backup)}
            switch item.name {
            case "unchecked":
                XCTAssertNil(try action())
                XCTAssertEqual(calls,["image_info","flash_id","read_mac","write_flash","verify_flash"])
                XCTAssertFalse(stages.contains("backup"))
                XCTAssertFalse(FileManager.default.fileExists(atPath:directory.path))
            case "checked","backup-only":
                let backup=try XCTUnwrap(action())
                XCTAssertEqual(try Data(contentsOf:backup),payload)
                XCTAssertEqual(try String(contentsOf:backup.appendingPathExtension("sha256"),encoding:.utf8),
                    MacFirmwareFlasher.hash(payload)+"  "+backup.lastPathComponent+"\n")
                XCTAssertEqual(calls,item.backupOnly ? ["flash_id","read_flash"] :
                    ["image_info","flash_id","read_flash","read_mac","write_flash","verify_flash"])
                XCTAssertTrue(stages.contains("backup"))
            default:
                XCTAssertThrowsError(try action(),item.name)
                if item.name.hasPrefix("write-fail") {
                    XCTAssertTrue(calls.contains("write_flash"));XCTAssertFalse(calls.contains("verify_flash"))
                } else if item.name.hasPrefix("verify-fail") {
                    XCTAssertTrue(calls.contains("write_flash"));XCTAssertTrue(calls.contains("verify_flash"))
                } else {
                    XCTAssertFalse(calls.contains("write_flash"),item.name)
                    XCTAssertFalse(calls.contains("verify_flash"),item.name)
                }
                if item.name.hasPrefix("first-id") || ["capacity","image-fail"].contains(item.name) {
                    XCTAssertFalse(calls.contains("read_flash"),item.name)
                }
                if !item.backup && !item.backupOnly {XCTAssertFalse(calls.contains("read_flash"),item.name)}
                if item.name == "image-fail" {XCTAssertFalse(calls.contains("flash_id"))}
                if item.name.hasPrefix("recheck") {XCTAssertTrue(calls.contains("read_mac"))}
                if ["backup-fail","short-backup","hash-sidecar-fail"].contains(item.name) {
                    XCTAssertTrue(calls.contains("read_flash"));XCTAssertFalse(calls.contains("read_mac"))
                }
            }
        }
    }

    func testESPFailureDiagnosticsOnlyRetainSanitizedProgress() throws {
        typealias Diagnostic = MacESPFlashDiagnostic
        let args = ["--chip","esp8266","--port","/dev/cu.fixture","--baud","115200",
                    "read_flash","0","4194304","/private/fixture.bin"]
        let context = try XCTUnwrap(Diagnostic.Context(args))
        let output = "MAC: 00:11:22:33:44:55\r163840 (3 %)\u{08}294912 (7 %)\r" +
            "163840 (3 %)\n5000000 (101 %)\n524288 (1 %)\n" +
            "SECRET_TOKEN /private/fixture.bin\n393216 (9 %"
        let progress = Diagnostic.Progress.parse(output, context: context)
        let record = Diagnostic(context: context, category: .exit, exit: 2, progress: progress)
        XCTAssertEqual(record.line, "ESP8266_FLASH_FAILURE phase=read_flash category=tool_exit exit=2 baud=115200 bytes=294912 percent=7")
        XCTAssertNil(Diagnostic.Context(["--chip","esp32p4"] + Array(args.dropFirst(2))))
        XCTAssertNil(Diagnostic.Context(["--chip","esp8266","read_flash","--help"]))
        var unknownBaud = args; unknownBaud[5] = "921600"
        XCTAssertNil(Diagnostic.Context(unknownBaud))
        var unknownLength = args; unknownLength[8] = "999999999"
        let invalidContext = try XCTUnwrap(Diagnostic.Context(unknownLength))
        XCTAssertNil(Diagnostic.Progress.parse(output,context:invalidContext).bytes)
        let unknown = Diagnostic(context:.init(.backup,baud: nil),category:.launch)
        XCTAssertEqual(unknown.line,"ESP8266_FLASH_FAILURE phase=read_flash category=launch_failure exit=unknown baud=unknown bytes=unknown percent=unknown")

        // Only a temporary fixture directory; no app logs or devices.
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let file = root.appendingPathComponent(Diagnostic.filename)
        Diagnostic.append(record,root:root)
        Diagnostic.append(unknown,root:root)
        XCTAssertEqual(try String(contentsOf:file,encoding:.utf8),record.line+"\n"+unknown.line+"\n")
        let mode = try XCTUnwrap(FileManager.default.attributesOfItem(atPath:file.path)[.posixPermissions] as? NSNumber)
        XCTAssertEqual(mode.intValue & 0o777,0o600)
        try Data(repeating:0,count:Diagnostic.maximumBytes).write(to:file)
        Diagnostic.append(record,root:root)
        XCTAssertEqual(try String(contentsOf:file,encoding:.utf8),record.line+"\n")
        // A pre-existing link must never redirect this best-effort log.
        try FileManager.default.removeItem(at:file)
        let unrelated = root.appendingPathComponent("unrelated.txt")
        try Data("sentinel".utf8).write(to:unrelated)
        try FileManager.default.createSymbolicLink(at:file,withDestinationURL:unrelated)
        Diagnostic.append(record,root:root)
        XCTAssertEqual(try String(contentsOf:unrelated,encoding:.utf8),"sentinel")
    }

    func testESPFailureDiagnosticsFromMockSubprocess() throws {
        typealias Diagnostic = MacESPFlashDiagnostic
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at:root,withIntermediateDirectories:true)
        defer { try? FileManager.default.removeItem(at:root) }
        let tool = root.appendingPathComponent("fixture.sh")
        // A mock child emits split CR-delimited progress and exits. It never
        // opens a port, creates a backup, runs esptool or touches app logs.
        let script = #"""
        #!/bin/sh
        printf 'fixture raw path and secret\r294'
        printf '912 (7 %%)\r'
        exit 2
        """#
        try Data(script.utf8).write(to:tool)
        try FileManager.default.setAttributes([.posixPermissions:0o700],ofItemAtPath:tool.path)
        var records:[Diagnostic] = []
        var displayed = ""
        for baud in ["460800","115200"] {
            let args = ["--chip","esp8266","--port","/dev/cu.fixture","--baud",baud,
                        "read_flash","0","4194304","private-test-path"]
            XCTAssertThrowsError(try MacFirmwareFlasher.process(tool.path,args,
                diagnostic:{records.append($0)},log:{displayed += $0}))
        }
        XCTAssertEqual(records.map{$0.line},["460800","115200"].map{
            "ESP8266_FLASH_FAILURE phase=read_flash category=tool_exit exit=2 baud=\($0) bytes=294912 percent=7"
        })
        XCTAssertEqual(records.count,2)
        for record in records {XCTAssertTrue(displayed.contains(record.line))}
        let tab5 = ["--chip","esp32p4","--port","/dev/cu.fixture","--baud","115200",
                    "read_flash","0","4194304","private-test-path"]
        XCTAssertThrowsError(try MacFirmwareFlasher.process(tool.path,tab5,diagnostic:{records.append($0)}))
        XCTAssertEqual(records.count,2,"TAB5 failures must not reach the ESP8266 sink")
    }

    func testESPBackupValidationDiagnosticsKeepFailureAndStopBeforeWrite() throws {
        typealias Diagnostic = MacESPFlashDiagnostic
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at:root,withIntermediateDirectories:true)
        defer { try? FileManager.default.removeItem(at:root) }
        let image = root.appendingPathComponent("private-image.bin")
        try Data(repeating:0xe9,count:2048).write(to:image)
        for (kind,expected) in [("length",Diagnostic.Category.length),("hash",.hash)] {
            var records:[Diagnostic] = []
            var writes = 0
            let flasher = MacFirmwareFlasher(run:{ args in
                if args.contains("flash_id") {return "Detected flash size: 256KB"}
                if args.contains("read_flash") {
                    let target = URL(fileURLWithPath:try XCTUnwrap(args.last))
                    try Data(repeating:0,count:kind == "length" ? 16:262144).write(to:target)
                    if kind == "hash" {
                        try FileManager.default.createDirectory(at:target.appendingPathExtension("sha256"),withIntermediateDirectories:true)
                    }
                    return "private fixture output\r" + (kind == "length" ? "16 (0 %)":"262144 (100 %)") + "\r"
                }
                if args.contains("write_flash") {writes += 1}
                return "OK"
            },stage:{_ in},diagnostic:{records.append($0)})
            XCTAssertThrowsError(try flasher.execute(port:"/dev/cu.fixture",firmware:image,
                backupDirectory:root.appendingPathComponent(kind),backupBefore:true))
            XCTAssertEqual(writes,0)
            XCTAssertEqual(records.count,1)
            let record = try XCTUnwrap(records.first)
            XCTAssertEqual(record.category,expected)
            let progress = kind == "length" ? "bytes=16 percent=0":"bytes=262144 percent=100"
            XCTAssertEqual(record.line,"ESP8266_FLASH_FAILURE phase=read_flash category=\(expected.rawValue) exit=unknown baud=460800 "+progress)
        }
    }

    @MainActor func testOptionalBackupCheckboxBilingualLayout() throws {
        _=NSApplication.shared
        let savedLanguage=UiText.language
        defer {UiText.apply(savedLanguage)}
        let output=ProcessInfo.processInfo.environment["AIBOT_ESP_BACKUP_UI_PREVIEW_DIR"].map{URL(fileURLWithPath:$0)}
        if let output {try FileManager.default.createDirectory(at:output,withIntermediateDirectories:true)}
        var attempted=0
        let controller=MacFirmwareFlashWindow(bridgePort:"/dev/cu.fixture",begin:{attempted+=1;return false},
            suspend:{attempted+=1},finish:{_ in attempted+=1},discover:{["/dev/cu.fixture"]},watchDevices:false)
        let window=try XCTUnwrap(controller.window)
        let content=try XCTUnwrap(window.contentView)
        func descendants(_ view:NSView)->[NSView]{[view]+view.subviews.flatMap(descendants)}
        let checkbox=try XCTUnwrap(descendants(content).compactMap{$0 as? NSButton}.first{
            $0.identifier?.rawValue=="esp8266-flash-backup-before"
        })
        let page=try XCTUnwrap(descendants(content).compactMap{$0 as? MacBridgeSettingsPage}.first)
        XCTAssertEqual(checkbox.state,.off)
        XCTAssertEqual(window.contentMinSize,NSSize(width:600,height:440))
        for language in ["zh-CN","en"] {
            UiText.apply(language)
            XCTAssertEqual(checkbox.title,UiText.get("flash.backup_before"))
            XCTAssertNotEqual(checkbox.title,"flash.backup_before")
            for (name,size) in [("normal",NSSize(width:680,height:560)),("minimum",NSSize(width:600,height:440))] {
                window.setContentSize(size)
                content.layoutSubtreeIfNeeded();page.fitDocument();content.layoutSubtreeIfNeeded()
                page.contentView.scroll(to:.zero);page.reflectScrolledClipView(page.contentView)
                XCTAssertFalse(checkbox.isHidden);XCTAssertTrue(checkbox.isEnabled)
                XCTAssertEqual(checkbox.state,.off)
                let font=checkbox.font ?? NSFont.systemFont(ofSize:NSFont.systemFontSize)
                let labelWidth=ceil((checkbox.title as NSString).size(withAttributes:[.font:font]).width)
                XCTAssertGreaterThanOrEqual(checkbox.bounds.width,labelWidth+16)
                XCTAssertGreaterThanOrEqual(checkbox.bounds.width+1,checkbox.fittingSize.width)
                let rect=checkbox.convert(checkbox.bounds,to:page.contentView)
                XCTAssertTrue(page.contentView.bounds.contains(rect),"Optional backup checkbox clipped at \(language) \(name)")
                if let output {try MacTab5UIValidation.render(content,to:output.appendingPathComponent("esp8266-backup-\(language)-\(name).png"))}
            }
        }
        checkbox.state = .on
        UiText.apply("zh-CN")
        XCTAssertEqual(checkbox.state,.on,"Changing interface language must not reset a selected option")
        XCTAssertEqual(attempted,0,"Visual fixture must not begin/write/read any firmware operation")
        window.orderOut(nil)
    }
}
