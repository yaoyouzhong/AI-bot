import Foundation
import AVFoundation
import Speech

final class MacTab5Speech {
    private let lock = NSRecursiveLock()
    private var recognizer: SFSpeechRecognizer?
    private var request: SFSpeechAudioBufferRecognitionRequest?
    private var recognition: SFSpeechRecognitionTask?
    private var engine: AVAudioEngine?
    private var generation = UUID()
    private var transcript = MacTab5SpeechTranscript()
    private var updates = 0, timedUpdates = 0
    private var lastDiagnostics = ""
    private var inputName = ""
    func backend(input: @escaping () -> MacAudioInput? = { nil }) -> MacTab5SpeechBackend {
        .init(start: { [self] source, callback in try start(source, selected: input(), callback: callback) }, feed: feed, finish: finish, cancel: cancel, diagnostics: diagnostics, sourceName: sourceName)
    }
    private func sourceName() -> String {
        lock.lock(); defer { lock.unlock() }
        return inputName
    }
    private func diagnostics() -> String {
        lock.lock(); defer { lock.unlock() }; return lastDiagnostics
    }
    static func authorize(_ completion: @escaping (Bool) -> Void) {
        SFSpeechRecognizer.requestAuthorization { status in
            guard status == .authorized else { DispatchQueue.main.async { completion(false) }; return }
            AVCaptureDevice.requestAccess(for: .audio) { allowed in DispatchQueue.main.async { completion(allowed) } }
        }
    }
    // A previously denied/restricted permission needs Settings, not another
    // native consent request. TAB5 PCM never needs Mac microphone access.
    static func blockedPermissions(source: String,
                                   speech: SFSpeechRecognizerAuthorizationStatus = SFSpeechRecognizer.authorizationStatus(),
                                   microphone: AVAuthorizationStatus = AVCaptureDevice.authorizationStatus(for: .audio)) -> [MacPermissionSetup.Step] {
        var steps: [MacPermissionSetup.Step] = []
        if speech == .denied || speech == .restricted { steps.append(.speech) }
        if source == "pc", microphone == .denied || microphone == .restricted { steps.append(.microphone) }
        return steps
    }

    // Request only the capabilities this explicit take needs. Always finish
    // asynchronously; a device RPC never waits for a system consent dialog.
    static func preparePermission(source: String, current: @escaping () -> Bool, completion: @escaping (Bool) -> Void) -> Bool {
        let speech = SFSpeechRecognizer.authorizationStatus()
        let microphone = AVCaptureDevice.authorizationStatus(for: .audio)
        guard speech == .notDetermined || (source == "pc" && microphone == .notDetermined) else { return false }
        DispatchQueue.main.async {
            guard current() else { return }
            func microphoneIfNeeded(_ allowed: Bool) {
                guard current() else { return }
                guard allowed, source == "pc" else { completion(allowed); return }
                AVCaptureDevice.requestAccess(for: .audio, completionHandler: completion)
            }
            if speech == .notDetermined {
                SFSpeechRecognizer.requestAuthorization { status in
                    DispatchQueue.main.async { microphoneIfNeeded(status == .authorized) }
                }
            } else {
                microphoneIfNeeded(speech == .authorized)
            }
        }
        return true
    }
    private func start(_ source: String, selected: MacAudioInput?, callback: @escaping (String, Bool, MacTab5SpeechFailure?) -> Void) throws {
        lock.lock(); defer { lock.unlock() }; cancel()
        updates = 0; timedUpdates = 0; lastDiagnostics = ""; inputName = ""
        guard SFSpeechRecognizer.authorizationStatus() == .authorized, let recognizer = SFSpeechRecognizer(locale: Locale(identifier: "zh-CN")), recognizer.isAvailable, recognizer.supportsOnDeviceRecognition else { throw MacTab5Error.unavailable }
        let request = SFSpeechAudioBufferRecognitionRequest(); request.requiresOnDeviceRecognition = true; request.shouldReportPartialResults = true; request.taskHint = .dictation
        self.recognizer = recognizer; self.request = request
        let callbacks = OperationQueue(); callbacks.maxConcurrentOperationCount = 1; recognizer.queue = callbacks
        let owner = generation
        recognition = recognizer.recognitionTask(with: request) { [weak self] result, error in
            guard let self else { return }
            self.lock.lock()
            guard self.generation == owner else { self.lock.unlock(); return }
            let transcription = result?.bestTranscription
            let segments = transcription?.segments ?? []
            let text = self.transcript.update(transcription?.formattedString ?? "",
                start: segments.map(\.timestamp).min(), end: segments.map { $0.timestamp + $0.duration }.max())
            if transcription != nil {
                self.updates += 1
                if segments.contains(where: { $0.timestamp > 0 || $0.duration > 0 }) { self.timedUpdates += 1 }
                self.lastDiagnostics = "本地识别：\(self.updates) 次结果 · \(self.timedUpdates) 次含有效音频位置 · 保留 \(self.transcript.utteranceCount) 段"
            }
            self.lock.unlock()
            // Never call into the voice owner while holding the backend lock:
            // stop/feed take those locks in the opposite order.
            callback(text, result?.isFinal == true, error.map(MacTab5SpeechFailure.init))
        }
        if source == "pc" {
            guard AVCaptureDevice.authorizationStatus(for: .audio) == .authorized else { cancel(); throw MacTab5Error.unavailable }
            let engine = AVAudioEngine(), input = engine.inputNode
            do { try MacAudioInputs.apply(to:input, selected: selected) } catch { cancel(); throw error }
            let format = input.outputFormat(forBus:0)
            guard format.sampleRate > 0, format.channelCount > 0 else { cancel(); throw MacTab5Error.unavailable }
            input.installTap(onBus: 0, bufferSize: 1024, format: format) { buffer, _ in request.append(buffer) }
            self.engine = engine; engine.prepare()
            do { try engine.start() } catch { cancel(); throw error }
            let actual = MacAudioInputs.activeInput(of: input)
            if let selected, actual?.uid != selected.uid {
                cancel(); throw MacTab5LocalError.invalid("实际收音设备与所选麦克风不一致，本段已停止，请检查后重录。")
            }
            if let actual { inputName = MacAudioInputs.displayName(actual) }
        }
    }
    private func feed(_ pcm: [Int16]) throws {
        lock.lock(); defer { lock.unlock() }
        guard let request, let format = AVAudioFormat(commonFormat: .pcmFormatFloat32, sampleRate: 16000, channels: 1, interleaved: false), let buffer = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: AVAudioFrameCount(pcm.count)), let channel = buffer.floatChannelData?[0] else { throw MacTab5Error.unavailable }
        buffer.frameLength = AVAudioFrameCount(pcm.count)
        for index in pcm.indices { channel[index] = Float(pcm[index]) / 32768 }; request.append(buffer)
    }
    private func finish() {
        lock.lock(); defer { lock.unlock() }; _ = sourceName(); engine?.stop(); engine?.inputNode.removeTap(onBus: 0); engine = nil; request?.endAudio()
    }
    private func cancel() {
        lock.lock(); defer { lock.unlock() }; engine?.stop(); engine?.inputNode.removeTap(onBus: 0); engine = nil
        generation = UUID(); transcript = MacTab5SpeechTranscript()
        recognition?.cancel(); recognition = nil; request = nil; recognizer = nil
    }
    deinit { cancel() }
}
