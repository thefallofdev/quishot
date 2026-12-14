import AppKit
import AVFoundation
import Carbon
import ServiceManagement

// Register specific OS shortcuts. No event tap, key monitor or Accessibility permission.
public typealias ShellEvent = @convention(c) (Int32) -> Void
private let signature: OSType = 0x51535056
private var hotKeys: [UInt32: EventHotKeyRef] = [:]
private var eventHandler: EventHandlerRef?
private var keyCallback: ShellEvent?
private var down: Set<UInt32> = []

private func handleKey(_ next: EventHandlerCallRef?, _ event: EventRef?, _ context: UnsafeMutableRawPointer?) -> OSStatus {
    guard let event else { return OSStatus(eventNotHandledErr) }
    var key = EventHotKeyID()
    let result = GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID),
                                   nil, MemoryLayout<EventHotKeyID>.size, nil, &key)
    guard result == noErr, key.signature == signature, hotKeys[key.id] != nil else { return OSStatus(eventNotHandledErr) }
    if GetEventKind(event) == UInt32(kEventHotKeyReleased) { down.remove(key.id) }
    else if down.insert(key.id).inserted { keyCallback?(Int32(key.id)) }
    return noErr
}

@_cdecl("quishot_system_key")
public func systemKey(_ code: UInt32, _ flags: UInt32) -> Int32 {
    var entries: Unmanaged<CFArray>?
    guard CopySymbolicHotKeys(&entries) == noErr,
          let all = entries?.takeRetainedValue() as? [[String: Any]] else { return -1 }
    return all.contains {
        $0[kHISymbolicHotKeyEnabled as String] as? Bool == true &&
        $0[kHISymbolicHotKeyCode as String] as? UInt32 == code &&
        $0[kHISymbolicHotKeyModifiers as String] as? UInt32 == flags
    } ? 1 : 0
}

@_cdecl("quishot_register")
public func registerKey(_ id: UInt32, _ code: UInt32, _ flags: UInt32, _ callback: @escaping ShellEvent) -> Int32 {
    guard systemKey(code, flags) == 0 else { return -1 }
    if eventHandler == nil {
        var events = [EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed)),
                      EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyReleased))]
        let status = InstallEventHandler(GetApplicationEventTarget(), handleKey, 2, &events, nil, &eventHandler)
        guard status == noErr else { return status }
    }
    var ref: EventHotKeyRef?
    let result = RegisterEventHotKey(code, flags, EventHotKeyID(signature: signature, id: id),
                                    GetApplicationEventTarget(), UInt32(kEventHotKeyExclusive), &ref)
    if result == noErr, let ref { hotKeys[id] = ref; keyCallback = callback }
    return result
}

@_cdecl("quishot_unregister")
public func releaseKey(_ id: UInt32) {
    if let ref = hotKeys.removeValue(forKey: id) { UnregisterEventHotKey(ref) }
    down.remove(id)
    if hotKeys.isEmpty, let handler = eventHandler {
        RemoveEventHandler(handler)
        eventHandler = nil
        keyCallback = nil
    }
}

private struct MenuEntry: Decodable {
    let Id: Int
    let Title: String
    let Enabled: Bool
    let Shortcut: String
}

