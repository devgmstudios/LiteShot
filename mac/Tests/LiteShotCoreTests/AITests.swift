import AppKit
import CryptoKit
import XCTest
@testable import LiteShotCore

/// Answers SyncNode's endpoints from memory, the way the real service does (its chat reply wrapped in a prediction),
/// and remembers what was sent. No real key or credit is involved.
final class StubSyncNode: URLProtocol {
    nonisolated(unsafe) static var requests: [[String: Any]] = []
    nonisolated(unsafe) static var polls = 0
    nonisolated(unsafe) static var lastBody = Data()
    nonisolated(unsafe) static var lastRequest: URLRequest?

    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }

    override func startLoading() {
        var body: [String: Any] = [:]
        if let stream = request.httpBodyStream {
            stream.open()
            var data = Data()
            var buffer = [UInt8](repeating: 0, count: 4096)
            while stream.hasBytesAvailable { let n = stream.read(&buffer, maxLength: buffer.count); if n <= 0 { break }; data.append(buffer, count: n) }
            stream.close()
            StubSyncNode.lastBody = data
            body = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] ?? [:]
        } else if let data = request.httpBody {
            StubSyncNode.lastBody = data
            body = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] ?? [:]
        }
        StubSyncNode.requests.append(body)
        StubSyncNode.lastRequest = request
        let path = request.url?.path ?? ""
        var status = 200
        var reply: Any
        switch path {
        case "/chat-completion":
            if (body["model"] as? String) == "nobody/no-such-model" {
                status = 404
                reply = ["error": ["message": "No endpoints found for nobody/no-such-model."]] as [String: Any]
            } else {
                let message: [String: Any] = ["role": "assistant", "content": "**Revenue** grew 24%.\n- Customers up 9%"]
                let choice: [String: Any] = ["index": 0, "message": message]
                let openRouter: [String: Any] = ["id": "gen-1", "choices": [choice]]
                let prediction: [String: Any] = ["id": "p1", "uid": "hidden", "status": "completed", "output": openRouter, "error": NSNull()]
                reply = ["prediction": prediction] as [String: Any]
            }
        case "/generate":
            reply = ["success": true, "job_id": "job-7", "status": "in_progress"] as [String: Any]
        case "/prediction-status":
            StubSyncNode.polls += 1
            let done: [String: Any] = ["replicate_status": "succeeded", "output": ["https://example.com/out.png"]]
            reply = StubSyncNode.polls < 2 ? ["replicate_status": "processing"] as [String: Any] : done
        case "/balance":
            reply = ["balance": "4.75"] as [String: Any]
        case "/api/files" where request.httpMethod == "POST":
            reply = ["url": "https://fortefile.com/f/abc123", "id": "abc123", "deleteToken": "tok-1", "expires": "2026-11-15T12:00:00.000Z"] as [String: Any]
        case "/api/files/abc123" where request.httpMethod == "DELETE":
            reply = ["ok": true] as [String: Any]
        default:
            status = 404
            reply = ["error": "not found"] as [String: Any]
        }
        let data = try! JSONSerialization.data(withJSONObject: reply)
        client?.urlProtocol(self, didReceive: HTTPURLResponse(url: request.url!, statusCode: status, httpVersion: nil, headerFields: ["Content-Type": "application/json"])!, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: data)
        client?.urlProtocolDidFinishLoading(self)
    }

    override func stopLoading() {}

    static func client() -> SyncNodeClient {
        let config = URLSessionConfiguration.ephemeral
        config.protocolClasses = [StubSyncNode.self]
        return SyncNodeClient(session: URLSession(configuration: config))
    }
}

final class SyncNodeTests: XCTestCase {
    override func setUp() {
        StubSyncNode.requests = []
        StubSyncNode.polls = 0
    }

