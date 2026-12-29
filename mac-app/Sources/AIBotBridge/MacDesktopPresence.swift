import AppKit
import Darwin

enum MacDesktopPresence {
    // Called on the serial activity queue. Restrict terminal detection to the
    // current user and a controlling TTY. No command arguments or environment.
    static func capture() -> (Bool?, Bool?) {
        func running(_ id: String) -> Bool {
            NSRunningApplication.runningApplications(withBundleIdentifier: id).contains { !$0.isTerminated }
        }
        let codex = running("com.openai.codex")
        let claude = running("com.anthropic.claudefordesktop")
        var mib = [CTL_KERN, KERN_PROC, KERN_PROC_UID, Int32(getuid())]
        var size = 0
        let unknown: (Bool?, Bool?) = (codex ? true : nil, claude ? true : nil)
        guard sysctl(&mib, 4, nil, &size, nil, 0) == 0, size > 0 else { return unknown }
        let stride = MemoryLayout<kinfo_proc>.stride
        var rows = [kinfo_proc](repeating: kinfo_proc(), count: size / stride + 32)
        size = rows.count * stride
        guard rows.withUnsafeMutableBytes({ sysctl(&mib, 4, $0.baseAddress, &size, nil, 0) }) == 0 else { return unknown }
        var tools = Set<String>()
        for var row in rows.prefix(size / stride) where row.kp_eproc.e_tdev != -1 && row.kp_proc.p_stat != SZOMB {
            let tool = withUnsafeBytes(of: &row.kp_proc.p_comm) { String(decoding: $0.prefix { $0 != 0 }, as: UTF8.self) }
            if tool == "codex" || tool == "claude" { tools.insert(tool) }
        }
        return (codex || tools.contains("codex"), claude || tools.contains("claude"))
    }
}
