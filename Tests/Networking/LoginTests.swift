import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

nonisolated enum L10n { static func string(_ key: String) -> String { key } }

// Every request is served from this process. Unknown paths and origins fail the test.
nonisolated final class LoginFixture: URLProtocol {
    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }
    override func stopLoading() {}
    override func startLoading() {
        let url = request.url!
        precondition(url.scheme == "https" && url.host == "login.fixture.invalid")
        var data = request.httpBody ?? Data()
        if data.isEmpty, let stream = request.httpBodyStream {
            stream.open()
            defer { stream.close() }
            var chunk = [UInt8](repeating: 0, count: 256)
            while true {
                let count = stream.read(&chunk, maxLength: chunk.count)
                precondition(count >= 0)
                if count == 0 { break }
                data.append(contentsOf: chunk.prefix(count))
            }
        }
        let body = String(decoding: data, as: UTF8.self)
        let json: String
        var headers = ["Content-Type": "application/json"]
        switch url.path {
        case "/api/login/qrcode/unikey":
            precondition(body == "type=3")
            json = #"{"code":200,"data":{"unikey":"fixture+key"}}"#
        case "/api/login/qrcode/client/login":
            if body.contains("key=fixture%2Bkey") { json = #"{"code":801}"# }
            else if body.contains("key=scanned") { json = #"{"code":802}"# }
            else if body.contains("key=expired") { json = #"{"code":800}"# }
            else if body.contains("key=signed") {
                headers["Set-Cookie"] = "MUSIC_U=offline-fixture; Path=/; Secure; HttpOnly"
                json = #"{"code":803}"#
            } else if body.contains("key=invalid") {
                json = #"{"code":803}"#
            } else { fatalError("Unexpected QR poll") }
        case "/api/w/nuser/account/get":
            if request.value(forHTTPHeaderField: "Cookie") == "MUSIC_U=offline-fixture" {
                json = #"{"code":200,"account":{"id":7}}"#
            } else {
                json = #"{"code":200,"account":null}"#
            }
        default: fatalError("No external network permitted")
        }
        let http = HTTPURLResponse(url: url, statusCode: 200, httpVersion: "HTTP/1.1", headerFields: headers)!
        client!.urlProtocol(self, didReceive: http, cacheStoragePolicy: .notAllowed)
        client!.urlProtocol(self, didLoad: Data(json.utf8))
        client!.urlProtocolDidFinishLoading(self)
    }
}

@main struct LoginChecks {
    static func main() async throws {
        for (domain, path, expires) in [
            ("other.invalid", "/", Date.distantFuture),
            ("login.fixture.invalid", "/outside/", Date.distantFuture),
            ("login.fixture.invalid", "/", Date.distantPast),
        ] {
            let cookie = HTTPCookie(properties: [
                .name: "MUSIC_U", .value: "offline-fixture",
                .domain: domain, .path: path, .expires: expires
            ])!
            #if canImport(FoundationNetworking)
            // Corelibs FoundationNetworking omits path filtering in cookies(for:).
            if path != "/" { continue }
            #endif
            precondition(NeteaseLoginSession.cookieHeader(from: [cookie]) == nil)
        }
        let config = URLSessionConfiguration.ephemeral
        config.protocolClasses = [LoginFixture.self]
        config.urlCredentialStorage = nil
        config.urlCache = nil
        precondition(config.httpCookieStorage?.cookies?.isEmpty != false)
        let session = NeteaseLoginSession(configuration: config)
        let initial = try await session.makeQR()
        precondition(initial.url.lastPathComponent == "login" && initial.key == "fixture+key")
        guard case .waiting = try await session.poll(initial) else { fatalError() }
        guard case .scanned = try await session.poll(.init(key: "scanned", url: initial.url)) else { fatalError() }
        guard case .expired = try await session.poll(.init(key: "expired", url: initial.url)) else { fatalError() }
        do {
            _ = try await session.poll(.init(key: "invalid", url: initial.url))
            fatalError("Accepted 803 without a session")
        } catch NeteaseLoginSession.LoginError.noSession {}
        do {
            _ = try await session.verifiedCookie("MUSIC_U=invalid-fixture")
            fatalError("Accepted invalid session")
        } catch NeteaseLoginSession.LoginError.noSession {}
        guard case .signedIn(let value) = try await session.poll(.init(key: "signed", url: initial.url)) else { fatalError() }
        precondition(value == "MUSIC_U=offline-fixture")
        let secondConfig = URLSessionConfiguration.ephemeral
        secondConfig.protocolClasses = [LoginFixture.self]
        let otherSession = NeteaseLoginSession(configuration: secondConfig)
        do {
            _ = try await otherSession.poll(.init(key: "invalid", url: initial.url))
            fatalError("Leaked a previous transaction into another sign-in")
        } catch NeteaseLoginSession.LoginError.noSession {}
        print("PASS: QR generation, waiting, scanned, expired, rejected and verified sessions, transaction isolation")
    }
}
