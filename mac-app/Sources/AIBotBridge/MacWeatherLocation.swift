import CryptoKit
import CoreLocation
import Foundation

// Created and driven on the main run loop required by CLLocationManager.
@MainActor
final class MacWeatherLocation: NSObject, CLLocationManagerDelegate {
    static let shared = MacWeatherLocation()
    private let manager = CLLocationManager()
    private var pending: [CheckedContinuation<(Double, Double), Error>] = []
    private var canPrompt = false
    private var timeout: Task<Void, Never>?
    struct SystemPlace {
        var name = "当前位置"
        var mainland: Bool?
    }
    private let reverseLookup: (Double, Double) async -> SystemPlace?
    private var place: (latitude: Double, longitude: Double, value: SystemPlace?, updatedAt: Date)?
    var authorizationChanged: (() -> Void)?
    var authorizationStatus: CLAuthorizationStatus { manager.authorizationStatus }
    enum Failure: LocalizedError {
        case denied, needsAuthorization, unavailable
        var errorDescription: String? {
            switch self {
            case .denied: return "定位未授权。请在系统设置允许 AI-bot Bridge 后重试。"
            case .needsAuthorization: return "请先在「系统授权」允许定位，或点击「获取当前位置」。"
            case .unavailable: return "暂时无法定位，已保留上次天气；请检查系统定位服务。"
            }
        }
    }
    init(reverseLookup: ((Double, Double) async -> String?)? = nil) {
        if let reverseLookup {
            self.reverseLookup = { lat, lon in await reverseLookup(lat, lon).map { SystemPlace(name: $0) } }
        } else { self.reverseLookup = Self.reverseGeocode }
        super.init()
        manager.delegate = self
        manager.desiredAccuracy = kCLLocationAccuracyHundredMeters
    }
    func namedLocation() async throws -> (Double, Double, String) {
        let point = try await locate()
        let grid = Self.weatherGrid(latitude: point.0, longitude: point.1)
        return (grid.0, grid.1, await placeName(latitude: point.0, longitude: point.1))
    }
    func placeName(latitude: Double, longitude: Double, now: Date = Date()) async -> String {
        await systemPlace(latitude: latitude, longitude: longitude, now: now).name
    }

    // This cache only accepts Core Location results, never provider responses.
    func systemPlace(latitude: Double, longitude: Double, now: Date) async -> SystemPlace {
        let old = place.flatMap { $0.latitude == latitude && $0.longitude == longitude ? $0 : nil }
        if let old, (0..<(old.value == nil ? 900.0 : 21_600.0)).contains(now.timeIntervalSince(old.updatedAt)) {
            return old.value ?? SystemPlace()
        }
        let result = await reverseLookup(latitude, longitude) ?? old?.value
        place = (latitude, longitude, result, now)
        return result ?? SystemPlace()
    }

    private static func reverseGeocode(latitude: Double, longitude: Double) async -> SystemPlace? {
        let geocoder = CLGeocoder()
        let deadline = Task {
            do { try await Task.sleep(nanoseconds: 5_000_000_000) } catch { return }
            geocoder.cancelGeocode()
        }
        defer { deadline.cancel() }
        guard let mark = try? await geocoder.reverseGeocodeLocation(
            CLLocation(latitude: latitude, longitude: longitude), preferredLocale: Locale(identifier: "zh_CN")).first else { return nil }
        let name = placeLabel(city: mark.locality ?? mark.subAdministrativeArea, district: mark.subLocality,
                              region: mark.administrativeArea)
        return SystemPlace(name: name ?? "当前位置",
                           mainland: mainland(iso: mark.isoCountryCode, region: mark.administrativeArea))
    }