    func image() -> CGImage {
        let ctx = CGContext(data: nil, width: 40, height: 30, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                            bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        ctx.setFillColor(NSColor.white.cgColor)
        ctx.fill(CGRect(x: 0, y: 0, width: 40, height: 30))
        return ctx.makeImage()!
    }

    func testChatReadsSyncNodesWrappedReplyAndKeepsTheConversation() async throws {
        let client = StubSyncNode.client()
        let chat = AskAIConversation(imageURI: AICatalog.dataURI(image(), maxSide: 1600))
        let first = try await chat.ask("What's this?") { try await client.chat(apiKey: "sn_test", model: AICatalog.defaultChatModel, messages: $0) }
        XCTAssertEqual(first, "**Revenue** grew 24%.\n- Customers up 9%")
        let sent = try XCTUnwrap(StubSyncNode.requests.last)
        XCTAssertEqual(sent["apiKey"] as? String, "sn_test")
        XCTAssertEqual(sent["model"] as? String, AICatalog.defaultChatModel)
        let messages = try XCTUnwrap(sent["messages"] as? [[String: Any]])
        XCTAssertEqual(messages.count, 2)
        let parts = try XCTUnwrap(messages[1]["content"] as? [[String: Any]])
        XCTAssertTrue(((parts[1]["image_url"] as? [String: Any])?["url"] as? String)?.hasPrefix("data:image/jpeg;base64,") == true)

        _ = try await chat.ask("And customers?") { try await client.chat(apiKey: "sn_test", model: AICatalog.defaultChatModel, messages: $0) }
        let followUp = try XCTUnwrap(StubSyncNode.requests.last?["messages"] as? [[String: Any]])
        XCTAssertEqual(followUp.count, 4, "system, first question with the picture, answer, follow-up")
        XCTAssertTrue(followUp[3]["content"] is String, "the picture goes only once")
    }

    func testRewindForgetsFromAQuestionOn() async throws {
        let chat = AskAIConversation(imageURI: "data:image/jpeg;base64,AA==")
        _ = try await chat.ask("One") { _ in "1" }
        _ = try await chat.ask("Two") { _ in "2" }
        XCTAssertEqual(chat.messages.count, 5)
        chat.rewind(to: 1)
        XCTAssertEqual(chat.messages.count, 3, "Edit or Retry on the second question keeps only the first exchange")
        chat.rewind(to: 5)
        XCTAssertEqual(chat.messages.count, 3, "a question that isn't there changes nothing")
        chat.rewind(to: 0)
        XCTAssertEqual(chat.messages.count, 1)
        var sent: [[String: Any]] = []
        _ = try await chat.ask("Again") { sent = $0; return "ok" }
        XCTAssertTrue(sent[1]["content"] is [Any], "after going back to the start the screenshot goes up again")
    }

    func testAFailedTurnLeavesNoTraceAndSaysWhy() async throws {
        let client = StubSyncNode.client()
        let chat = AskAIConversation(imageURI: "data:image/jpeg;base64,AA==")
        do {
            _ = try await chat.ask("Hi") { try await client.chat(apiKey: "sn_test", model: "nobody/no-such-model", messages: $0) }
            XCTFail("expected an error")
        } catch {
            XCTAssertTrue(SyncNodeClient.friendly(error).contains("doesn't know that model"))
        }
        XCTAssertEqual(chat.messages.count, 1)
        XCTAssertTrue(SyncNodeClient.friendly(SyncNodeError("No OpenRouter API key found", status: 400)).contains("OpenRouter key"))
    }

    func testReplicateRunsAreSubmittedAndPolled() async throws {
        let client = StubSyncNode.client()
        let model = AICatalog.editModels[1]
        let input = AICatalog.input(for: model, imageURI: "data:image/jpeg;base64,AA==", prompt: "Remove the background")
        XCTAssertEqual((input["image_input"] as? [String])?.count, 1, "Nano Banana takes its image in a list")
        let job = try await client.submit(apiKey: "sn_test", model: model.id, input: input)
        XCTAssertEqual(job, "job-7")
        var steps: [String] = []
        let url = try await client.wait(apiKey: "sn_test", job: job, timeout: 30) { steps.append($0) }
        XCTAssertEqual(url, "https://example.com/out.png")
        XCTAssertEqual(steps.first, "Generating…")
        let balance = try await client.balance(apiKey: "sn_test")
        XCTAssertEqual(balance, 4.75)
    }

    func testAnswerIsFoundBareOrWrappedOrAsAString() {
        let bare: [String: Any] = ["choices": [["message": ["content": "hi"]]]]
        XCTAssertEqual(SyncNodeClient.answer(in: bare), "hi")
        XCTAssertEqual(SyncNodeClient.answer(in: ["prediction": ["output": bare]]), "hi")
        let asString = String(data: try! JSONSerialization.data(withJSONObject: bare), encoding: .utf8)!
        XCTAssertEqual(SyncNodeClient.answer(in: ["prediction": ["output": asString]]), "hi")
        XCTAssertNil(SyncNodeClient.answer(in: ["prediction": ["output": NSNull()]]))
    }

    func testMarkdownBecomesPlainText() {
        XCTAssertEqual(AskAIConversation.plain("## Summary\n**Revenue** grew `24%`.\n- one\n* two\n```\ncode\n```"), "Summary\nRevenue grew 24%.\n• one\n• two\ncode")
    }
}

final class FortefileTests: XCTestCase {
    func testEncryptionIsWhatTheViewerExpects() throws {
        let key = SymmetricKey(size: .bits256)
        let plain = Data("a screenshot".utf8)
        let sealed = try Fortefile.encrypt(plain, key: key)
        XCTAssertEqual(sealed.count, 12 + plain.count + 16, "nonce, ciphertext, tag")
        XCTAssertEqual(try Fortefile.decrypt(sealed, key: key), plain)
        let raw = key.withUnsafeBytes { Data($0) }
        XCTAssertEqual(Fortefile.fromBase64URL(Fortefile.base64URL(raw)), raw)
        XCTAssertFalse(Fortefile.base64URL(raw).contains("="))
    }

