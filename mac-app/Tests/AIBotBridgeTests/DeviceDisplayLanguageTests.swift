import XCTest
@testable import AIBotBridge

final class DeviceDisplayLanguageTests: XCTestCase {
    func testOptionalMetadataAndIndependentResourceKinds() throws {
        let raw=#"{"device":"AI-bot","version":1,"ip":"192.168.1.42","usb_active":false,"bridge_online":true,"mode":"weather","brightness":70,"device_id":"esp8266-aabbccddeeff","display_language":"en","display_language_supported":true}"#
        let info=try JSONDecoder().decode(DeviceInfo.self,from:Data(raw.utf8))
        XCTAssertEqual(MacDeviceDisplayLanguage.observation(info)?.language,"en")
        let state=MacDeviceLanguageState();state.observe(info);XCTAssertEqual(state.language,"en")
        state.handshake(id:info.deviceId,language:nil,supported:nil);XCTAssertNil(state.language)
        XCTAssertEqual((1...13).filter { MacDeviceDisplayLanguage.includeResource($0,language:"en") },[1,2,3,5,6,9,10,11,12,13])
        XCTAssertTrue((1...13).allSatisfy { MacDeviceDisplayLanguage.includeResource($0,language:nil) })
        XCTAssertFalse(MacDeviceDisplayLanguage.supported("future"))
        XCTAssertEqual(MacDeviceAscii.width("Freezing drizzle",1),96)
        XCTAssertEqual(MacDeviceAscii.raster("Wed",4,0xFFE0).count,MacDeviceAscii.width("Wed",4)*26)
    }
    func testLanguageEndpointPreservesTargetAndAuthorization() throws {
        let request=try DeviceAdminService.makeRequest(host:"192.168.1.42",token:String(repeating:"x",count:32),path:"/api/display-language",method:"POST")
        XCTAssertEqual(request.url?.path,"/api/display-language")
        XCTAssertEqual(request.value(forHTTPHeaderField:"X-AIBot-Token"),String(repeating:"x",count:32))
        XCTAssertThrowsError(try DeviceAdminService.makeRequest(host:"8.8.8.8",token:String(repeating:"x",count:32),path:"/api/display-language",method:"POST"))
        XCTAssertThrowsError(try DeviceAdminService.makeRequest(host:"192.168.1.42",token:"short",path:"/api/display-language",method:"POST"))
    }
    func testOnlyAuthenticatedStatusCanReportLanguage() {
        let token=String(repeating:"t",count:32)
        let server=HTTPStatusServer(port:12345,token:{token},snapshot:{Data("{}".utf8)})
        let fields="X-AIBot-Device-Id: esp8266-aabbccddeeff\r\nX-AIBot-Display-Language: en\r\n"
        _=server.response(for:"GET /status HTTP/1.1\r\n"+fields+"\r\n")
        XCTAssertNil(server.reportedESPLanguage)
        _=server.response(for:"GET /status HTTP/1.1\r\nX-AIBot-Token: \(token)\r\n"+fields+"\r\n")
        XCTAssertEqual(server.reportedESPLanguage,"en")
        _=server.response(for:"GET /status HTTP/1.1\r\nX-AIBot-Token: wrong\r\nX-AIBot-Display-Language: zh-CN\r\n\r\n")
        XCTAssertEqual(server.reportedESPLanguage,"en")
    }

}
