import AppKit
import ScreenCaptureKit
import UniformTypeIdentifiers
import ImageIO
import Vision

// Called from the Avalonia UI thread while the capture panel is still visible.
@_cdecl("quishot_display")
public func currentDisplay() -> Int {
    let screen = NSApp.keyWindow?.screen ?? NSScreen.main
    return (screen?.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.intValue ?? Int(CGMainDisplayID())
}

@_cdecl("quishot_display_at")
public func displayAt(_ x: Int32, _ y: Int32) -> Int {
    var id: CGDirectDisplayID = 0, found: UInt32 = 0
    guard CGGetDisplaysWithPoint(CGPoint(x: Int(x), y: Int(y)), 1, &id, &found) == .success, found == 1 else { return 0 }
    return Int(id)
}

// AppKit normally fits new windows below the menu bar. A frozen display must
// cover that bar too or clicks and crops are offset on Retina displays.
@_cdecl("quishot_present_picker")
public func presentPicker(_ display: UInt32) {
    guard let window = NSApp.windows.first(where: { $0.title == "Quishot selection \(display)" && $0.isVisible }),
          let screen = NSScreen.screens.first(where: {
              ($0.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value == display
          }) else { return }
    window.level = NSWindow.Level(rawValue: NSWindow.Level.mainMenu.rawValue + 2)
    window.maxSize = screen.frame.size
    window.setFrame(screen.frame, display: true)
}

@_cdecl("quishot_raise_quick")
public func raiseQuick() {
    // The full-display backdrops cover the menu bar, above ordinary floating windows.
    guard let menu = NSApp.windows.first(where: { $0.title == "Quick capture" && $0.isVisible }) else { return }
    menu.level = NSWindow.Level(rawValue: NSWindow.Level.mainMenu.rawValue + 3)
    menu.orderFront(nil)
}

public typealias Receive = @convention(c) (Int, UnsafeRawPointer?, Int32, Int32) -> Void

private func send(_ bytes: Data, _ context: Int, _ receive: Receive) {
    bytes.withUnsafeBytes { receive(context, $0.baseAddress, Int32(bytes.count), 0) }
}

private struct Candidate: Encodable {
    let Id: Int, Pid: Int, X: Int, Y: Int, Width: Int, Height: Int
    let AppName: String, Title: String
}

// WindowServer supplies front-to-back order. Bounds are in points, relative to
// the main display. Normalize them to the selected display's actual PNG pixels.
@_cdecl("quishot_windows")
public func windows(_ display: UInt32, _ width: Int32, _ height: Int32, _ context: Int, _ receive: Receive) {
    let screen = CGDisplayBounds(display)
    let sx = CGFloat(width) / screen.width, sy = CGFloat(height) / screen.height
    let info = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID)
    let items = (info as? [[String: Any]] ?? []).compactMap { row -> Candidate? in
        guard row[kCGWindowLayer as String] as? Int == 0,
              let pid = row[kCGWindowOwnerPID as String] as? Int,
              let id = row[kCGWindowNumber as String] as? Int,
              let dict = row[kCGWindowBounds as String] as? NSDictionary,
              let rect = CGRect(dictionaryRepresentation: dict),
              rect.intersects(screen), rect.width > 1, rect.height > 1 else { return nil }
        return Candidate(Id: id, Pid: pid, X: Int(((rect.minX - screen.minX) * sx).rounded()),
            Y: Int(((rect.minY - screen.minY) * sy).rounded()), Width: Int((rect.width * sx).rounded()),
            Height: Int((rect.height * sy).rounded()),
            AppName: row[kCGWindowOwnerName as String] as? String ?? "Application",
            Title: row[kCGWindowName as String] as? String ?? "")
    }
    do { send(try JSONEncoder().encode(items), context, receive) }
    catch { receive(context, nil, 0, 1) }
}

public typealias ReceiveFrame = @convention(c) (Int, UnsafeRawPointer?, Int32, Int32, Int32) -> Void

// The picker needs pixels immediately. Avoid a full PNG encode/decode round trip.
// The receiver copies the borrowed storage before the CGContext goes away.
@_cdecl("quishot_display_frame")
public func displayFrame(_ display: UInt32, _ excludeSelf: Int32, _ context: Int, _ receive: @escaping ReceiveFrame) {
    Task {
        do {
            let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: false)
            guard let item = content.displays.first(where: { $0.displayID == display })
                else { receive(context, nil, 0, 0, 2); return }
            let own = content.applications.filter { $0.processID == ProcessInfo.processInfo.processIdentifier }
            guard excludeSelf == 0 || !own.isEmpty else { receive(context, nil, 0, 0, 1); return }
            let filter = SCContentFilter(display: item, excludingApplications: excludeSelf != 0 ? own : [], exceptingWindows: [])
            let config = SCStreamConfiguration()
            config.showsCursor = false
            config.width = Int((filter.contentRect.width * CGFloat(filter.pointPixelScale)).rounded())
            config.height = Int((filter.contentRect.height * CGFloat(filter.pointPixelScale)).rounded())
            let image = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
            let width = image.width, height = image.height
            guard let space = CGColorSpace(name: CGColorSpace.sRGB),
                  let pixels = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8,
                    bytesPerRow: width * 4, space: space, bitmapInfo: CGBitmapInfo.byteOrder32Little.rawValue |
                    CGImageAlphaInfo.premultipliedFirst.rawValue) else { receive(context, nil, 0, 0, 1); return }
            pixels.setBlendMode(.copy)
            pixels.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
            withExtendedLifetime(pixels) { receive(context, pixels.data, Int32(width), Int32(height), 0) }
        } catch {
            receive(context, nil, 0, 0, CGPreflightScreenCaptureAccess() ? 1 : 3)
        }
    }
}