    nonisolated static func mainland(iso: String?, region: String?) -> Bool? {
        guard let iso, iso.count == 2 else { return nil }
        guard iso.uppercased() == "CN" else { return false }
        guard let region, !region.isEmpty else { return nil }
        return MacQWeatherService.isMainland(country: "China", region: region)
    }
    nonisolated static func placeLabel(city: String?, district: String?, region: String?) -> String? {
        func clean(_ value: String?) -> String? {
            guard let value, !value.contains("\0") else { return nil }
            let result = value.components(separatedBy: .whitespacesAndNewlines).filter { !$0.isEmpty }.joined(separator: " ")
            return result.isEmpty || result.utf8.count > 160 ? nil : result
        }
        let city = clean(city) ?? clean(region), district = clean(district)
        guard let city else { return district }
        guard let district, district != city else { return city }
        if district.hasPrefix(city) { return district }
        if city.hasSuffix(district) { return city }
        return city + " " + district
    }
    func requireAuthorization() throws {
        switch manager.authorizationStatus {
        case .authorizedAlways, .authorizedWhenInUse: return
        case .notDetermined: throw Failure.needsAuthorization
        case .denied, .restricted: throw Failure.denied
        @unknown default: throw Failure.unavailable
        }
    }
    func requestAuthorization() {
        guard manager.authorizationStatus == .notDetermined else { return }
        manager.requestWhenInUseAuthorization()
    }
    func locate(prompt: Bool = true) async throws -> (Double, Double) {
        if !prompt { try requireAuthorization() }
        return try await withCheckedThrowingContinuation { continuation in
            pending.append(continuation)
            guard pending.count == 1 else { return }
            canPrompt = prompt
            timeout = Task { [weak self] in
                do { try await Task.sleep(nanoseconds: 30_000_000_000) }
                catch { return }
                self?.finish(.failure(Failure.unavailable))
            }
            authorizeAndStart()
        }
    }
    private func authorizeAndStart() {
        guard !pending.isEmpty else { return }
        switch manager.authorizationStatus {
        case .notDetermined:
            if canPrompt { requestAuthorization() }
            else { finish(.failure(Failure.needsAuthorization)) }
        case .authorizedAlways, .authorizedWhenInUse: manager.startUpdatingLocation()
        case .denied, .restricted: finish(.failure(Failure.denied))
        @unknown default: finish(.failure(Failure.unavailable))
        }
    }
    nonisolated func locationManagerDidChangeAuthorization(_ manager: CLLocationManager) {
        Task { @MainActor in
            self.authorizeAndStart()
            self.authorizationChanged?()
        }
    }
    nonisolated func locationManager(_ manager: CLLocationManager, didUpdateLocations locations: [CLLocation]) {
        guard let location = locations.last, location.horizontalAccuracy >= 0,
              abs(location.timestamp.timeIntervalSinceNow) < 120,
              CLLocationCoordinate2DIsValid(location.coordinate) else { return }
        // Use an approximate 100 m grid in memory for district lookup. The
        // editor displays and saves only its existing coarser grid.
        let grid = ((location.coordinate.latitude * 1000).rounded() / 1000,
                    (location.coordinate.longitude * 1000).rounded() / 1000)
        Task { @MainActor in self.finish(.success(grid)) }
    }
    nonisolated static func weatherGrid(latitude: Double, longitude: Double) -> (Double, Double) {
        ((latitude * 100).rounded() / 100, (longitude * 100).rounded() / 100)
    }
    nonisolated func locationManager(_ manager: CLLocationManager, didFailWithError error: Error) {
        if (error as? CLError)?.code == .locationUnknown { return }
        let failure = (error as? CLError)?.code == .denied ? Failure.denied : Failure.unavailable
        Task { @MainActor in self.finish(.failure(failure)) }
    }
    private func finish(_ result: Result<(Double, Double), Error>) {
        let requests = pending
        guard !requests.isEmpty else { return }
        pending.removeAll(); canPrompt = false; timeout?.cancel(); timeout = nil
        manager.stopUpdatingLocation()
        requests.forEach { $0.resume(with: result) }
    }
}

extension MacWeatherLocation {
    nonisolated static func gridID(_ lat: Int, _ lon: Int) -> Data {
        Data(SHA256.hash(data: Data("\(lat),\(lon)".utf8)))
    }

    // Match against the original fix, not the previous sample. Two grid steps
    // absorb GPS noise without making a series of small moves unbounded.
    nonisolated static func stableGrid(_ point: (Double, Double), matching anchor: Data?) throws -> (Int, Int) {
        guard (-90...90).contains(point.0), (-180...180).contains(point.1) else {
            throw MacQWeatherService.Failure.configuration
        }
        let lat = Int((point.0 * 1000).rounded()), lon = Int((point.1 * 1000).rounded())
        if let anchor {
            for i in -2...2 {
                for j in -2...2 where i*i + j*j <= 5 {
                    if gridID(lat+i, lon+j) == anchor { return (lat+i, lon+j) }
                }
            }
        }
        return (lat, lon)
    }
}