private final class StatusMenu: NSObject {
    let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
    var callback: ShellEvent?
    let logo: NSImage?
    override init() {
        logo = Bundle.main.url(forResource: "MenuMark", withExtension: "png").flatMap { NSImage(contentsOf: $0) }
        super.init()
        logo?.size = NSSize(width: 17, height: 17)
        logo?.isTemplate = true
        item.button?.setAccessibilityLabel("Quishot")
    }
    func refresh(_ entries: [MenuEntry], _ recording: Bool) {
        let menu = NSMenu(title: "Quishot")
        menu.autoenablesItems = false
        for entry in entries {
            if entry.Id < 0 { menu.addItem(.separator()); continue }
            let option = NSMenuItem(title: entry.Title, action: #selector(dispatch(_:)), keyEquivalent: "")
            option.target = self
            option.tag = entry.Id
            option.isEnabled = entry.Enabled
            if let key = entry.Shortcut.split(separator: " ").last, key.count == 1 {
                option.keyEquivalent = key.lowercased()
                var flags: NSEvent.ModifierFlags = []
                if entry.Shortcut.contains("⌘") { flags.insert(.command) }
                if entry.Shortcut.contains("⌥") { flags.insert(.option) }
                if entry.Shortcut.contains("⇧") { flags.insert(.shift) }
                if entry.Shortcut.contains("⌃") { flags.insert(.control) }
                option.keyEquivalentModifierMask = flags
            }
            menu.addItem(option)
        }
        item.menu = menu
        item.button?.image = recording ? NSImage(systemSymbolName: "stop.circle.fill", accessibilityDescription: "Recording") : logo
        item.button?.title = item.button?.image == nil ? "Q" : ""
        item.button?.toolTip = recording ? "Quishot • Recording" : "Quishot"
    }
    @objc func dispatch(_ sender: NSMenuItem) { callback?(Int32(sender.tag)) }
}

private var status: StatusMenu?
@_cdecl("quishot_status")
public func updateStatus(_ json: UnsafePointer<CChar>, _ recording: Int32, _ callback: @escaping ShellEvent) -> Int32 {
    guard let entries = try? JSONDecoder().decode([MenuEntry].self, from: Data(String(cString: json).utf8)) else { return 0 }
    if status == nil { status = StatusMenu() }
    guard let status else { return 0 }
    status.callback = callback
    status.refresh(entries, recording != 0)
    return status.item.button == nil ? 0 : 1
}

@_cdecl("quishot_remove_status")
public func removeStatus() {
    if let status { NSStatusBar.system.removeStatusItem(status.item) }
    status = nil
}

@_cdecl("quishot_about")
public func showAbout() {
    NSApp.orderFrontStandardAboutPanel(nil)
}

// The isolated checks send native events to this process only.
// Never type into another application or synthesize a real screenshot key.
@_cdecl("quishot_check_about")
public func checkAbout() -> Int32 {
    guard let app = NSApp.mainMenu?.items.first, let menu = app.submenu else { return 1 }
    guard ProcessInfo.processInfo.processName == "Quishot",
          !app.title.contains("Avalonia"), !menu.title.contains("Avalonia"),
          !menu.items.contains(where: { $0.title.contains("Avalonia") }),
          Bundle.main.object(forInfoDictionaryKey: "CFBundleName") as? String == "Quishot" else { return 2 }
    guard let index = menu.items.firstIndex(where: { $0.title == "About Quishot" }),
          menu.items[index].isEnabled else { return 3 }
    let before = Set(NSApp.windows.filter { $0.isVisible }.map { $0.windowNumber })
    menu.performActionForItem(at: index)
    guard let panel = NSApp.windows.first(where: { $0.isVisible && !before.contains($0.windowNumber) })
        else { return 4 }
    panel.orderOut(nil)
    return 0
}

@_cdecl("quishot_check_menu")
public func checkMenu(_ id: Int32) -> Int32 {
    guard let status, status.item.isVisible, status.item.button != nil, let menu = status.item.menu,
          let index = menu.items.firstIndex(where: { !$0.isSeparatorItem && $0.tag == Int(id) }),
          menu.items[index].isEnabled else { return 0 }
    menu.performActionForItem(at: index)
    return 1
}

@_cdecl("quishot_check_key")
public func checkKey(_ id: UInt32) -> Int32 {
    guard hotKeys[id] != nil else { return 0 }
    for eventKind in [kEventHotKeyPressed, kEventHotKeyReleased] {
        var raw: EventRef?
        guard CreateEvent(nil, OSType(kEventClassKeyboard), UInt32(eventKind), GetCurrentEventTime(),
                          0, &raw) == noErr, let evt = raw else { return 0 }
        defer { ReleaseEvent(evt) }
        var key = EventHotKeyID(signature: signature, id: id)
        guard SetEventParameter(evt, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID),
                                MemoryLayout<EventHotKeyID>.size, &key) == noErr,
              SendEventToEventTarget(evt, GetApplicationEventTarget()) == noErr else { return 0 }
    }
    return 1
}

@_cdecl("quishot_activate")
public func activatePreview() { NSApp.activate(ignoringOtherApps: true) }

@_cdecl("quishot_pointer")
public func pointer(_ x: UnsafeMutablePointer<Int32>, _ y: UnsafeMutablePointer<Int32>) {
    let point = NSEvent.mouseLocation
    x.pointee = Int32(point.x)
    y.pointee = Int32((NSScreen.screens.first?.frame.height ?? 0) - point.y)
}

@_cdecl("quishot_login")
public func login(_ change: Int32) -> Int32 {
    let service = SMAppService.mainApp
    do {
        if change == 1 { try service.register() }
        if change == 0 { try service.unregister() }
        switch service.status {
        case .enabled: return 1
        case .requiresApproval: return 2
        case .notRegistered: return 0
        default: return -1
        }
    } catch { return -1 }
}

@_cdecl("quishot_inputs")
public func inputs(_ context: Int, _ receive: Receive) {
    let devices = AVCaptureDevice.DiscoverySession(deviceTypes: [.microphone, .external], mediaType: .audio, position: .unspecified).devices
    let values = devices.map { ["Id": $0.uniqueID, "Name": $0.localizedName] }
    guard let json = try? JSONEncoder().encode(values) else { receive(context, nil, 0, 1); return }
    json.withUnsafeBytes { receive(context, $0.baseAddress, Int32(json.count), 0) }
}

// Preflight is read-only. Request only after the user chooses Continue.
@_cdecl("quishot_screen_access")
public func screenAccess(_ request: Int32) -> Int32 {
    if CGPreflightScreenCaptureAccess() { return 1 }
    return request == 1 && CGRequestScreenCaptureAccess() ? 1 : 0
}

@_cdecl("quishot_audio_status")
public func audioStatus() -> Int32 {
    switch AVCaptureDevice.authorizationStatus(for: .audio) {
    case .authorized: return 1
    case .notDetermined: return 0
    default: return -1
    }
}
