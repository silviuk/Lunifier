import SwiftUI
import Network

@MainActor final class Switcher: ObservableObject {
    @Published var status = "Choose a channel."
    @Published var busy = false
    private var active: NWConnection?
    private var timeout: Task<Void, Never>?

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
    var body: some View {
        NavigationStack {
            Form {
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
                        }.disabled(Desk.address(ip) == nil || control.busy)
                    }
                    Label(Desk.address(ip) == nil ? "Enter your KVM address above." : control.status, systemImage: control.busy ? "clock" : "info.circle")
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
                Button("Switch to channel \(pending)") { control.send(pending, address: ip) }
                Button("Cancel", role: .cancel) {}
            }
        }.preferredColorScheme(theme == 0 ? nil : (theme == 1 ? .light : .dark))
    }
}