    func testUploadEncryptsAndPutsTheKeyInTheFragment() async throws {
        let config = URLSessionConfiguration.ephemeral
        config.protocolClasses = [StubSyncNode.self]
        let forte = Fortefile(session: URLSession(configuration: config))
        let png = Data(repeating: 7, count: 500)
        let upload = try await forte.upload(png: png, lifetimeHours: 24, encrypt: true)
        let request = try XCTUnwrap(StubSyncNode.lastRequest)
        XCTAssertEqual(request.value(forHTTPHeaderField: "X-Encrypted"), "1")
        XCTAssertEqual(request.value(forHTTPHeaderField: "X-Lifetime"), "86400")
        XCTAssertTrue(upload.url.hasPrefix("https://fortefile.com/f/abc123#"))
        let key = try XCTUnwrap(Fortefile.fromBase64URL(String(upload.url.split(separator: "#")[1])))
        XCTAssertEqual(key.count, 32)
        XCTAssertNotEqual(StubSyncNode.lastBody, png, "what leaves the Mac is encrypted")
        XCTAssertEqual(try Fortefile.decrypt(StubSyncNode.lastBody, key: SymmetricKey(data: key)), png, "and the link's key opens it")
        XCTAssertEqual(upload.deleteToken, "tok-1")
        try await forte.delete(upload)
        XCTAssertEqual(StubSyncNode.lastRequest?.value(forHTTPHeaderField: "Authorization"), "Bearer tok-1")
    }

    func testSearchUploadsArePlainAndShareLinksAreEscaped() async throws {
        let config = URLSessionConfiguration.ephemeral
        config.protocolClasses = [StubSyncNode.self]
        let upload = try await Fortefile(session: URLSession(configuration: config)).upload(png: Data([1, 2, 3]), lifetimeHours: 1, encrypt: false)
        XCTAssertEqual(StubSyncNode.lastRequest?.value(forHTTPHeaderField: "X-Encrypted"), "0")
        XCTAssertEqual(StubSyncNode.lastBody, Data([1, 2, 3]))
        XCTAssertFalse(upload.url.contains("#"))
        XCTAssertEqual(Fortefile.lensURL(for: upload.url)?.absoluteString, "https://lens.google.com/uploadbyurl?url=https://fortefile.com/f/abc123")
        let x = Fortefile.shareURL(Fortefile.shareTargets[0].template, link: "https://fortefile.com/f/a#k-1")
        XCTAssertEqual(x?.absoluteString, "https://twitter.com/intent/tweet?url=https%3A%2F%2Ffortefile.com%2Ff%2Fa%23k-1")
    }
}

final class ReleasesTests: XCTestCase {
    /// A manifest signed the way the publish tool signs: ECDSA P-256 over the payload, 64-byte raw signature.
    func signed(_ payload: String, with key: P256.Signing.PrivateKey) -> Data {
        let signature = try! key.signature(for: Data(payload.utf8)).rawRepresentation.base64EncodedString()
        return try! JSONSerialization.data(withJSONObject: ["payload": payload, "signature": signature])
    }

    let payload = #"{"product":"LiteShot","version":"0.4.0","channel":"mac","published":"2026-11-14T12:00:00Z","notes":"Scrolling capture","files":[{"kind":"mac","name":"SecureScreenshot-mac-0.4.0.zip","size":1234,"sha256":"ab12"}]}"#

    func testAGoodSignatureIsBelieved() throws {
        let key = P256.Signing.PrivateKey()
        let release = try Releases.verify(signed(payload, with: key), publicKeyPEM: key.publicKey.pemRepresentation)
        XCTAssertEqual(release, Release(version: "0.4.0", notes: "Scrolling capture", file: "SecureScreenshot-mac-0.4.0.zip", size: 1234, sha256: "ab12"))
    }

    func testTamperedOrForeignManifestsAreNot() {
        let key = P256.Signing.PrivateKey(), stranger = P256.Signing.PrivateKey()
        XCTAssertThrowsError(try Releases.verify(signed(payload, with: stranger), publicKeyPEM: key.publicKey.pemRepresentation)) {
            XCTAssertEqual($0 as? Releases.Problem, .badSignature)
        }
        var envelope = try! JSONSerialization.jsonObject(with: signed(payload, with: key)) as! [String: Any]
        envelope["payload"] = payload.replacingOccurrences(of: "0.4.0", with: "9.9.9")
        XCTAssertThrowsError(try Releases.verify(try! JSONSerialization.data(withJSONObject: envelope), publicKeyPEM: key.publicKey.pemRepresentation))
        let windows = payload.replacingOccurrences(of: #""channel":"mac""#, with: #""channel":"stable""#)
        XCTAssertThrowsError(try Releases.verify(signed(windows, with: key), publicKeyPEM: key.publicKey.pemRepresentation)) {
            XCTAssertEqual($0 as? Releases.Problem, .wrongProduct)
        }
    }

    func testTheShippedKeyLoadsAndVersionsCompare() throws {
        XCTAssertNoThrow(try P256.Signing.PublicKey(pemRepresentation: Releases.publicKeyPEM))
        XCTAssertTrue(Releases.isNewer("0.10.0", than: "0.9.3"))
        XCTAssertFalse(Releases.isNewer("0.3.0", than: "0.3.0"))
        XCTAssertFalse(Releases.isNewer("0.2.9", than: "0.3"))
    }
}