@_cdecl("quishot_capture")
public func capture(_ display: UInt32, _ window: UInt32, _ pid: Int32, _ context: Int, _ receive: @escaping Receive) {
    Task {
        do {
            let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
            guard let item = content.windows.first(where: {
                $0.windowID == window && $0.owningApplication?.processID == pid
            }) else { receive(context, nil, 0, 2); return }
            let filter = SCContentFilter(desktopIndependentWindow: item)
            let config = SCStreamConfiguration()
            config.showsCursor = false
            config.ignoreShadowsSingleWindow = true
            config.width = Int((filter.contentRect.width * CGFloat(filter.pointPixelScale)).rounded())
            config.height = Int((filter.contentRect.height * CGFloat(filter.pointPixelScale)).rounded())
            let image = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
            let png = NSMutableData()
            guard let output = CGImageDestinationCreateWithData(png, UTType.png.identifier as CFString, 1, nil)
                else { receive(context, nil, 0, 1); return }
            CGImageDestinationAddImage(output, image, nil)
            guard CGImageDestinationFinalize(output) else { receive(context, nil, 0, 1); return }
            send(png as Data, context, receive)
        } catch {
            receive(context, nil, 0, CGPreflightScreenCaptureAccess() ? 1 : 3)
        }
    }
}

@_cdecl("quishot_clip_version")
public func clipVersion() -> Int32 { Int32(truncatingIfNeeded: NSPasteboard.general.changeCount) }

@_cdecl("quishot_read_text")
public func readText(_ data: UnsafeRawPointer, _ length: Int32, _ context: Int, _ receive: @escaping Receive) {
    let png = Data(bytes: data, count: Int(length))
    DispatchQueue.global(qos: .userInitiated).async {
        autoreleasepool {
            let request = VNRecognizeTextRequest()
            request.recognitionLevel = .fast
            request.usesLanguageCorrection = false
            do {
                try VNImageRequestHandler(data: png, options: [:]).perform([request])
                let lines = (request.results ?? []).compactMap { $0.topCandidates(1).first?.string }
                send(Data(lines.joined(separator: "\n").utf8), context, receive)
            } catch { receive(context, nil, 0, 7) }
        }
    }
}
