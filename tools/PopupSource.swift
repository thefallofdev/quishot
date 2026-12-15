// Standalone macOS test fixture. It must have a different app identity from
// Quishot so the production ScreenCaptureKit exclusion stays in effect.
import AppKit

final class Popup: NSWindow {
    override var canBecomeKey: Bool { true }
    override func becomeKey() {
        super.becomeKey()
        print("ready")
        fflush(stdout)
    }
    override func resignKey() {
        super.resignKey()
        orderOut(nil)
        exit(0)
    }
}

let app = NSApplication.shared
app.setActivationPolicy(.regular)
let screen = NSScreen.screens.first { $0.frame.contains(NSEvent.mouseLocation) } ?? NSScreen.main!
let x = NSEvent.mouseLocation.x > screen.frame.midX ? screen.frame.minX + 32 : screen.frame.maxX - 432
let panel = Popup(contentRect: NSRect(x: x, y: screen.frame.midY - 120, width: 400, height: 240),
                  styleMask: .borderless, backing: .buffered, defer: false)
panel.title = "Transient popup"
panel.backgroundColor = .blue
let left = NSView(frame: NSRect(x: 0, y: 0, width: 200, height: 240))
left.wantsLayer = true
left.layer?.backgroundColor = NSColor.red.cgColor
panel.contentView!.addSubview(left)
let text = NSTextField(labelWithString: "Closes on focus loss")
text.font = .boldSystemFont(ofSize: 22)
text.textColor = .white
text.alignment = .center
text.frame = NSRect(x: 0, y: 176, width: 400, height: 32)
panel.contentView!.addSubview(text)
panel.makeKeyAndOrderFront(nil)
app.activate(ignoringOtherApps: true)
DispatchQueue.main.asyncAfter(deadline: .now() + 20) { exit(1) }
app.run()
