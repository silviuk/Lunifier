import SwiftUI
import Network

@MainActor final class Switcher: ObservableObject {
    @Published var status = "Choose a channel."
    @Published var busy = false
    private var active: NWConnection?
    private var timeout: Task<Void, Never>?

    #if os(macOS)
    func receiver(_ channel: Int) {
        guard !busy, (0...3).contains(channel) else { return }
        busy = true
        status = "Checking receiver…"
        Task {
            let count = await Task.detached { lunifier_receiver(Int32(channel)) }.value
            switch count {
            case -3: status = "USB write failed. Check each device before retrying."
            case -2: status = "Connect only one receiver."
            case -1: status = "Connect a Bolt or Unifying receiver and check Input Monitoring access."
            case 0: status = "No verified devices. Wake them and try again."
            default: status = channel == 0 ? "Verified devices: " + String(count) : "Requests sent: " + String(count)
            }
            busy = false
        }
    }
    #endif

    func send(_ channel: Int, address: String) {
        guard !busy, let ip = Desk.address(address), let bytes = Desk.command(channel) else { return }
        busy = true
        status = "Connecting…"
        let connection = NWConnection(host: NWEndpoint.Host(ip), port: 5000, using: .tcp)
        active = connection
        connection.stateUpdateHandler = { [weak self, weak connection] state in
            guard let connection else { return }
            switch state {
            case .ready:
                connection.send(content: bytes, completion: .contentProcessed { error in
                    Task { @MainActor in
                        self?.finish(connection, error == nil ? "Sent request for channel \(channel)." : "Couldn’t send. Check your KVM.")
                    }
                })
            case .failed:
                Task { @MainActor in self?.finish(connection, "Couldn’t connect. Check the address and local network access.") }
            default: break
            }
        }
        timeout = Task { [weak self] in
            try? await Task.sleep(for: .seconds(4))
            if !Task.isCancelled { self?.finish(connection, "No response. Check Wi-Fi and local network access.") }
        }
        connection.start(queue: .main)
    }
    private func finish(_ connection: NWConnection, _ message: String) {
        guard active === connection else { return }
        timeout?.cancel()
        connection.cancel()
        active = nil
        busy = false
        status = message
    }
}

@main struct LunifierApp: App {
    var body: some Scene {
        WindowGroup { DeskView()
            #if os(macOS)
            .frame(minWidth: 430, minHeight: 540)
            #endif
        }
    }
}

struct DeskView: View {
    @AppStorage("kvm") private var ip = ""
    @AppStorage("appearance") private var theme = 0
    @StateObject private var control = Switcher()
    @State private var pending = 0
    @State private var asking = false
    @State private var receiver = false
    @State private var offered: Int?
    private let activity = "io.github.silviuk.Lunifier.switch"
    var body: some View {
        NavigationStack {
            Form {
                Picker("Connection", selection: $receiver) {
                    Text("TESmart").tag(false)
                    #if os(macOS)
                    Text("Logitech USB").tag(true)
                    #else
                    Text("Handoff to Mac").tag(true)
                    #endif
                }.disabled(control.busy).onChange(of: receiver) { _, _ in
                    offered = nil
                    control.status = "Choose a channel."
                }
                if receiver {
                    #if os(macOS)
                    Section("Bolt or Unifying") {
                        Button("Check devices") { control.receiver(0) }.disabled(control.busy)
                        Text("All verified slots will switch. Use the physical buttons to return.")
                    }
                    #else
                    Text("Choose a channel, open Lunifier from Handoff on your Mac and confirm there. Both apps need the same signing team.")
                    if offered != nil { Button("Stop sharing request") { offered = nil; control.status = "Choose a channel." } }
                    #endif
                } else {
                Section {
                    TextField("KVM address", text: $ip, prompt: Text("192.168.1.10"))
                        #if os(iOS)
                        .keyboardType(.numbersAndPunctuation)
                        #endif
                        .disabled(control.busy)
                        .onChange(of: ip) { _, _ in control.status = "Choose a channel." }
                    if !ip.isEmpty && Desk.address(ip) == nil {
                        Text("Use a private IPv4 address.").foregroundStyle(.secondary)
                    }
                } header: { Text("TESmart · TCP 5000") } footer: {
                    Text("For compatible 8×1 switches on a trusted network. Commands are unencrypted. This remote does not control Logitech devices directly.")
                }
                }
                Section("Your desk") {
                    ForEach(1...3, id: \.self) { i in
                        Button {
                            pending = i
                            asking = true
                        } label: {
                            HStack {
                                Image(systemName: "display").foregroundStyle(.tint)
                                Text("Channel \(i)").font(.headline)
                                Spacer()
                                Image(systemName: "arrow.right").accessibilityHidden(true)
                            }.padding(.vertical, 9).contentShape(Rectangle())
                        }.disabled((!receiver && Desk.address(ip) == nil) || control.busy)
                    }
                    Label(!receiver && Desk.address(ip) == nil ? "Enter your KVM address above." : control.status, systemImage: control.busy ? "clock" : "info.circle")
                        .foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
                Picker("Appearance", selection: $theme) {
                    Text("System").tag(0)
                    Text("Light").tag(1)
                    Text("Dark").tag(2)
                }
            }
            .formStyle(.grouped).navigationTitle("Lunifier")
            .confirmationDialog("Switch to channel \(pending)?", isPresented: $asking, titleVisibility: .visible) {
                Button("Switch to channel \(pending)") {
                    if receiver {
                        #if os(macOS)
                        control.receiver(pending)
                        #else
                        offered = pending
                        control.status = "Continue on your Mac for channel " + String(pending) + "."
                        #endif
                    } else { control.send(pending, address: ip) }
                }
                Button("Cancel", role: .cancel) {}
            }
            #if os(macOS)
            .onContinueUserActivity(activity) { request in
                guard !control.busy, !asking, let channel = request.userInfo?["channel"] as? Int,
                      (1...3).contains(channel) else { return }
                receiver = true
                pending = channel
                asking = true
            }
            #else
            .userActivity(activity, element: offered) { channel, activity in
                activity.title = "Switch Logitech receiver"
                activity.userInfo = ["channel": channel]
                activity.isEligibleForHandoff = true
            }
            #endif
        }.preferredColorScheme(theme == 0 ? nil : (theme == 1 ? .light : .dark))
    }
}
