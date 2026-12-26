import AppKit

/// The two tabs edit the same draft; changing tabs never saves or discards it.
final class MacDataSettingsForm {
    let automatic = UiText.checkbox("weather.automatic_mac")
    let provider = NSPopUpButton()
    let weatherHost: NSTextField
    let weatherKey = NSSecureTextField()
    let city: NSTextField
    let latitude: NSTextField
    let longitude: NSTextField
    let stocks: NSTextField
    let form: MacBridgeSettingsForm
    private var checking = false
    private let sourceFields: MacWeatherSourceFields

    init(_ preferences: MacDataPreferences, selectedTab: Int = 0, standalone: Bool = false, preview: ((MacDataPreferences,String?) async throws -> WeatherSnapshot)? = nil) {
        automatic.state = preferences.automaticLocation ? .on : .off
        provider.addItems(withTitles: ["Open-Meteo", UiText.get("weather.qweather")]); UiText.bind(provider, slot: "options") { $0.item(at: 1)?.title = UiText.get("weather.qweather") }
        provider.selectItem(at: preferences.weatherProvider == "qweather" ? 1 : 0)
        weatherHost = NSTextField(string: preferences.qweatherHost)
        UiText.placeholder(weatherHost,"weather.host_placeholder")
        UiText.placeholder(weatherKey,"weather.key_keep")
        city = NSTextField(string: preferences.city)
        latitude = NSTextField(string: preferences.latitude.map { String($0) } ?? "")
        longitude = NSTextField(string: preferences.longitude.map { String($0) } ?? "")
        stocks = NSTextField(string: preferences.symbols.joined(separator: ","))
        let weather = MacBridgeSettingsPage(), stockPage = MacBridgeSettingsPage()
        weather.heading(UiText.text("weather.location_title"), subtitle: UiText.text("weather.select_source"))
        weather.field(UiText.text("weather.provider"), provider)
        var credentials: [NSView] = []
        for (title, control) in [(UiText.text("weather.host"), weatherHost), (UiText.text("weather.key_mac"), weatherKey)] {
            let group = NSStackView(); group.orientation = .vertical; group.alignment = .leading; group.spacing = 8
            group.addArrangedSubview(MacBridgeSettingsStyle.label(title)); group.addArrangedSubview(control)
            control.widthAnchor.constraint(equalTo: group.widthAnchor).isActive = true
            weather.add(group); credentials.append(group)
        }
        sourceFields = MacWeatherSourceFields(provider: provider, fields: credentials)
        weather.section(UiText.text("weather.location"))
        weather.add(automatic); weather.field(UiText.text("weather.city"), city)
        let coordinates = NSGridView(views: [[MacBridgeSettingsStyle.label(UiText.text("weather.latitude")), latitude], [MacBridgeSettingsStyle.label(UiText.text("weather.longitude")), longitude]])
        coordinates.rowSpacing = 12; coordinates.columnSpacing = 12; weather.add(coordinates)
        weather.add(MacBridgeSettingsStyle.note(UiText.text("weather.privacy_note")))
        stockPage.heading(UiText.text("stocks.title"), subtitle: UiText.text("stocks.subtitle_mac"))
        stockPage.field(UiText.text("stocks.codes_limit"), stocks)
        stockPage.add(MacBridgeSettingsStyle.note(UiText.text("stocks.prefix_note")))
        stockPage.section(UiText.text("data.save_refresh"))
        stockPage.add(MacBridgeSettingsStyle.note(UiText.text("data.tabs_note")))
        let tabs = MacBridgeSettingsTabs(keys: [("weather.location_title", weather), ("stocks.title", stockPage)]); tabs.select(selectedTab)
        form = MacBridgeSettingsForm(UiText.text(standalone ? "weather.location_title" : "data.weather_stocks"), height: 680, confirm: UiText.text("common.save_refresh"), body: standalone ? weather : tabs)
        let locate = MacSettingsButton(UiText.text("weather.locate")) { [weak self] in
            guard let self,!self.checking else { return }; self.checking = true; UiText.set(self.form.status, UiText.text("weather.locating"))
            Task { @MainActor [weak self] in
                guard let self else { return }; defer { self.checking = false }
                do { let value = try await MacWeatherLocation.shared.namedLocation(); self.latitude.stringValue = String(value.0); self.longitude.stringValue = String(value.1); self.city.stringValue = value.2; self.automatic.state = .on; UiText.set(self.form.status, UiText.text("weather.located_mac")) }
                catch { UiText.raw(self.form.status, error.localizedDescription) }
            }
        }
        let test = MacSettingsButton(UiText.text("weather.test")) { [weak self] in
            guard let self,!self.checking,let preview else { return }
            do {
                let draft = try self.preferences(), key = self.weatherKey.stringValue.trimmingCharacters(in:.whitespacesAndNewlines)
                self.checking = true; UiText.set(self.form.status, UiText.text("weather.testing_unsaved"))
                Task { @MainActor [weak self] in guard let self else { return }; defer { self.checking = false }
                    do {
                        let value = try await preview(draft, key.isEmpty ? nil : key)
                        UiText.bind(self.form.status) { status in
                            let provider = value.source == "qweather" ? UiText.get("weather.qweather") : value.source
                            status.stringValue = UiText.format("weather.test_result_unsaved", provider, value.city,
                                                               value.condition, Int(value.temperature.rounded())) +
                                value.weatherAttributions.map { "\n" + $0 }.joined()
                        }
                    }
                    catch { UiText.set(self.form.status, UiText.text("weather.test_failed", error.localizedDescription)) }
                }
            } catch { UiText.raw(self.form.status, error.localizedDescription) }
        }
        weather.add(MacBridgeSettingsStyle.row([locate,test]))
    }
    func preferences() throws -> MacDataPreferences {
        let a = latitude.stringValue.trimmingCharacters(in:.whitespacesAndNewlines), b = longitude.stringValue.trimmingCharacters(in:.whitespacesAndNewlines)
        let lat = Double(a), lon = Double(b)
        guard (a.isEmpty && b.isEmpty) || (lat.map { $0.isFinite && (-90...90).contains($0) } == true && lon.map { $0.isFinite && (-180...180).contains($0) } == true) else { throw MacTab5LocalError.invalid(UiText.get("weather.invalid_coordinates")) }
        let city = city.stringValue.trimmingCharacters(in:.whitespacesAndNewlines), host = weatherHost.stringValue.trimmingCharacters(in:.whitespacesAndNewlines).lowercased()
        guard automatic.state == .on || !city.isEmpty || lat != nil else { throw MacTab5LocalError.invalid(UiText.get("weather.select_location")) }
        guard provider.indexOfSelectedItem == 0 || MacQWeatherService.validHost(host) else { throw MacQWeatherService.Failure.configuration }
        return .init(city:city,latitude:lat,longitude:lon,symbols:MacDataPreferences.load().symbols,automaticLocation:automatic.state == .on,weatherProvider:provider.indexOfSelectedItem == 0 ? "open-meteo":"qweather",qweatherHost:host)
    }
}
